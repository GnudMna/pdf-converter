using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PdfConverter.Infrastructure;
using PdfConverter.Models;

namespace PdfConverter.Services
{
    /// <summary>
    /// バッチ / ヘッドレスモードでの PDF / Word 変換を実行する
    /// </summary>
    public sealed class BatchExportService : IBatchExportService
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>PDF 変換サービス</summary>
        private readonly IPdfConversionService _pdfConversionService;

        /// <summary>入力ドキュメントから PDF ソースを提供するサービス</summary>
        private readonly IDocumentPdfSourceService _documentPdfSourceService;

        /// <summary>保存済みの画像出力設定</summary>
        private readonly IImageExportSettings _imageExportSettings;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 指定したサービスを使用してバッチ変換を実行する
        /// </summary>
        /// <param name="pdfConversionService">PDF 変換サービス</param>
        /// <param name="documentPdfSourceService">入力ドキュメントから PDF ソースを提供するサービス</param>
        /// <param name="imageExportSettings">保存済みの画像出力設定</param>
        public BatchExportService(
            IPdfConversionService pdfConversionService,
            IDocumentPdfSourceService documentPdfSourceService,
            IImageExportSettings imageExportSettings)
        {
            _pdfConversionService = pdfConversionService;
            _documentPdfSourceService = documentPdfSourceService;
            _imageExportSettings = imageExportSettings;
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <inheritdoc/>
        /// <remarks>
        /// 呼び出し元 (App 起動時の UI スレッド) は完了を同期的に待つため、
        /// 処理全体をスレッドプール上で実行し、継続が呼び出し元の SynchronizationContext へ戻ってデッドロックしないようにする
        /// </remarks>
        public async Task<int> RunAsync(BatchCliOptions options, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);

            return await Task.Run(() => RunCoreAsync(options, cancellationToken), CancellationToken.None)
                .ConfigureAwait(false);
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>入力ファイルを順に変換する</summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>終了コード</returns>
        private async Task<int> RunCoreAsync(BatchCliOptions options, CancellationToken cancellationToken)
        {
            if (options.ShowHelp)
            {
                BatchConsoleHelper.WriteLine(BatchCliParser.GetHelpText());
                return BatchCliParser.SuccessExitCode;
            }

            // --resolution の妥当性は保存済みの方式にも依存するため解析時には判定できず、ここで入力の処理前に検証する
            if (!options.ExportPdfOnly
                && options.ResolutionValue != null
                && !ResolutionValueParser.TryParse(
                    options.ResolutionMode ?? _imageExportSettings.ResolutionMode,
                    options.ResolutionValue,
                    out _,
                    out string? argumentError))
            {
                WriteError($"--resolution の指定が不正です: {options.ResolutionValue} ({argumentError})");
                return BatchCliParser.InvalidArgumentsExitCode;
            }

            bool hasFailure = false;
            var usedOutputNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (string inputPath in options.InputFiles)
            {
                string normalizedPath;
                try
                {
                    normalizedPath = DocumentFileHelper.ValidateAndNormalizeSupportedDocumentPath(inputPath);
                }
                catch (Exception ex)
                {
                    hasFailure = true;
                    WriteError($"入力ファイルをスキップします: {inputPath} ({ExceptionFormattingHelper.GetUserMessage(ex)})");
                    continue;
                }

                try
                {
                    if (options.ExportPdfOnly)
                    {
                        await ExportPdfAsync(options, normalizedPath, usedOutputNames, cancellationToken);
                    }
                    else
                    {
                        await ExportImagesAsync(options, normalizedPath, usedOutputNames, cancellationToken);
                    }

                    if (!options.Quiet)
                    {
                        BatchConsoleHelper.WriteLine($"完了: {normalizedPath}");
                    }
                }
                catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
                {
                    WriteError("処理はキャンセルされました。");
                    return BatchCliParser.RuntimeErrorExitCode;
                }
                catch (Exception ex)
                {
                    hasFailure = true;
                    ApplicationLogger.Error("Batch", $"Batch export failed: file={Path.GetFileName(normalizedPath)}", ex);
                    WriteError($"エラー: {normalizedPath} ({ExceptionFormattingHelper.GetUserMessage(ex)})");
                }
                finally
                {
                    // 入力ごとに作られた Word の変換結果は再利用しないため、次の入力へ進む前に一時 PDF を削除する
                    _documentPdfSourceService.Invalidate(normalizedPath);
                }
            }

            return hasFailure ? BatchCliParser.RuntimeErrorExitCode : BatchCliParser.SuccessExitCode;
        }

        /// <summary>Word 文書を PDF として出力する</summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="sourcePath">入力ファイルの絶対パス</param>
        /// <param name="usedOutputNames">この実行で既に割り当てた出力名 (同名の入力が衝突しないよう連番を付けるために使う)</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        private async Task ExportPdfAsync(
            BatchCliOptions options,
            string sourcePath,
            ISet<string> usedOutputNames,
            CancellationToken cancellationToken)
        {
            if (!DocumentFileHelper.IsWordFile(sourcePath))
            {
                throw new InvalidOperationException("PDF ファイルには --export-pdf は使用できません。");
            }

            string outputName = AllocateOutputName(options, sourcePath, usedOutputNames);
            string destinationPath = ResolvePdfDestinationPath(options, outputName);
            if (File.Exists(destinationPath) && !options.OverwriteExisting)
            {
                throw new IOException($"出力先ファイルが既に存在します: {destinationPath} (--overwrite で上書きできます)");
            }

            if (!options.Quiet)
            {
                BatchConsoleHelper.WriteLine($"PDF 変換中: {Path.GetFileName(sourcePath)}");
            }

            string pdfPath = await _documentPdfSourceService.GetPdfPathAsync(sourcePath, cancellationToken);

            // 検証と変換が成功してからフォルダーを作り、失敗時に空フォルダーを残さない
            string? destinationDirectory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(destinationDirectory))
            {
                Directory.CreateDirectory(destinationDirectory);
            }

