using System;
using System.Collections.Generic;
using System.IO;
using PdfConverter.Infrastructure;

namespace PdfConverter.Services
{
    /// <summary>
    /// 保存先フォルダー内のステージングディレクトリへ書き出したファイルを、保存先へまとめて反映する
    /// </summary>
    /// <remarks>
    /// 失敗・キャンセル時に保存先へ部分出力を残さないため、書き出しはステージングディレクトリへ行い、<see cref="Commit"/> で一括反映する<br/>
    /// ステージングディレクトリは保存先フォルダー内に作るため、%TEMP% を経由せず書き出しは 1 回で済み、反映は同一ボリューム内のリネームだけで完結する<br/>
    /// 置き換える既存ファイルはステージングディレクトリとは別の退避フォルダーへ移す。元に戻せなかったファイルは退避フォルダーに残し、自動では削除しない<br/>
    /// <see cref="Dispose"/> でステージングディレクトリを削除し、反映していない場合はこの保存で新規に作ったフォルダーも空であれば削除する
    /// </remarks>
    internal sealed class StagedFileCommitter : IDisposable
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>保存先フォルダー内に作るステージングディレクトリ名の接頭辞</summary>
        internal const string StagingDirectoryPrefix = ".pdfconverter-staging-";

        /// <summary>保存先フォルダー内に作る、置き換え前のファイルを退避するフォルダー名の接頭辞</summary>
        internal const string BackupDirectoryPrefix = ".pdfconverter-backup-";

        /// <summary>強制終了などで残ったステージングディレクトリを削除対象とする経過時間</summary>
        private static readonly TimeSpan StaleStagingDirectoryAge = PdfConverterTempDirectory.DefaultStaleAge;

        /// <summary>この保存で新規に作成したディレクトリのうち最上位のもの (保存先が既に存在した場合は <c>null</c>)</summary>
        private readonly string? _createdRootPath;

        /// <summary>保存先へ反映済みかどうか</summary>
        private bool _committed;

        /// <summary>破棄済みかどうか</summary>
        private bool _disposed;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 保存先フォルダーとステージングディレクトリのパスを指定してインスタンスを生成する
        /// </summary>
        /// <param name="folderPath">保存先フォルダーの絶対パス</param>
        /// <param name="stagingDirectory">ステージングディレクトリの絶対パス</param>
        /// <param name="createdRootPath">この保存で新規に作成するディレクトリのうち最上位のもの</param>
        private StagedFileCommitter(string folderPath, string stagingDirectory, string? createdRootPath)
        {
            FolderPath = folderPath;
            StagingDirectory = stagingDirectory;
            BackupDirectory = Path.Combine(folderPath, BackupDirectoryPrefix + Guid.NewGuid().ToString("N"));
            _createdRootPath = createdRootPath;
        }


        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>保存先フォルダーの絶対パス (末尾の区切り文字なし)</summary>
        public string FolderPath { get; }

        /// <summary>ステージングディレクトリの絶対パス</summary>
        public string StagingDirectory { get; }

        /// <summary>置き換え前のファイルを退避するフォルダーの絶対パス (退避するファイルがある場合だけ作成する)</summary>
        public string BackupDirectory { get; }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 保存先フォルダー内にステージングディレクトリを作成する
        /// </summary>
        /// <param name="folderPath">保存先フォルダーのパス (存在しない場合は作成する)</param>
        /// <returns>ステージングディレクトリを作成済みのインスタンス</returns>
        /// <remarks>
        /// 前回の保存が強制終了されて残った古いステージングディレクトリを片付けたうえで作成する<br/>
        /// 強制終了で残った場合に利用者の目に触れないよう、ステージングディレクトリは隠しフォルダーにする
        /// </remarks>
        /// <exception cref="ArgumentException">保存先フォルダーのパスが空の場合</exception>
        public static StagedFileCommitter Create(string folderPath)
        {
            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("保存先フォルダーのパスが指定されていません。", nameof(folderPath));
            }

