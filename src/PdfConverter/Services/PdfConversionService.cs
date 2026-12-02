using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using PdfConverter.Models;

namespace PdfConverter.Services
{
    /// <summary>
    /// PDFium (PDFiumCore) を使用して PDF ページを画像に変換・保存するサービス
    /// </summary>
    /// <remarks>
    /// 文書の読み込みとキャッシュは <see cref="PdfDocumentProvider"/>、描画倍率の計算は <see cref="PdfRenderScale"/>、
    /// 保存先への一括反映は <see cref="StagedFileCommitter"/> に委ねる<br/>
    /// 並列保存時はワーカーごとに PDFium の文書を開くため、
    /// ファイルサイズと描画サイズに応じて並列度を制限しメモリピークを抑える<br/>
    /// 描画サイズが <see cref="PdfiumDocument.MaxRenderPixels"/> を超えるページがある場合は、書き出しを始める前に中断する<br/>
    /// PDFium の呼び出しは <see cref="PdfiumDocument"/> がグローバルロックで直列化するため、
    /// 並列化で短縮されるのはビットマップ生成・画像エンコード・ファイル書き込みのみ<br/>
    /// PDF 解析やファイル反映が UI スレッドで実行されないよう、内部の await はすべて ConfigureAwait(false) とする
    /// </remarks>
    public sealed class PdfConversionService : IPdfConversionService, IDisposable
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>保存処理の並列ワーカー数の上限</summary>
        private const int MaxSaveParallelism = 4;

        /// <summary>フル並列を許可する PDF サイズの上限 (バイト)</summary>
        private const long SmallPdfThresholdBytes = 8L * 1024 * 1024;

        /// <summary>並列度を 2 に制限する PDF サイズの上限 (バイト)</summary>
        private const long MediumPdfThresholdBytes = 32L * 1024 * 1024;

        /// <summary>64 ビットプロセスで、透明度を保持して保存するときに全ワーカーが同時に描画してよい画素数の合計</summary>
        /// <remarks>描画中は 1 ページにつき BGRA32 のビットマップが複数同時に存在するため、メモリピークは画素数の 10 数倍 (バイト) になる</remarks>
        private const long SaveRenderPixelBudgetX64 = 200_000_000;

        /// <summary>32 ビットプロセスで、透明度を保持して保存するときに全ワーカーが同時に描画してよい画素数の合計</summary>
        private const long SaveRenderPixelBudgetX86 = 100_000_000;

        /// <summary>白背景で保存するときの画素数の上限を、透明度を保持する場合の何倍にするか</summary>
        /// <remarks>白背景は PDFium が BGR24 へ直接描画し、合成用のバッファーも不要なため、1 画素あたりのメモリが減る</remarks>
        private const double OpaqueSaveRenderPixelBudgetFactor = 1.5;

        /// <summary>文書の読み込みとキャッシュ</summary>
        private readonly PdfDocumentProvider _documentProvider = new PdfDocumentProvider();


        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>実行中のプロセスで、透明度を保持して保存するときに全ワーカーが同時に描画してよい画素数の合計</summary>
        private static long SaveRenderPixelBudget => Environment.Is64BitProcess ? SaveRenderPixelBudgetX64 : SaveRenderPixelBudgetX86;


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <inheritdoc/>
        public void SetPdfPassword(string filePath, string? password)
        {
            _documentProvider.SetPassword(filePath, password);
        }