            await AtomicFileCopyHelper.CopyAsync(pdfPath, destinationPath, options.OverwriteExisting, cancellationToken);
            ApplicationLogger.Info("Batch", $"PDF export completed: {destinationPath}");
        }

        /// <summary>ドキュメントのページを画像として出力する</summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="sourcePath">入力ファイルの絶対パス</param>
        /// <param name="usedOutputNames">この実行で既に割り当てた出力名 (同名の入力が衝突しないよう連番を付けるために使う)</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        private async Task ExportImagesAsync(
            BatchCliOptions options,
            string sourcePath,
            ISet<string> usedOutputNames,
            CancellationToken cancellationToken)
        {
            OutputImageFormat format = options.Format ?? _imageExportSettings.OutputImageFormat;
            ResolutionMode resolutionMode = options.ResolutionMode ?? _imageExportSettings.ResolutionMode;
            string resolutionValue = options.ResolutionValue ?? ResolveOmittedResolutionValue(resolutionMode);
            bool preserveTransparency = options.PreserveTransparency
                ?? ImageExportSettings.ResolvePreserveTransparency(format, _imageExportSettings.PreserveTransparency);
            int jpegQuality = options.JpegQuality ?? JpegQuality.Resolve(_imageExportSettings.JpegQuality);

            if (!ResolutionValueParser.TryParse(resolutionMode, resolutionValue, out double parsedResolution, out string? resolutionError))
            {
                throw new InvalidOperationException(resolutionError);
            }

            string outputRoot = Path.GetFullPath(options.OutputPath.Trim().Trim('"'));

            // 出力フォルダーは作らない。検証が通った後に SavePdfPagesToImagesAsync が作成し、失敗時の後始末も担う
            // 複数入力では、画像を 1 か所に集めても衝突しないよう、画像名の文書名もサブフォルダー名 (連番付き) にそろえる
            string documentName;
            string outputFolder;
            if (options.InputFiles.Count > 1)
            {
                documentName = AllocateOutputName(options, sourcePath, usedOutputNames);
                outputFolder = Path.Combine(outputRoot, documentName);
            }
            else
            {
                documentName = PageImageFileNameHelper.GetDocumentName(sourcePath);
                outputFolder = outputRoot;
            }

            if (!options.Quiet)
            {
                BatchConsoleHelper.WriteLine($"変換中: {Path.GetFileName(sourcePath)} -> {outputFolder}");
            }

            string pdfPath = await _documentPdfSourceService.GetPdfPathAsync(sourcePath, cancellationToken);
            if (options.Password != null)
            {
                _pdfConversionService.SetPdfPassword(pdfPath, options.Password);
            }

            int pageCount = await GetPageCountAsync(pdfPath, options.Password != null, cancellationToken);

            bool saveAllPages = string.IsNullOrWhiteSpace(options.PageRange);
            IReadOnlyList<int>? pageIndexes = null;
            if (!string.IsNullOrWhiteSpace(options.PageRange))
            {
                pageIndexes = PageRangeParser.Parse(options.PageRange, pageCount);
            }

            EnsureOutputDirectoryIsWritable(options, outputFolder, documentName, pageIndexes, saveAllPages, pageCount, format);

            // Progress<T> は SynchronizationContext 経由で非同期に通知するため、出力漏れや順序の乱れを避けて同期的に書き出す
            IProgress<SaveProgressReport>? progress = options.Quiet
                ? null
                : new ConsoleProgress();

            await _pdfConversionService.SavePdfPagesToImagesAsync(
                pdfPath,
                pageIndexes,
                outputFolder,
                documentName,
                saveAllPages,
                resolutionMode,
                parsedResolution,
                format,
                preserveTransparency,
                jpegQuality,
                progress,
                cancellationToken);

            ApplicationLogger.Info(
                "Batch",
                $"Image export completed: file={Path.GetFileName(sourcePath)}, folder={outputFolder}, pages={pageCount}, format={format}");
        }

        /// <summary>PDF のページ数を取得する (パスワードの不足・不一致は <c>--password</c> の案内を付けて報告する)</summary>
        /// <param name="pdfPath">PDF ファイルの絶対パス</param>
        /// <param name="hasPassword"><c>--password</c> が指定されているかどうか</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>PDF のページ数</returns>
        /// <exception cref="InvalidDataException">パスワードが必要、または指定したパスワードが正しくない場合</exception>
        private async Task<int> GetPageCountAsync(string pdfPath, bool hasPassword, CancellationToken cancellationToken)
        {
            try
            {
                return await _pdfConversionService.GetPdfPageCountAsync(pdfPath, cancellationToken);
            }
            catch (PdfPasswordRequiredException ex)
            {
                string message = hasPassword
                    ? "--password に指定したパスワードが正しくありません。"
                    : "パスワードで保護された PDF です。--password でパスワードを指定してください。";
                throw new InvalidDataException(message, ex);
            }
        }

        /// <summary>上書きが許可されていない場合に、出力先に保存対象と同名の既存ファイルがないことを確認する</summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="outputFolder">出力フォルダー</param>
        /// <param name="documentName">出力ファイル名に使う文書名</param>
        /// <param name="pageIndexes">保存対象ページ</param>
        /// <param name="saveAllPages">全ページ保存かどうか</param>
        /// <param name="pageCount">総ページ数</param>
        /// <param name="format">出力形式</param>
        /// <exception cref="IOException">上書きが許可されておらず、同名の既存ファイルがある場合</exception>
        private static void EnsureOutputDirectoryIsWritable(
            BatchCliOptions options,
            string outputFolder,
            string documentName,
            IReadOnlyList<int>? pageIndexes,
            bool saveAllPages,
            int pageCount,
            OutputImageFormat format)
        {
            if (options.OverwriteExisting)
            {
                return;
            }

            IEnumerable<int> pages = saveAllPages || pageIndexes == null
                ? Enumerable.Range(0, pageCount)
                : pageIndexes;

            string? existingFile = pages
                .Select(index => Path.Combine(outputFolder, PageImageFileNameHelper.GetFileName(documentName, index, pageCount, format)))
                .FirstOrDefault(File.Exists);

            if (existingFile != null)
            {
                throw new IOException($"出力先に既存ファイルがあります: {existingFile} (--overwrite で上書きできます)");
            }
        }

        /// <summary>
        /// <c>--resolution</c> を省略した場合の解像度の数値を決める<br/>
        /// 保存済みの数値は保存済みの方式の値なので、別の方式には使わず、その方式の既定値にする
        /// </summary>
        /// <param name="mode">使用する解像度の指定方法</param>
        /// <returns>解像度の数値</returns>
        private string ResolveOmittedResolutionValue(ResolutionMode mode)
        {
            return mode == _imageExportSettings.ResolutionMode
                ? _imageExportSettings.ResolutionValue
                : ResolutionValueParser.GetDefaultValue(mode);
        }

        /// <summary>PDF 出力先パスを解決する</summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="outputName">出力ファイル名 (拡張子なし)</param>
        /// <returns>PDF 出力先の絶対パス</returns>
        private static string ResolvePdfDestinationPath(BatchCliOptions options, string outputName)
        {
            string outputPath = Path.GetFullPath(options.OutputPath.Trim().Trim('"'));
            if (outputPath.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            {
                if (options.InputFiles.Count > 1)
                {
                    throw new InvalidOperationException("複数ファイルを変換する場合、--output にはフォルダーを指定してください。");
                }

                return outputPath;
            }

            return Path.Combine(outputPath, outputName + ".pdf");
        }

        /// <summary>
        /// 入力ファイルの出力名 (画像の出力サブフォルダー名と画像名の文書名、または PDF のファイル名) を割り当てる<br/>
        /// 別フォルダーの同名ファイルなどで既に使われている場合は、<c>x_2</c>、<c>x_3</c> のように連番を付けて衝突を避ける
        /// </summary>
        /// <param name="options">バッチオプション</param>
        /// <param name="sourcePath">入力ファイルの絶対パス</param>
        /// <param name="usedOutputNames">この実行で既に割り当てた出力名 (割り当てた名前を追加する)</param>
        /// <returns>割り当てた出力名</returns>
        private static string AllocateOutputName(BatchCliOptions options, string sourcePath, ISet<string> usedOutputNames)
        {
            string baseName = SanitizeDirectoryName(Path.GetFileNameWithoutExtension(sourcePath));
            string outputName = baseName;
            for (int suffix = 2; !usedOutputNames.Add(outputName); suffix++)
            {
                outputName = $"{baseName}_{suffix}";
            }

            if (!string.Equals(outputName, baseName, StringComparison.Ordinal))
            {
                string message = $"同名の出力先があるため名前を変更します: {baseName} -> {outputName} ({sourcePath})";
                ApplicationLogger.Info("Batch", $"Output name changed: {baseName} -> {outputName}, file={Path.GetFileName(sourcePath)}");
                if (!options.Quiet)
                {
                    BatchConsoleHelper.WriteLine(message);
                }
            }

            return outputName;
        }

        /// <summary>フォルダー名として安全な文字列に変換する</summary>
        /// <param name="name">元の名前</param>
        /// <returns>サニタイズ後の名前</returns>
        private static string SanitizeDirectoryName(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return "output";
            }

            char[] invalidChars = Path.GetInvalidFileNameChars();
            var builder = new char[name.Length];
            for (int index = 0; index < name.Length; index++)
            {
                char current = name[index];
                builder[index] = invalidChars.Contains(current) ? '_' : current;
            }

            string sanitized = new string(builder).Trim();
            return string.IsNullOrWhiteSpace(sanitized) ? "output" : sanitized;
        }

        /// <summary>標準エラーへメッセージを出力する</summary>
        /// <param name="message">メッセージ</param>
        private static void WriteError(string message)
        {
            BatchConsoleHelper.WriteErrorLine(message);
        }


        /********************************************************************************/
        /*                                   ネスト型                                   */
        /********************************************************************************/
        /// <summary>
        /// 保存進捗を呼び出し元スレッドで即座に標準出力へ書き出す<br/>
        /// 保存先への反映後に再通知される完了メッセージなど、直前と同じ内容は出力しない
        /// </summary>
        private sealed class ConsoleProgress : IProgress<SaveProgressReport>
        {
            /// <summary>排他用オブジェクト</summary>
            private readonly object _lock = new object();

            /// <summary>直前に出力したメッセージ</summary>
            private string? _lastMessage;

            /// <inheritdoc/>
            public void Report(SaveProgressReport value)
            {
                string? message = value?.Message;
                lock (_lock)
                {
                    if (string.Equals(message, _lastMessage, StringComparison.Ordinal))
                    {
                        return;
                    }

                    _lastMessage = message;
                    BatchConsoleHelper.WriteLine(message);
                }
            }
        }
    }
}
