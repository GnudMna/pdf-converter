using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace PdfConverter.Services
{
    /// <summary>
    /// PDF ファイルを PDFium の文書として開き、パスワード・ファイルのバイト列・開いた文書をキャッシュする
    /// </summary>
    /// <remarks>
    /// 同一ファイルへの連続アクセス時のディスク I/O を削減するため、<see cref="MaxCacheableFileSizeBytes"/> 以下の PDF のみメモリキャッシュする<br/>
    /// ページ数取得とページ単位の描画 (プレビュー) では、直近に開いた文書を開いたまま再利用し、ページ移動ごとの読み込み・解析を省く<br/>
    /// メモリキャッシュの上限を超える PDF は、ファイル全体を読み込まず、PDFium が必要とした範囲だけをファイルから読む<br/>
    /// UI スレッドで実行されないよう、内部の await はすべて ConfigureAwait(false) とする
    /// </remarks>
    internal sealed class PdfDocumentProvider : IDisposable
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>メモリキャッシュの上限 (バイト)</summary>
        private const long MaxCacheableFileSizeBytes = 64L * 1024 * 1024;

        /// <summary>PDF ヘッダー (<c>%PDF</c>) を探索するファイル先頭からの最大オフセット (バイト)</summary>
        /// <remarks>PDF 仕様および PDFium と同じく、先頭 1024 バイト以内のヘッダーを許容する</remarks>
        private const int MaxPdfHeaderOffset = 1024;

        /// <summary>キャッシュの読み書きを保護するロックオブジェクト</summary>
        private readonly object _cacheLock = new object();

        /// <summary>パスワードを設定したファイルのパス (<see cref="_cacheLock"/> で保護する)</summary>
        private string? _passwordFilePath;

        /// <summary>設定されたパスワード (<see cref="_cacheLock"/> で保護する)</summary>
        private string? _password;

        /// <summary>現在キャッシュされているファイルのパス</summary>
        private string? _cachedFilePath;

        /// <summary>キャッシュされたファイルの生バイト列</summary>
        private byte[]? _cachedFileBytes;

        /// <summary>キャッシュ取得時点のファイル最終更新日時 (UTC)</summary>
        private DateTime _cachedFileLastWrite;

        /// <summary>開いたまま再利用する PDFium の文書 (<see cref="_cacheLock"/> で保護する)</summary>
        private CachedPdfDocument? _cachedDocument;

        /// <summary>破棄済みかどうか</summary>
        private bool _disposed;


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 指定ファイルを開くときに使うパスワードを設定する
        /// </summary>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <param name="password">パスワード (<c>null</c> の場合は設定を解除する)</param>
        public void SetPassword(string filePath, string? password)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

            lock (_cacheLock)
            {
                _passwordFilePath = password == null ? null : filePath;
                _password = password;
            }
        }

        /// <summary>
        /// 指定ファイルの PDFium の文書を、開いたままの文書があれば再利用し、なければ開いて取得する
        /// </summary>
        /// <remarks>
        /// ファイルパス・最終更新日時・ファイルサイズが一致する場合のみ再利用し、一致しない場合は開き直して古い文書を手放す<br/>
        /// <see cref="MaxCacheableFileSizeBytes"/> 以下の PDF はメモリキャッシュしたバイト列から、超える PDF はファイルから必要な範囲だけを読んで開く<br/>
        /// 呼び出し側は使用後に必ず <see cref="CachedPdfDocument.Release"/> を呼ぶこと
        /// </remarks>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>参照を 1 つ取得済みの文書</returns>
        /// <exception cref="FileNotFoundException">ファイルが存在しない場合</exception>
        /// <exception cref="PdfPasswordRequiredException">パスワードが必要、または設定したパスワードが正しくない場合</exception>
        /// <exception cref="InvalidDataException">PDF ファイルではない、または開けない場合</exception>
        /// <exception cref="ObjectDisposedException">破棄済みの場合</exception>
        public async Task<CachedPdfDocument> AcquireAsync(string filePath, CancellationToken cancellationToken)
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
            {
                throw new FileNotFoundException("PDF ファイルが見つかりません。", filePath);
            }

            DateTime lastWrite = fileInfo.LastWriteTimeUtc;
            long fileSize = fileInfo.Length;

            lock (_cacheLock)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_cachedDocument != null
                    && _cachedDocument.Matches(filePath, lastWrite, fileSize)
                    && _cachedDocument.TryAddReference())
                {
                    return _cachedDocument;
                }
            }

            string? password = GetPassword(filePath);
            PdfiumDocument document;
            if (fileSize <= MaxCacheableFileSizeBytes)
            {
                byte[] fileBytes = await GetFileBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
                document = await Task.Run(() => new PdfiumDocument(fileBytes, password), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                document = await Task.Run(() => OpenLargeFile(filePath, password), cancellationToken).ConfigureAwait(false);
            }

            var cachedDocument = new CachedPdfDocument(document, filePath, lastWrite, fileSize);
            CachedPdfDocument? previousDocument;
            lock (_cacheLock)
            {
                if (_disposed)
                {
                    document.Dispose();
                    throw new ObjectDisposedException(nameof(PdfDocumentProvider));
                }

                previousDocument = _cachedDocument;
                _cachedDocument = cachedDocument;
            }

            previousDocument?.Evict();
            return cachedDocument;
        }

        /// <summary>
        /// 開いたまま再利用する文書とは別に、呼び出し側が所有する文書を開く
        /// </summary>
        /// <remarks>
        /// 並列保存のワーカーごとに文書を開けるよう、同じ内容の文書を開き直す関数も返す<br/>
        /// <see cref="MaxCacheableFileSizeBytes"/> 以下の PDF はメモリキャッシュしたバイト列から、超える PDF はファイルから必要な範囲だけを読んで開く
        /// </remarks>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>開いた文書 (呼び出し側が破棄する)・同じ内容の文書を開く関数・PDF のファイルサイズ (バイト)</returns>
        /// <exception cref="FileNotFoundException">ファイルが存在しない場合</exception>
        /// <exception cref="PdfPasswordRequiredException">パスワードが必要、または設定したパスワードが正しくない場合</exception>
        /// <exception cref="InvalidDataException">PDF ファイルではない、または開けない場合</exception>
        public async Task<(PdfiumDocument Document, Func<PdfiumDocument> OpenDocument, long FileSize)> OpenOwnedAsync(string filePath, CancellationToken cancellationToken)
        {
            long fileSize = new FileInfo(filePath).Length;
            string? password = GetPassword(filePath);
            if (fileSize <= MaxCacheableFileSizeBytes)
            {
                byte[] fileBytes = await GetFileBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
                Func<PdfiumDocument> openFromBytes = () => new PdfiumDocument(fileBytes, password);
                PdfiumDocument document = await Task.Run(openFromBytes, cancellationToken).ConfigureAwait(false);
                return (document, openFromBytes, fileBytes.Length);
            }

            PdfiumDocument largeDocument = await Task.Run(() => OpenLargeFile(filePath, password), cancellationToken).ConfigureAwait(false);
            return (largeDocument, () => PdfiumDocument.OpenFile(filePath, password), fileSize);
        }

        /// <summary>
        /// 再利用のため開いている文書とメモリキャッシュを破棄する
        /// </summary>
        /// <remarks>使用中の文書は、使用が終わった時点で閉じる</remarks>
        public void Dispose()
        {
            CachedPdfDocument? cachedDocument;
            lock (_cacheLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _passwordFilePath = null;
                _password = null;
                cachedDocument = _cachedDocument;
                _cachedDocument = null;
                InvalidateCacheUnsafe();
            }

            cachedDocument?.Evict();
        }

        /// <summary>
        /// ファイル先頭 <see cref="MaxPdfHeaderOffset"/> バイト以内にある PDF マジックナンバー (<c>%PDF</c>) の位置を返す
        /// </summary>
        /// <param name="fileBytes">PDF ファイルのバイト配列</param>
        /// <returns>マジックナンバーの開始オフセット。見つからない場合は -1</returns>
        internal static int FindPdfHeaderOffset(byte[]? fileBytes)
        {
            if (fileBytes == null)
            {
                return -1;
            }

            int lastOffset = Math.Min(MaxPdfHeaderOffset, fileBytes.Length - 4);
            for (int offset = 0; offset <= lastOffset; offset++)
            {
                if (fileBytes[offset] == '%'
                    && fileBytes[offset + 1] == 'P'
                    && fileBytes[offset + 2] == 'D'
                    && fileBytes[offset + 3] == 'F')
                {
                    return offset;
                }
            }

            return -1;
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 指定ファイルに設定されたパスワードを取得する
        /// </summary>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <returns>設定されたパスワード。設定されていない場合は <c>null</c></returns>
        /// <remarks>パスは大文字小文字を区別せずに比較する。別のファイルが指定された場合は、保持しているパスワードを破棄する</remarks>
        private string? GetPassword(string filePath)
        {
            lock (_cacheLock)
            {
                if (_passwordFilePath == null)
                {
                    return null;
                }

                if (!string.Equals(_passwordFilePath, filePath, StringComparison.OrdinalIgnoreCase))
                {
                    _passwordFilePath = null;
                    _password = null;
                    return null;
                }

                return _password;
            }
        }

        /// <summary>
        /// ファイルパスと最終更新日時をキーにしたメモリキャッシュから読み込む
        /// </summary>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>PDF ファイルのバイト配列</returns>
        /// <remarks>ファイルが <see cref="MaxCacheableFileSizeBytes"/> を超える場合はキャッシュせず、ディスクから読み込んだバイト列をそのまま返す</remarks>
        private async Task<byte[]> GetFileBytesAsync(string filePath, CancellationToken cancellationToken = default)
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
            {
                throw new FileNotFoundException("PDF ファイルが見つかりません。", filePath);
            }

            DateTime lastWrite = fileInfo.LastWriteTimeUtc;
            long fileSize = fileInfo.Length;
            bool canCache = fileSize <= MaxCacheableFileSizeBytes;

            lock (_cacheLock)
            {
                if (canCache
                    && string.Equals(_cachedFilePath, filePath, StringComparison.OrdinalIgnoreCase)
                    && _cachedFileLastWrite == lastWrite
                    && _cachedFileBytes != null)
                {
                    return _cachedFileBytes;
                }
            }

            byte[] fileBytes = await Task.Run(() => File.ReadAllBytes(filePath)).ConfigureAwait(false);
            ValidatePdfHeader(fileBytes);

            lock (_cacheLock)
            {
                if (canCache)
                {
                    _cachedFilePath = filePath;
                    _cachedFileBytes = fileBytes;
                    _cachedFileLastWrite = lastWrite;
                }
                else
                {
                    InvalidateCacheUnsafe();
                }
            }

            return fileBytes;
        }

        /// <summary>メモリキャッシュを破棄する</summary>
        private void InvalidateCacheUnsafe()
        {
            _cachedFilePath = null;
            _cachedFileBytes = null;
            _cachedFileLastWrite = default;
        }

        /// <summary>
        /// メモリキャッシュの上限を超える PDF を、ヘッダーを検証したうえでファイル全体を読み込まずに開く
        /// </summary>
        /// <param name="filePath">PDF ファイルのパス</param>
        /// <param name="password">PDF を開くパスワード (パスワードなしの場合は <c>null</c>)</param>
        /// <returns>開いた文書</returns>
        /// <exception cref="InvalidDataException">PDF ファイルではない、または開けない場合</exception>
        private static PdfiumDocument OpenLargeFile(string filePath, string? password)
        {
            byte[] header;
            using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                header = new byte[(int)Math.Min(stream.Length, MaxPdfHeaderOffset + 4)];
                stream.ReadExactly(header);
            }

            ValidatePdfHeader(header);
            return PdfiumDocument.OpenFile(filePath, password);
        }

        /// <summary>
        /// ファイル先頭 <see cref="MaxPdfHeaderOffset"/> バイト以内に PDF マジックナンバー (<c>%PDF</c>) があることを検証する
        /// </summary>
        /// <param name="fileBytes">PDF ファイルのバイト配列</param>
        /// <exception cref="InvalidDataException">PDF ファイルではない場合</exception>
        private static void ValidatePdfHeader(byte[] fileBytes)
        {
            if (FindPdfHeaderOffset(fileBytes) < 0)
            {
                throw new InvalidDataException("PDF ファイルではありません。ファイルが破損している可能性があります。");
            }
        }
    }
}