            string fullFolderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
            string? createdRootPath = FindTopmostMissingDirectory(fullFolderPath);
            string stagingDirectory = Path.Combine(fullFolderPath, StagingDirectoryPrefix + Guid.NewGuid().ToString("N"));
            var committer = new StagedFileCommitter(fullFolderPath, stagingDirectory, createdRootPath);
            try
            {
                TryDeleteStaleStagingDirectories(fullFolderPath, StaleStagingDirectoryAge);
                Directory.CreateDirectory(stagingDirectory);
                TryHideDirectory(stagingDirectory);
                return committer;
            }
            catch
            {
                committer.Dispose();
                throw;
            }
        }

        /// <summary>
        /// ステージング済みのファイルを保存先フォルダーへ反映する
        /// </summary>
        /// <param name="fileNames">反映するファイル名 (パスを含まない) の一覧</param>
        /// <remarks>
        /// 既存ファイルは <see cref="BackupDirectory"/> へ退避してから置き換える<br/>
        /// いずれかのファイルで失敗した場合は、配置済みのファイルを削除して退避した既存ファイルを元に戻す<br/>
        /// 反映できた場合、退避したファイルは <see cref="Dispose"/> で削除する
        /// </remarks>
        /// <exception cref="FileNotFoundException">ステージング済みファイルが見つからない場合</exception>
        /// <exception cref="InvalidOperationException">反映済みの場合</exception>
        /// <exception cref="IOException">失敗後に既存ファイルを元に戻せず、<see cref="BackupDirectory"/> に残した場合 (元の例外は内部例外に持つ)</exception>
        /// <exception cref="ObjectDisposedException">破棄済みの場合</exception>
        public void Commit(IEnumerable<string> fileNames)
        {
            ArgumentNullException.ThrowIfNull(fileNames);
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_committed)
            {
                throw new InvalidOperationException("既に保存先へ反映済みです。");
            }

            var entries = new List<CommitEntry>();
            try
            {
                foreach (string fileName in fileNames)
                {
                    string stagedPath = Path.Combine(StagingDirectory, fileName);
                    if (!File.Exists(stagedPath))
                    {
                        throw new FileNotFoundException(
                            $"ステージングされた出力ファイルが見つかりません: {fileName}",
                            stagedPath);
                    }

                    var entry = new CommitEntry(Path.Combine(FolderPath, fileName), stagedPath, Path.Combine(BackupDirectory, fileName));
                    entries.Add(entry);
                    entry.Install();
                }
            }
            catch (Exception ex)
            {
                bool restored = true;
                for (int i = entries.Count - 1; i >= 0; i--)
                {
                    restored &= entries[i].TryRollback();
                }

                if (!restored)
                {
                    throw new IOException(
                        $"一部の既存ファイルを元に戻せませんでした。元のファイルは次のフォルダーに残しています:\n{BackupDirectory}\n",
                        ex);
                }

                throw;
            }

            _committed = true;
        }

        /// <summary>
        /// ステージングディレクトリと退避フォルダーを削除し、反映していない場合はこの保存で新規に作ったフォルダーも空であれば削除する (削除できなくても例外は送出しない)
        /// </summary>
        /// <remarks>反映していない場合の退避フォルダーは空のときだけ削除し、元に戻せなかったファイルを残す</remarks>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            TryDeleteWorkDirectory(StagingDirectory);

            if (_committed)
            {
                TryDeleteWorkDirectory(BackupDirectory);
                return;
            }

            TryDeleteEmptyDirectories(BackupDirectory, BackupDirectory);
            if (_createdRootPath != null)
            {
                TryDeleteEmptyDirectories(FolderPath, _createdRootPath);
            }
        }

        /// <summary>
        /// 保存先フォルダーに残っている古いステージングディレクトリを削除する (削除できなくても例外は送出しない)
        /// </summary>
        /// <param name="folderPath">保存先フォルダーの絶対パス</param>
        /// <param name="maxAge">最終更新からこの時間を超えたディレクトリを削除対象とする</param>
        /// <param name="referenceUtcNow">基準時刻 (テスト用。省略時は <see cref="DateTime.UtcNow"/>)</param>
        /// <remarks>
        /// 保存の途中でプロセスが強制終了されると、<see cref="Dispose"/> による削除が行われずに残る<br/>
        /// 名前が <see cref="StagingDirectoryPrefix"/> と GUID (32 桁の 16 進数) に一致するものだけを対象にし、
        /// 他の保存が使用中のものを消さないよう最近更新されたものとシンボリックリンクは残す
        /// </remarks>
        internal static void TryDeleteStaleStagingDirectories(string folderPath, TimeSpan maxAge, DateTime? referenceUtcNow = null)
        {
            try
            {
                if (!Directory.Exists(folderPath))
                {
                    return;
                }

                DateTime cutoff = (referenceUtcNow ?? DateTime.UtcNow) - maxAge;
                foreach (string directoryPath in Directory.EnumerateDirectories(folderPath, StagingDirectoryPrefix + "*"))
                {
                    string name = Path.GetFileName(directoryPath);
                    if (!IsStagingDirectoryName(name)
                        || (File.GetAttributes(directoryPath) & FileAttributes.ReparsePoint) != 0
                        || Directory.GetLastWriteTimeUtc(directoryPath) >= cutoff)
                    {
                        continue;
                    }

                    TryDeleteWorkDirectory(directoryPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 後始末は最善努力とし、保存を妨げない
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// ディレクトリ名がステージングディレクトリのものかどうかを判定する
        /// </summary>
        /// <param name="name">ディレクトリ名 (パスを含まない)</param>
        /// <returns>接頭辞の後ろが 32 桁の 16 進数の場合は <c>true</c></returns>
        private static bool IsStagingDirectoryName(string name)
        {
            return name.StartsWith(StagingDirectoryPrefix, StringComparison.Ordinal)
                && Guid.TryParseExact(name.AsSpan(StagingDirectoryPrefix.Length), "N", out _);
        }

        /// <summary>
        /// ステージングディレクトリや退避フォルダーを中のファイルごと削除する (削除できなくても例外は送出しない)
        /// </summary>
        /// <param name="directoryPath">対象ディレクトリの絶対パス</param>
        /// <remarks>
        /// 読み取り専用の既存ファイルを退避すると属性も引き継がれ、そのままでは削除できないため、先に属性を外す
        /// </remarks>
        private static void TryDeleteWorkDirectory(string directoryPath)
        {
            try
            {
                if (Directory.Exists(directoryPath))
                {
                    foreach (FileInfo file in new DirectoryInfo(directoryPath).EnumerateFiles())
                    {
                        file.IsReadOnly = false;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 外せなかった場合も削除は試み、失敗は削除側でログに残す
            }

            PdfConverterTempDirectory.TryDeleteDirectory(directoryPath);
        }

        /// <summary>
        /// ディレクトリを隠しフォルダーにする (できなくても例外は送出しない)
        /// </summary>
        /// <param name="directoryPath">対象ディレクトリの絶対パス</param>
        private static void TryHideDirectory(string directoryPath)
        {
            try
            {
                File.SetAttributes(directoryPath, File.GetAttributes(directoryPath) | FileAttributes.Hidden);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 属性を設定できないファイルシステムでも保存は続ける
            }
        }

        /// <summary>
        /// 指定したフォルダーまでのパスのうち、まだ存在しない最上位のディレクトリを返す
        /// </summary>
        /// <param name="fullFolderPath">フォルダーの絶対パス</param>
        /// <returns>存在しない最上位のディレクトリの絶対パス。フォルダーが既に存在する場合は <c>null</c></returns>
        private static string? FindTopmostMissingDirectory(string fullFolderPath)
        {
            string? topmostMissing = null;
            for (string? current = fullFolderPath; current != null && !Directory.Exists(current); current = Path.GetDirectoryName(current))
            {
                topmostMissing = current;
            }

            return topmostMissing;
        }

        /// <summary>
        /// 保存先フォルダーから作成起点のディレクトリまで、空のディレクトリを内側から順に削除する (削除できなくても例外は送出しない)
        /// </summary>
        /// <param name="fullFolderPath">保存先フォルダーの絶対パス</param>
        /// <param name="createdRootPath">この保存で新規に作成したディレクトリのうち最上位のもの</param>
        private static void TryDeleteEmptyDirectories(string fullFolderPath, string createdRootPath)
        {
            try
            {
                for (string? current = fullFolderPath; current != null && Directory.Exists(current); current = Path.GetDirectoryName(current))
                {
                    // 空でない場合は IOException になり、他の出力が置かれたフォルダーを消さない
                    Directory.Delete(current);

                    if (string.Equals(current, createdRootPath, StringComparison.OrdinalIgnoreCase))
                    {
                        break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 後始末は最善努力とし、元の例外を優先する
            }
        }


        /********************************************************************************/
        /*                                   ネスト型                                   */
        /********************************************************************************/
        /// <summary>
        /// 保存先への反映対象 1 ファイル分の状態を保持し、置き換えと巻き戻しを行う
        /// </summary>
        /// <remarks>
        /// ステージング済みファイルと退避ファイルは保存先フォルダー内に置くため、置き換えはすべて同一ボリューム内のリネームで完結する
        /// </remarks>
        private sealed class CommitEntry
        {
            /// <summary>反映先ファイルの絶対パス</summary>
            private readonly string _destinationPath;

            /// <summary>ステージング済みファイルの絶対パス</summary>
            private readonly string _stagedPath;

            /// <summary>既存の反映先ファイルの退避先の絶対パス</summary>
            private readonly string _backupPath;

            /// <summary>既存の反映先ファイルを退避済みの場合は <c>true</c></summary>
            private bool _backedUp;

            /// <summary>ステージング済みファイルを反映先へ配置済みの場合は <c>true</c></summary>
            private bool _installed;

            /// <summary>
            /// 反映先とステージング済みファイル・退避ファイルのパスを指定してインスタンスを生成する
            /// </summary>
            /// <param name="destinationPath">反映先ファイルの絶対パス</param>
            /// <param name="stagedPath">ステージング済みファイルの絶対パス</param>
            /// <param name="backupPath">既存の反映先ファイルの退避先の絶対パス</param>
            public CommitEntry(string destinationPath, string stagedPath, string backupPath)
            {
                _destinationPath = destinationPath;
                _stagedPath = stagedPath;
                _backupPath = backupPath;
            }

            /// <summary>
            /// 既存の反映先ファイルを退避したうえで、ステージング済みファイルを反映先へ配置する
            /// </summary>
            public void Install()
            {
                if (File.Exists(_destinationPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(_backupPath)!);
                    File.Move(_destinationPath, _backupPath);
                    _backedUp = true;
                }

                File.Move(_stagedPath, _destinationPath);
                _installed = true;
            }

            /// <summary>
            /// 反映前の状態へ戻す (戻せなかった場合も例外は送出しない)
            /// </summary>
            /// <returns>退避した既存ファイルを戻せなかった場合は <c>false</c></returns>
            public bool TryRollback()
            {
                if (_installed)
                {
                    TryRun(() => File.Delete(_destinationPath));
                }

                return !_backedUp || TryRun(() => File.Move(_backupPath, _destinationPath, overwrite: true));
            }

            /// <summary>
            /// ファイル操作を実行し、I/O 系の例外はログに記録して送出しない
            /// </summary>
            /// <param name="action">実行する操作</param>
            /// <returns>実行できた場合は <c>true</c></returns>
            private bool TryRun(Action action)
            {
                try
                {
                    action();
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // 巻き戻しは残りのファイルも続け、元の例外を優先する
                    ApplicationLogger.Error("Save", $"Failed to roll back a saved file: {Path.GetFileName(_destinationPath)}", ex);
                    return false;
                }
            }
        }
    }
}