        /// <inheritdoc/>
        public async Task<BitmapSource> ConvertPdfPageToImageAsync(string filePath, int pageIndex, ResolutionMode mode = ResolutionMode.Default, double value = 0, bool preserveTransparency = true, CancellationToken cancellationToken = default)
        {
            CachedPdfDocument cachedDocument = await _documentProvider.AcquireAsync(filePath, cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    PdfiumDocument document = cachedDocument.Document;
                    ValidatePageIndex(document, pageIndex);
                    double renderScale = PdfRenderScale.Compute(document, pageIndex, mode, value);
                    return RenderPage(document, pageIndex, renderScale, preserveTransparency, cancellationToken);
                }, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                cachedDocument.Release();
            }
        }

        /// <inheritdoc/>
        public async Task<PdfPagePreview> RenderPdfPagePreviewAsync(string filePath, int pageIndex, ResolutionMode mode, double value, bool preserveTransparency, int maxPixelWidth, int maxPixelHeight, CancellationToken cancellationToken = default)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(maxPixelWidth, 1);
            ArgumentOutOfRangeException.ThrowIfLessThan(maxPixelHeight, 1);

            CachedPdfDocument cachedDocument = await _documentProvider.AcquireAsync(filePath, cancellationToken).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    PdfiumDocument document = cachedDocument.Document;
                    ValidatePageIndex(document, pageIndex);
                    double renderScale = PdfRenderScale.Compute(document, pageIndex, mode, value);

                    // 出力解像度で描画できないページは、縮小すれば描画できても保存時と同じく失敗させる
                    (int outputWidth, int outputHeight) = document.GetRenderSize(pageIndex, renderScale);
                    (double pageWidth, double pageHeight) = document.GetPageSize(pageIndex);
                    double previewScale = PdfRenderScale.ComputePreview(pageWidth, pageHeight, renderScale, maxPixelWidth, maxPixelHeight);

                    BitmapSource image = RenderPage(document, pageIndex, previewScale, preserveTransparency, cancellationToken);
                    return new PdfPagePreview(image, outputWidth, outputHeight);
                }, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                cachedDocument.Release();
            }
        }

        /// <inheritdoc/>
        public async Task<int> GetPdfPageCountAsync(string filePath, CancellationToken cancellationToken = default)
        {
            CachedPdfDocument cachedDocument = await _documentProvider.AcquireAsync(filePath, cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                return cachedDocument.Document.PageCount;
            }
            finally
            {
                cachedDocument.Release();
            }
        }

        /// <inheritdoc/>
        public async Task SavePdfPagesToImagesAsync(string filePath, IEnumerable<int>? pageIndexes, string folderPath, string documentName, bool saveAllPages, ResolutionMode mode = ResolutionMode.Default, double value = 0, OutputImageFormat format = OutputImageFormat.Png, bool preserveTransparency = true, int jpegQuality = JpegQuality.Default, IProgress<SaveProgressReport>? progress = null, CancellationToken cancellationToken = default)
        {
            if (format == OutputImageFormat.Jpeg && !JpegQuality.IsValid(jpegQuality))
            {
                throw new ArgumentOutOfRangeException(nameof(jpegQuality), jpegQuality, $"JPEG 品質は {JpegQuality.Min}〜{JpegQuality.Max} で指定してください。");
            }

            if (!File.Exists(filePath))
            {
                throw new FileNotFoundException("PDF ファイルが見つかりません。", filePath);
            }

            if (string.IsNullOrWhiteSpace(folderPath))
            {
                throw new ArgumentException("保存先フォルダーのパスが指定されていません。", nameof(folderPath));
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(documentName);

            (PdfiumDocument firstDocument, Func<PdfiumDocument> openDocument, long fileSize) = await _documentProvider.OpenOwnedAsync(filePath, cancellationToken).ConfigureAwait(false);

            // 幅・高さ指定ではページサイズが混在する PDF でも各ページが指定サイズになるよう、ページごとに倍率を求める
            // 描画サイズが上限を超えるページがあれば、何も書き出さないうちに中断する
            int pageCount;
            List<int> pagesToSave;
            Dictionary<int, double> renderScaleByPage;
            long maxPagePixels = 0;
            using (PdfiumDocument document = firstDocument)
            {
                cancellationToken.ThrowIfCancellationRequested();

                pageCount = document.PageCount;
                pagesToSave = ResolvePagesToSave(pageIndexes, saveAllPages, pageCount);
                renderScaleByPage = pagesToSave.ToDictionary(
                    pageIndex => pageIndex,
                    pageIndex => PdfRenderScale.Compute(document, pageIndex, mode, value));

                foreach (int pageIndex in pagesToSave)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    (int width, int height) = document.GetRenderSize(pageIndex, renderScaleByPage[pageIndex]);
                    maxPagePixels = Math.Max(maxPagePixels, (long)width * height);
                }
            }

            int total = pagesToSave.Count;
            int completedCount = 0;
            object progressLock = new object();

            // 失敗・キャンセル時に保存先へ部分出力を残さないため、保存先フォルダー内のステージングディレクトリへ書き出してから一括反映する
            using (StagedFileCommitter committer = StagedFileCommitter.Create(folderPath))
            {
                string stagingDirectory = committer.StagingDirectory;

                // ワーカー内では 1 つの文書を担当ページすべてで再利用し、ページごとの読み込みコストを削減する
                // 大容量 PDF では文書ごとのネイティブメモリが積み上がるため、ファイルサイズに応じて並列度を抑える
                // 高解像度ではページごとのビットマップが大きくなるため、描画サイズに応じても並列度を抑える
                int maxParallelism = ResolveSaveParallelism(Environment.ProcessorCount, fileSize, maxPagePixels, IsTransparencyPreserved(format, preserveTransparency) ? SaveRenderPixelBudget : (long)(SaveRenderPixelBudget * OpaqueSaveRenderPixelBudgetFactor));
                List<List<int>> partitions = PartitionPages(pagesToSave, maxParallelism);

                // いずれかのワーカーが失敗したら残りのワーカーも打ち切り、結果が出ない描画を続けないようにする
                using (CancellationTokenSource workerCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    CancellationToken workerToken = workerCts.Token;

                    var tasks = partitions
                        .Where(partition => partition.Count > 0)
                        .Select(partition => Task.Run(() =>
                        {
                            try
                            {
                                using (PdfiumDocument document = openDocument())
                                {
                                    foreach (int pageIndex in partition)
                                    {
                                        workerToken.ThrowIfCancellationRequested();

                                        SavePageToFile(document, pageIndex, renderScaleByPage[pageIndex], pageCount, stagingDirectory, documentName, format, preserveTransparency, jpegQuality);

                                        // 件数の加算から通知までを同じロックで行い、並列ワーカー間で進捗が逆戻りしないようにする
                                        lock (progressLock)
                                        {
                                            completedCount++;
                                            progress?.Report(new SaveProgressReport(completedCount * 100.0 / total, $"保存中... {completedCount}/{total} ページ"));
                                        }
                                    }
                                }
                            }
                            catch (Exception ex) when (ex is not OperationCanceledException)
                            {
                                workerCts.Cancel();
                                throw;
                            }
                        }, workerToken))
                        .ToList();

                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }

                // 全ページの書き出し後に要求されたキャンセルでも、保存先へ反映せずに中断する
                cancellationToken.ThrowIfCancellationRequested();

                committer.Commit(pagesToSave.Select(pageIndex => PageImageFileNameHelper.GetFileName(documentName, pageIndex, pageCount, format)));

                if (progress != null)
                {
                    progress.Report(new SaveProgressReport(100.0, $"保存中... {total}/{total} ページ"));
                }
            }
        }

        /// <summary>
        /// 再利用のため開いている文書とメモリキャッシュを破棄する
        /// </summary>
        /// <remarks>使用中の文書は、使用が終わった時点で閉じる</remarks>
        public void Dispose()
        {
            _documentProvider.Dispose();
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 保存対象ページ一覧を解決する
        /// </summary>
        /// <param name="pageIndexes">保存対象のページインデックス一覧</param>
        /// <param name="saveAllPages"><c>true</c> の場合は全ページを保存する</param>
        /// <param name="pageCount">PDF のページ数</param>
        /// <returns>保存対象のページインデックス一覧</returns>
        /// <exception cref="ArgumentException">全ページ保存が指定されておらず、ページインデックス一覧が <c>null</c> または空の場合</exception>
        /// <exception cref="ArgumentOutOfRangeException">範囲外のページインデックスが含まれている場合</exception>
        private static List<int> ResolvePagesToSave(IEnumerable<int>? pageIndexes, bool saveAllPages, int pageCount)
        {
            if (saveAllPages)
            {
                return Enumerable.Range(0, pageCount).ToList();
            }

            if (pageIndexes == null)
            {
                throw new ArgumentException("有効なページインデックス一覧または'全ページを保存'を選択してください。");
            }

            List<int> pagesToSave = pageIndexes.Distinct().OrderBy(x => x).ToList();
            if (pagesToSave.Count == 0)
            {
                throw new ArgumentException("保存対象のページが指定されていません。", nameof(pageIndexes));
            }

            if (pagesToSave.Any(index => index < 0 || index >= pageCount))
            {
                throw new ArgumentOutOfRangeException(nameof(pageIndexes), "範囲外のページインデックスが含まれています。PDF のページ数内で指定してください。");
            }

            return pagesToSave;
        }

        /// <summary>
        /// 保存処理の並列ワーカー数を CPU コア数・PDF サイズ・描画サイズから決定する
        /// </summary>
        /// <param name="processorCount">利用可能な論理プロセッサ数</param>
        /// <param name="fileSizeBytes">PDF ファイルサイズ (バイト)</param>
        /// <param name="maxPagePixels">保存対象ページのうち最大の描画画素数</param>
        /// <param name="pixelBudget">全ワーカーで同時に描画してよい画素数の合計</param>
        /// <returns>1 以上の並列ワーカー数</returns>
        internal static int ResolveSaveParallelism(int processorCount, long fileSizeBytes, long maxPagePixels, long pixelBudget)
        {
            int cpuBound = Math.Max(1, Math.Min(processorCount, MaxSaveParallelism));

            int fileSizeBound;
            if (fileSizeBytes <= SmallPdfThresholdBytes)
            {
                fileSizeBound = cpuBound;
            }
            else if (fileSizeBytes <= MediumPdfThresholdBytes)
            {
                fileSizeBound = Math.Min(cpuBound, 2);
            }
            else
            {
                fileSizeBound = 1;
            }

            if (maxPagePixels <= 0)
            {
                return fileSizeBound;
            }

            long pixelBound = Math.Max(1, pixelBudget / maxPagePixels);
            return (int)Math.Min(fileSizeBound, pixelBound);
        }

        /// <summary>
        /// ページ一覧を並列ワーカー数に応じて分割する
        /// </summary>
        /// <param name="pages">0 始まりのページインデックス一覧</param>
        /// <param name="partitionCount">分割するパーティション数</param>
        /// <returns>分割されたページインデックスのリスト</returns>
        private static List<List<int>> PartitionPages(List<int> pages, int partitionCount)
        {
            var partitions = Enumerable.Range(0, partitionCount)
                .Select(_ => new List<int>())
                .ToList();

            for (int i = 0; i < pages.Count; i++)
            {
                partitions[i % partitionCount].Add(pages[i]);
            }

            return partitions;
        }

        /// <summary>
        /// ページインデックスが文書の範囲内であることを検証する
        /// </summary>
        /// <param name="document">PDF 文書</param>
        /// <param name="pageIndex">ページインデックス</param>
        /// <exception cref="ArgumentOutOfRangeException">範囲外の場合</exception>
        private static void ValidatePageIndex(PdfiumDocument document, int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= document.PageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(pageIndex), "ページインデックスが範囲外です。");
            }
        }

        /// <summary>
        /// 指定ページをビットマップとして描画する
        /// </summary>
        /// <param name="document">PDF 文書</param>
        /// <param name="pageIndex">ページインデックス</param>
        /// <param name="renderScale">描画倍率</param>
        /// <param name="preserveTransparency"><c>true</c> の場合は透明度を保持する</param>
        /// <param name="cancellationToken">キャンセルトークン</param>
        /// <returns>ビットマップ</returns>
        /// <exception cref="OperationCanceledException">キャンセル要求が発生した場合</exception>
        private static BitmapSource RenderPage(PdfiumDocument document, int pageIndex, double renderScale, bool preserveTransparency, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // 白背景は PDFium の描画時に塗りつぶすため、別バッファーへの合成は不要
            return document.RenderPage(pageIndex, renderScale, opaqueWhiteBackground: !preserveTransparency);
        }

        /// <summary>
        /// 保存時に透明度を保持するかどうかを返す (透明度に対応しない形式では常に <c>false</c>)
        /// </summary>
        /// <param name="format">出力画像形式</param>
        /// <param name="preserveTransparency">透明度保持の指定</param>
        /// <returns><c>true</c>: 透明度を保持する / <c>false</c>: 白背景にする</returns>
        private static bool IsTransparencyPreserved(OutputImageFormat format, bool preserveTransparency)
        {
            return preserveTransparency && ImageBitmapHelper.SupportsTransparency(format);
        }

        /// <summary>
        /// 指定ページを画像ファイルとして保存する
        /// </summary>
        /// <param name="document">PDF 文書</param>
        /// <param name="pageIndex">ページインデックス</param>
        /// <param name="renderScale">描画倍率</param>
        /// <param name="pageCount">PDF の総ページ数 (ファイル名のゼロ埋め桁数に使用)</param>
        /// <param name="folderPath">保存先フォルダーのパス</param>
        /// <param name="documentName">出力ファイル名に使う文書名</param>
        /// <param name="format">出力画像形式</param>
        /// <param name="preserveTransparency"><c>true</c> の場合は透明度を保持する</param>
        /// <param name="jpegQuality">JPEG 品質 (1〜100。JPEG 以外の形式では無視する)</param>
        private static void SavePageToFile(PdfiumDocument document, int pageIndex, double renderScale, int pageCount, string folderPath, string documentName, OutputImageFormat format, bool preserveTransparency, int jpegQuality)
        {
            bool effectivePreserveTransparency = IsTransparencyPreserved(format, preserveTransparency);
            BitmapSource processed = document.RenderPage(pageIndex, renderScale, opaqueWhiteBackground: !effectivePreserveTransparency);
            string outputPath = Path.Combine(folderPath, PageImageFileNameHelper.GetFileName(documentName, pageIndex, pageCount, format));
            ImageBitmapHelper.SaveToFile(processed, outputPath, format, jpegQuality);
        }
    }
}
