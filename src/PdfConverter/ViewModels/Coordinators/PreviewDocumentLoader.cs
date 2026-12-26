using System;
using System.Threading;
using System.Threading.Tasks;
using PdfConverter.Infrastructure;
using PdfConverter.Models;
using PdfConverter.Services;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// プレビューする入力ドキュメントを PDF として開き、ページ数を取得する
    /// </summary>
    /// <remarks>
    /// Word 文書は PDF へ変換したパスを返す。パスワードが必要な PDF は利用者に入力を求める<br/>
    /// 失敗時は、操作が最新の場合に限り読み込み済みの状態を消してステータスへ報告する
    /// </remarks>
    internal sealed class PreviewDocumentLoader
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>PDF 変換サービス</summary>
        private readonly IPdfConversionService _pdfService;

        /// <summary>入力ドキュメントから PDF ソースを提供するサービス</summary>
        private readonly IDocumentPdfSourceService _documentPdfSourceService;

        /// <summary>プレビュー操作の世代番号</summary>
        private readonly PreviewOperationTracker _operations;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 指定したサービスを使用してインスタンスを生成する
        /// </summary>
        /// <param name="pdfService">PDF 変換サービス</param>
        /// <param name="documentPdfSourceService">入力ドキュメントから PDF ソースを提供するサービス</param>
        /// <param name="operations">プレビュー操作の世代番号 (結果を反映するかどうかの判定に使う)</param>
        public PreviewDocumentLoader(
            IPdfConversionService pdfService,
            IDocumentPdfSourceService documentPdfSourceService,
            PreviewOperationTracker operations)
        {
            _pdfService = pdfService;
            _documentPdfSourceService = documentPdfSourceService;
            _operations = operations;
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 読み込み済みのドキュメントの状態 (ページ数・表示ページ・プレビュー画像・読み込み済みパス) を消す
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        public static void ClearLoadedDocument(IPreviewCoordinatorHost host)
        {
            host.PageCount = 0;
            host.DisplayedPageNumber = 0;
            host.PreviewImage = null;
            host.LoadedFilePath = null;
        }

        /// <summary>
        /// 入力ドキュメントについて保持している PDF ソース (Word から変換した PDF など) を破棄する
        /// </summary>
        /// <param name="sourcePath">入力ファイルの絶対パス</param>
        public void InvalidateSource(string sourcePath)
        {
            _documentPdfSourceService.Invalidate(sourcePath);
        }

        /// <summary>
        /// 入力ドキュメントから PDF レンダリング用のパスを取得する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="sourcePath">入力ファイルの絶対パス</param>
        /// <param name="operationGeneration">操作世代番号</param>
        /// <param name="cancellationToken">処理をキャンセルするためのトークン</param>
        /// <returns>PDF レンダリング用の絶対パス。失敗時・操作が最新でない場合は <c>null</c></returns>
        /// <exception cref="OperationCanceledException">キャンセルされた場合</exception>
        public async Task<string?> ResolvePdfPathAsync(
            IPreviewCoordinatorHost host,
            string sourcePath,
            long operationGeneration,
            CancellationToken cancellationToken)
        {
            bool isWordDocument = DocumentFileHelper.IsWordFile(sourcePath);
            try
            {
                Task<string> pdfPathTask = _documentPdfSourceService.GetPdfPathAsync(sourcePath, cancellationToken);

                // 変換済みの PDF を再利用する場合は即座に完了するため、変換中とは表示しない
                if (isWordDocument && !pdfPathTask.IsCompleted)
                {
                    CoordinatorHelpers.ReportWordToPdfConversionProgress(host);
                }

                string pdfPath = await pdfPathTask;
                cancellationToken.ThrowIfCancellationRequested();

                if (!_operations.IsCurrent(operationGeneration))
                {
                    return null;
                }

                return pdfPath;
            }
            catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
            {
                throw;
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Preview", isWordDocument ? "Word to PDF conversion failed" : "Failed to open PDF", ex);
                if (!_operations.IsCurrent(operationGeneration))
                {
                    return null;
                }

                ClearLoadedDocument(host);
                host.SetStatus(
                    isWordDocument
                        ? $"Word から PDF への変換に失敗しました: {ExceptionFormattingHelper.GetUserMessage(ex)}"
                        : $"PDF の読み込みに失敗しました: {ExceptionFormattingHelper.GetUserMessage(ex)}",
                    StatusKind.Error);
                return null;
            }
        }

        /// <summary>
        /// PDF のページ数を取得する (パスワードが必要な場合は入力を求め、正しいパスワードが入力されるか、キャンセルされるまで繰り返す)
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="pdfPath">PDF ファイルの絶対パス</param>
        /// <param name="operationGeneration">操作世代番号</param>
        /// <param name="cancellationToken">処理をキャンセルするためのトークン</param>
        /// <returns>PDF のページ数</returns>
        /// <exception cref="PdfPasswordRequiredException">パスワードの入力がキャンセルされた場合、または新しい操作が始まっていた場合</exception>
        public async Task<int> GetPageCountWithPasswordAsync(
            IPreviewCoordinatorHost host,
            string pdfPath,
            long operationGeneration,
            CancellationToken cancellationToken)
        {
            while (true)
            {
                try
                {
                    return await _pdfService.GetPdfPageCountAsync(pdfPath, cancellationToken);
                }
                catch (PdfPasswordRequiredException ex) when (_operations.IsCurrent(operationGeneration))
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    string? password = host.RequestPdfPassword(pdfPath, ex.WasPasswordProvided);
                    if (password == null)
                    {
                        throw;
                    }

                    _pdfService.SetPdfPassword(pdfPath, password);
                }
            }
        }
    }
}
