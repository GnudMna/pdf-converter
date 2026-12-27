using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using PdfConverter.Infrastructure;
using PdfConverter.Models;
using PdfConverter.Services;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// PDF 読み込み・プレビュー生成・ページナビゲーションを担当する
    /// </summary>
    /// <remarks>
    /// プレビューは出力解像度を上限に、プレビュー画像を表示する領域のサイズへ縮小して描画する<br/>
    /// 操作の世代管理は <see cref="PreviewOperationTracker"/>、ドキュメントの読み込みとページ数の取得は <see cref="PreviewDocumentLoader"/>、
    /// ページ番号の検証は <see cref="PreviewPageNumberResolver"/>、表示領域に応じた描画サイズは <see cref="PreviewViewportSizing"/> に委ねる
    /// </remarks>
    internal sealed class PdfPreviewCoordinator : IPdfPreviewCoordinator
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>表示領域の拡大が落ち着いてからプレビューを描画し直すまでの待機時間 (ミリ秒)</summary>
        internal const int ViewportRefreshDelayMilliseconds = 300;


        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>PDF 変換サービス</summary>
        private readonly IPdfConversionService _pdfService;

        /// <summary>プレビュー操作の世代番号と実行中のプレビュータスク</summary>
        private readonly PreviewOperationTracker _operations = new PreviewOperationTracker();

        /// <summary>入力ドキュメントの読み込みとページ数の取得</summary>
        private readonly PreviewDocumentLoader _documentLoader;

        /// <summary>読み込み中にプレビューの再生成が要求されたかどうか</summary>
        private bool _isRefreshRequestedDuringLoad;

        /// <summary>出力解像度の画像を生成中かどうか</summary>
        private bool _isRenderingOutputImage;

        /// <summary>保存・出力解像度の画像の生成中にプレビューの再生成が要求されたかどうか</summary>
        private bool _isRefreshRequestedDuringExclusiveOperation;

        /// <summary>アクティブなプレビュー UI フィードバック</summary>
        private PreviewUiFeedback? _activePreviewUiFeedback;

        /// <summary>直近に表示したプレビューの描画条件と結果</summary>
        private PreviewRenderState? _lastPreview;

        /// <summary>表示領域のサイズ変更の通知の世代番号 (待機中に次の通知が来た再描画を取りやめるために使う)</summary>
        private long _viewportChangeGeneration;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 指定したサービスを使用して PDF 読み込み・プレビュー生成・ページナビゲーションを担当する
        /// </summary>
        /// <param name="pdfService">PDF 変換サービス</param>
        /// <param name="documentPdfSourceService">入力ドキュメントから PDF ソースを提供するサービス</param>
        public PdfPreviewCoordinator(
            IPdfConversionService pdfService,
            IDocumentPdfSourceService documentPdfSourceService)
        {
            _pdfService = pdfService;
            _documentLoader = new PreviewDocumentLoader(pdfService, documentPdfSourceService, _operations);
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// <see cref="IPreviewCoordinatorHost.FilePath"/> の PDF / Word ファイルを検証して読み込み、ページ数取得とプレビュー生成を開始する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="forceReload">強制的に再読み込みするかどうか</param>
        public void LoadFromPath(IPreviewCoordinatorHost host, bool forceReload = false)
        {
            if (string.IsNullOrWhiteSpace(host.FilePath))
            {
                return;
            }

            if (host.IsSaving)
            {
                host.SetStatus(DocumentFileHelper.BusyLoadRejectedMessage, StatusKind.Warning);
                return;
            }

            SupportedDocumentPathError pathError =
                DocumentFileHelper.ResolveSupportedDocumentPath(host.FilePath, out string? normalizedPath);
            if (pathError != SupportedDocumentPathError.None)
            {
                PreviewDocumentLoader.ClearLoadedDocument(host);
                StatusKind statusKind = pathError == SupportedDocumentPathError.UnsupportedExtension
                    ? StatusKind.Warning
                    : StatusKind.Error;
                host.SetStatus(DocumentFileHelper.GetSupportedDocumentPathErrorMessage(pathError), statusKind);
                return;
            }

            host.FilePath = normalizedPath!;

            if (!forceReload && string.Equals(host.FilePath, host.LoadedFilePath, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!string.IsNullOrEmpty(host.LoadedFilePath)
                && !string.Equals(host.FilePath, host.LoadedFilePath, StringComparison.OrdinalIgnoreCase))
            {
                _documentLoader.InvalidateSource(host.LoadedFilePath);
            }

            host.LoadedFilePath = host.FilePath;
            host.SetStatus("ファイルを読み込み中...", StatusKind.Progress);
            ApplicationLogger.Info("Preview", $"Loading document: {Path.GetFileName(host.FilePath)}");
            long operationGeneration = BeginPreviewOperation(host);

            // 前のファイルのページ数を残すと、読み込み中の操作がそれを根拠に読み込みを取り消してしまう
            host.PageCount = 0;
            host.DisplayedPageNumber = 0;
            // 読み込みの中止や描画の失敗の後に、前のファイルの画像を表示・コピーできないようにする
            host.PreviewImage = null;
            _operations.MarkLoading(operationGeneration);
            _isRefreshRequestedDuringLoad = false;
            _isRefreshRequestedDuringExclusiveOperation = false;
            _operations.Track(LoadPageCountAndConvertAsync(host, operationGeneration));
        }

        /// <summary>
        /// PDF が読み込み済みのとき、現在の解像度設定でプレビューを再生成する
        /// </summary>
        /// <remarks>
        /// 読み込み中は読み込みを取り消さず、読み込みの完了後に再生成する<br/>
        /// 保存中・出力解像度の画像の生成中も処理を取り消さず、<see cref="ResumeDeferredRefresh"/> で 1 回だけ再生成する
        /// </remarks>
        /// <param name="host">メインビューモデル</param>
        /// <returns>非同期操作のタスク</returns>
        public Task RefreshIfLoadedAsync(IPreviewCoordinatorHost host)
        {
            return RefreshAsync(host, isAutomatic: false);
        }

        /// <summary>
        /// PDF が読み込み済みのとき、現在の解像度設定でプレビューを再生成する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="isAutomatic">利用者の操作を受けない自動の再描画かどうか (警告・エラーの表示を残す)</param>
        /// <returns>非同期操作のタスク</returns>
        private Task RefreshAsync(IPreviewCoordinatorHost host, bool isAutomatic)
        {
            if (string.IsNullOrEmpty(host.FilePath))
            {
                return Task.CompletedTask;
            }

            if (host.IsSaving || _isRenderingOutputImage)
            {
                _isRefreshRequestedDuringExclusiveOperation = true;
                return Task.CompletedTask;
            }

            if (_operations.IsLoadInProgress)
            {
                _isRefreshRequestedDuringLoad = true;
                return Task.CompletedTask;
            }

            if (host.PageCount <= 0)
            {
                return Task.CompletedTask;
            }

            long operationGeneration = BeginPreviewOperation(host);
            return ConvertAsync(host, operationGeneration, showFieldValidation: false, manageBusyState: true, useDisplayedPage: true, keepNotices: isAutomatic);
        }

        /// <summary>
        /// 読み込み済み PDF のプレビュー再生成をスケジュールする
        /// </summary>
        /// <remarks>プロパティセッターなど UI スレッドから呼び出す用途向け</remarks>
        /// <param name="host">メインビューモデル</param>
        public void RequestRefreshIfLoaded(IPreviewCoordinatorHost host)
        {
            _operations.Track(RefreshIfLoadedAsync(host));
        }

        /// <inheritdoc/>
        public void ResumeDeferredRefresh(IPreviewCoordinatorHost host)
        {
            if (!_isRefreshRequestedDuringExclusiveOperation || host.IsSaving || _isRenderingOutputImage)
            {
                return;
            }

            _isRefreshRequestedDuringExclusiveOperation = false;
            _operations.Track(RefreshAsync(host, isAutomatic: true));
        }

        /// <summary>
        /// 指定されたページに移動し、プレビューを更新する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>非同期操作のタスク</returns>
        public async Task GoToPageAsync(IPreviewCoordinatorHost host)
        {
            if (host.PageCount <= 0)
            {
                host.SetStatus("ページ数が不明です。PDF を読み込んでください。", StatusKind.Warning);
                return;
            }

            long operationGeneration = BeginPreviewOperation(host);
            await ConvertAsync(host, operationGeneration, showFieldValidation: true, manageBusyState: true);
        }

        /// <summary>
        /// 前のページに移動し、プレビューを更新する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>非同期操作のタスク</returns>
        public async Task GoToPreviousPageAsync(IPreviewCoordinatorHost host)
        {
            if (host.CurrentPreviewPage <= 1)
            {
                return;
            }

            host.PageNumber = (host.CurrentPreviewPage - 1).ToString(CultureInfo.CurrentCulture);
            long operationGeneration = BeginPreviewOperation(host);
            await ConvertAsync(host, operationGeneration, showFieldValidation: true, manageBusyState: true);
        }

        /// <summary>
        /// 次のページに移動し、プレビューを更新する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>非同期操作のタスク</returns>
        public async Task GoToNextPageAsync(IPreviewCoordinatorHost host)
        {
            if (host.CurrentPreviewPage >= host.PageCount)
            {
                return;
            }

            host.PageNumber = (host.CurrentPreviewPage + 1).ToString(CultureInfo.CurrentCulture);
            long operationGeneration = BeginPreviewOperation(host);
            await ConvertAsync(host, operationGeneration, showFieldValidation: true, manageBusyState: true);
        }

        /// <summary>
        /// プレビュー画像を表示する領域のサイズ変更を通知し、表示中のプレビューが粗くなる場合は少し待ってから描画し直す
        /// </summary>
        /// <remarks>
        /// ウィンドウのリサイズ中に描画を繰り返さないよう、最後の通知から <see cref="ViewportRefreshDelayMilliseconds"/> 待ってから描画する<br/>
        /// 表示領域が縮んだ場合は、表示中の画像を縮小表示すれば足りるため描画し直さない
        /// </remarks>
        /// <param name="host">メインビューモデル</param>
        public void NotifyPreviewViewportChanged(IPreviewCoordinatorHost host)
        {
            if (!NeedsSharperPreview(host))
            {
                return;
            }

            long viewportChangeGeneration = Interlocked.Increment(ref _viewportChangeGeneration);
            _operations.Track(RefreshAfterViewportSettlesAsync(host, viewportChangeGeneration));
        }

        /// <summary>
        /// 表示中のプレビューと同じページ・設定の画像を出力解像度で取得する
        /// </summary>
        /// <remarks>
        /// プレビューが表示サイズに縮小されている場合のみ出力解像度で描画し直し、それ以外は表示中の画像をそのまま返す<br/>
        /// 描画し直す間は処理中とし、キャンセル操作で中断できる<br/>
        /// 設定変更による再描画が進行中の場合は、その完了を待ってから最新の設定の画像を取得する
        /// </remarks>
        /// <param name="host">メインビューモデル</param>
        /// <returns>出力解像度の画像。プレビューがない・キャンセル・失敗の場合は <c>null</c> (キャンセル・失敗時のステータスは設定済み)</returns>
        public async Task<BitmapSource?> GetOutputResolutionPreviewImageAsync(IPreviewCoordinatorHost host)
        {
            await _operations.WaitForPendingAsync();

            try
            {
                _isRenderingOutputImage = true;
                return await RenderOutputResolutionPreviewImageAsync(host);
            }
            finally
            {
                _isRenderingOutputImage = false;
                ResumeDeferredRefresh(host);
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 新しいプレビュー操作を開始し、進行中の操作をキャンセルする
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>今回の操作世代番号</returns>
        private long BeginPreviewOperation(IPreviewCoordinatorHost host)
        {
            host.PrepareCancellation();
            return _operations.Begin();
        }

        /// <summary>
        /// 表示中のプレビューと同じページ・設定の画像を出力解像度で生成する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>出力解像度の画像。プレビューがない・キャンセル・失敗の場合は <c>null</c></returns>
        private async Task<BitmapSource?> RenderOutputResolutionPreviewImageAsync(IPreviewCoordinatorHost host)
        {
            BitmapSource? displayedImage = host.PreviewImage;
            PreviewRenderState? lastPreview = _lastPreview;
            if (lastPreview == null || !lastPreview.IsDisplayedAndDownscaled(displayedImage))
            {
                return displayedImage;
            }

            long operationGeneration = BeginPreviewOperation(host);
            CancellationToken cancellationToken = host.GetCancellationToken();
            host.IsBusy = true;
            host.SetStatus("出力解像度の画像を生成中...", StatusKind.Progress);

            try
            {
                BitmapSource image = await _pdfService.ConvertPdfPageToImageAsync(
                    lastPreview.PdfPath,
                    lastPreview.PageIndex,
                    lastPreview.ResolutionMode,
                    lastPreview.ResolutionValue,
                    lastPreview.PreserveTransparency,
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                return _operations.IsCurrent(operationGeneration) ? image : null;
            }
            catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
            {
                if (_operations.IsCurrent(operationGeneration))
                {
                    host.SetStatus("画像の生成をキャンセルしました。", StatusKind.Info);
                }

                return null;
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Preview", "Failed to render output resolution image", ex);
                if (_operations.IsCurrent(operationGeneration))
                {
                    host.SetStatus($"出力解像度の画像の生成に失敗しました: {ExceptionFormattingHelper.GetUserMessage(ex)}", StatusKind.Error);
                }

                return null;
            }
            finally
            {
                if (_operations.IsCurrent(operationGeneration))
                {
                    host.IsBusy = false;
                    host.DisposeCancellation();
                }
            }
        }

        /// <summary>
        /// PDF のページ数を取得し、プレビューを生成する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="operationGeneration">操作世代番号</param>
        /// <returns>非同期操作のタスク</returns>
        private async Task LoadPageCountAndConvertAsync(IPreviewCoordinatorHost host, long operationGeneration)
        {
            if (string.IsNullOrEmpty(host.FilePath))
            {
                return;
            }

            host.ProgressValue = 0;
            host.IsBusy = true;
            host.IsProgressBarVisible = true;
            CancellationToken cancellationToken = host.GetCancellationToken();
            string loadingPath = host.FilePath;

            try
            {
                try
                {
                    string? pdfPath = await _documentLoader.ResolvePdfPathAsync(host, loadingPath, operationGeneration, cancellationToken);
                    if (pdfPath == null)
                    {
                        return;
                    }

                    int pageCount = await _documentLoader.GetPageCountWithPasswordAsync(host, pdfPath, operationGeneration, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!_operations.IsCurrent(operationGeneration))
                    {
                        return;
                    }

                    host.PageCount = pageCount;
                    ApplicationLogger.Info("Preview", $"Document loaded: {pageCount} page(s), file={Path.GetFileName(loadingPath)}");
                }
                catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
                {
                    // 新しい操作に取り消された場合は、状態をその操作に任せる
                    if (_operations.IsCurrent(operationGeneration))
                    {
                        // 読み込み済みのパスを残すと、同じファイルを指定し直しても読み込まれない
                        PreviewDocumentLoader.ClearLoadedDocument(host);
                        host.SetStatus("ファイルの読み込みをキャンセルしました。", StatusKind.Info);
                    }

                    return;
                }
                catch (Exception ex)
                {
                    ApplicationLogger.Error("Preview", "Failed to load document", ex);
                    if (!_operations.IsCurrent(operationGeneration))
                    {
                        return;
                    }

                    PreviewDocumentLoader.ClearLoadedDocument(host);
                    host.SetStatus($"PDF の読み込みに失敗しました: {ExceptionFormattingHelper.GetUserMessage(ex)}", StatusKind.Error);
                    return;
                }

                if (!string.Equals(host.FilePath, loadingPath, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (host.PageCount > 0 && (!int.TryParse(host.PageNumber, out int current) || current < 1 || current > host.PageCount))
                {
                    host.PageNumber = "1";
                }

                await ConvertAsync(host, operationGeneration, showFieldValidation: true, manageBusyState: false);

                // 読み込み中に出力設定が変わった場合は、変更後の設定で描画し直す
                if (_isRefreshRequestedDuringLoad && _operations.IsCurrent(operationGeneration))
                {
                    _isRefreshRequestedDuringLoad = false;
                    await ConvertAsync(host, operationGeneration, showFieldValidation: false, manageBusyState: false, useDisplayedPage: true);
                }
            }
            finally
            {
                _operations.EndLoading(operationGeneration);

                if (_operations.IsCurrent(operationGeneration))
                {
                    host.IsBusy = false;
                    host.IsProgressBarVisible = false;
                    host.DisposeCancellation();
                }
            }
        }

        /// <summary>
        /// PDF のページを画像に変換し、プレビューを更新する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="operationGeneration">操作世代番号</param>
        /// <param name="showFieldValidation">入力欄の検証メッセージを表示するかどうか</param>
        /// <param name="manageBusyState">処理中フラグとキャンセルソースのライフサイクルをこのメソッドで管理するかどうか</param>
        /// <param name="useDisplayedPage">入力欄ではなく、プレビュー対象のページを再描画するかどうか (未描画の場合は入力値を使う)</param>
        /// <param name="keepNotices">短時間で完了した場合に、警告・エラーの表示を残すかどうか</param>
        /// <returns>非同期操作のタスク</returns>
        private async Task ConvertAsync(
            IPreviewCoordinatorHost host,
            long operationGeneration,
            bool showFieldValidation = false,
            bool manageBusyState = true,
            bool useDisplayedPage = false,
            bool keepNotices = false)
        {
            if (string.IsNullOrEmpty(host.FilePath))
            {
                return;
            }

            host.PrepareCancellation();
            CancellationToken cancellationToken = host.GetCancellationToken();

            PreviewUiFeedback? uiFeedback = null;
            if (manageBusyState)
            {
                _activePreviewUiFeedback?.Abandon();
                uiFeedback = new PreviewUiFeedback(host, () => _operations.IsCurrent(operationGeneration));
                _activePreviewUiFeedback = uiFeedback;
            }
            else
            {
                host.SetStatus("プレビュー生成中...", StatusKind.Progress);
            }

            int renderingPageNumber = 0;
            try
            {
                PreviewPageNumberResolver.Result page = PreviewPageNumberResolver.Resolve(useDisplayedPage, host.DisplayedPageNumber, host.PageNumber, host.PageCount);
                if (!page.IsValid)
                {
                    if (!_operations.IsCurrent(operationGeneration))
                    {
                        return;
                    }

                    uiFeedback?.Abandon();

                    if (showFieldValidation)
                    {
                        host.PageNumberValidationMessage = page.FieldMessage;
                    }

                    host.SetStatus(page.StatusMessage!, StatusKind.Warning);
                    return;
                }

                host.PageNumberValidationMessage = null;

                if (!CoordinatorHelpers.TryGetResolutionValue(host, host, out double val, showFieldValidation))
                {
                    uiFeedback?.Abandon();
                    return;
                }

                if (!_operations.IsCurrent(operationGeneration))
                {
                    return;
                }

                string? pdfPath = await _documentLoader.ResolvePdfPathAsync(host, host.FilePath, operationGeneration, cancellationToken);
                if (pdfPath == null)
                {
                    uiFeedback?.Abandon();
                    return;
                }

                renderingPageNumber = page.PageNumber;
                int pageIndex = page.PageNumber - 1;
                ResolutionMode resolutionMode = host.ResolutionMode;
                bool preserveTransparency = host.PreserveTransparency;
                (int maxPixelWidth, int maxPixelHeight) = PreviewViewportSizing.ResolveMaxPixelSize(host.PreviewViewportPixelWidth, host.PreviewViewportPixelHeight);
                PdfPagePreview preview = await _pdfService.RenderPdfPagePreviewAsync(
                    pdfPath,
                    pageIndex,
                    resolutionMode,
                    val,
                    preserveTransparency,
                    maxPixelWidth,
                    maxPixelHeight,
                    cancellationToken);

                if (!_operations.IsCurrent(operationGeneration))
                {
                    return;
                }

                _lastPreview = new PreviewRenderState(pdfPath, pageIndex, resolutionMode, val, preserveTransparency, preview);
                host.PreviewImage = preview.Image;
                host.DisplayedPageNumber = page.PageNumber;
                if (manageBusyState)
                {
                    uiFeedback?.CompleteSuccess(keepNotices: keepNotices);
                }
                else
                {
                    host.SetStatus("プレビューを更新しました。", StatusKind.Success);
                }
            }
            catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
            {
                if (_operations.IsCurrent(operationGeneration))
                {
                    if (manageBusyState)
                    {
                        uiFeedback?.CompleteCancelled();
                    }
                    else
                    {
                        host.SetStatus("プレビュー変換をキャンセルしました。", StatusKind.Info);
                    }
                }
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Preview", "Failed to render preview", ex);
                if (!_operations.IsCurrent(operationGeneration))
                {
                    return;
                }

                MoveToFailedPage(host, renderingPageNumber);

                if (manageBusyState)
                {
                    uiFeedback?.CompleteError($"プレビューの生成中にエラーが発生しました: {ExceptionFormattingHelper.GetUserMessage(ex)}");
                }
                else
                {
                    host.SetStatus($"プレビューの生成中にエラーが発生しました: {ExceptionFormattingHelper.GetUserMessage(ex)}", StatusKind.Error);
                }
            }
            finally
            {
                if (manageBusyState)
                {
                    uiFeedback?.Dispose();
                    if (_activePreviewUiFeedback == uiFeedback)
                    {
                        _activePreviewUiFeedback = null;
                    }

                    if (_operations.IsCurrent(operationGeneration))
                    {
                        host.DisposeCancellation();
                    }
                }
            }
        }

        /// <summary>
        /// 別のページの描画に失敗した場合に、前後移動の起点を失敗したページに移す
        /// </summary>
        /// <remarks>
        /// 起点が描画に成功したページのままだと、前後の移動が同じページの失敗を繰り返して先へ進めない<br/>
        /// 失敗したページの番号で前のページの画像を表示・コピーできないよう、画像も消去する
        /// </remarks>
        /// <param name="host">メインビューモデル</param>
        /// <param name="failedPageNumber">描画に失敗したページ番号 (1 始まり。描画の開始前に失敗した場合は 0)</param>
        private static void MoveToFailedPage(IPreviewCoordinatorHost host, int failedPageNumber)
        {
            if (failedPageNumber <= 0 || failedPageNumber == host.DisplayedPageNumber)
            {
                return;
            }

            host.PreviewImage = null;
            host.DisplayedPageNumber = failedPageNumber;
        }

        /// <summary>
        /// 表示中のプレビューが縮小描画されており、現在の表示領域ならより大きく描画できるかどうかを判定する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>true: 描画し直すと鮮明になる / false: 描画し直す必要がない</returns>
        private bool NeedsSharperPreview(IPreviewCoordinatorHost host)
        {
            return PreviewViewportSizing.NeedsSharperPreview(_lastPreview, host.PreviewImage, host.PreviewViewportPixelWidth, host.PreviewViewportPixelHeight);
        }

        /// <summary>
        /// 表示領域のサイズ変更が落ち着くのを待ってから、プレビューを描画し直す
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="viewportChangeGeneration">通知時に取得した世代番号</param>
        /// <returns>非同期操作のタスク</returns>
        private async Task RefreshAfterViewportSettlesAsync(IPreviewCoordinatorHost host, long viewportChangeGeneration)
        {
            await Task.Delay(ViewportRefreshDelayMilliseconds);

            // 待機中に次のサイズ変更があった場合は、その通知の待機に任せる
            if (viewportChangeGeneration != Volatile.Read(ref _viewportChangeGeneration))
            {
                return;
            }

            // 読み込み・保存・出力解像度の画像の生成などの処理中は割り込まない
            if (host.IsBusy || !NeedsSharperPreview(host))
            {
                return;
            }

            await RefreshAsync(host, isAutomatic: true);
        }
    }
}
