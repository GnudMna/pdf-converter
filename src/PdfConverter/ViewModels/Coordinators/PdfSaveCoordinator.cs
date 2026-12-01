using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PdfConverter.Infrastructure;
using PdfConverter.Models;
using PdfConverter.Services;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// PDF ページの一括保存と上書き確認を担当する
    /// </summary>
    internal sealed class PdfSaveCoordinator : IPdfSaveCoordinator
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>PDF 変換サービス</summary>
        private readonly IPdfConversionService _pdfService;

        /// <summary>入力ドキュメントから PDF ソースを提供するサービス</summary>
        private readonly IDocumentPdfSourceService _documentPdfSourceService;

        /// <summary>ダイアログサービス</summary>
        private readonly IDialogService _dialogService;

        /// <summary>アプリケーションの終了前に完了を待つ保存処理の記録先</summary>
        private readonly PendingSaveTracker _pendingSaveTracker;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 指定したサービスを使用して PDF ページの一括保存と上書き確認を担当する
        /// </summary>
        /// <param name="pdfService">PDF 変換サービス</param>
        /// <param name="documentPdfSourceService">入力ドキュメントから PDF ソースを提供するサービス</param>
        /// <param name="dialogService">ダイアログサービス</param>
        /// <param name="pendingSaveTracker">アプリケーションの終了前に完了を待つ保存処理の記録先</param>
        public PdfSaveCoordinator(
            IPdfConversionService pdfService,
            IDocumentPdfSourceService documentPdfSourceService,
            IDialogService dialogService,
            PendingSaveTracker pendingSaveTracker)
        {
            _pdfService = pdfService;
            _documentPdfSourceService = documentPdfSourceService;
            _dialogService = dialogService;
            _pendingSaveTracker = pendingSaveTracker;
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 指定ページを画像ファイルとして保存する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <returns>非同期操作のタスク</returns>
        public async Task SaveAsync(ISaveCoordinatorHost host)
        {
            if (string.IsNullOrEmpty(host.FilePath))
            {
                return;
            }

            if (!CoordinatorHelpers.TryGetResolutionValue(host, host, out double resolutionValue, showFieldValidation: true))
            {
                return;
            }

            // Word 変換などの待機中に UI で設定が変わっても、検証済みの値と食い違わないよう保存開始時にまとめて確定する
            ResolutionMode resolutionMode = host.ResolutionMode;
            OutputImageFormat outputImageFormat = host.OutputImageFormat;
            bool preserveTransparency = host.PreserveTransparency;
            int jpegQuality = host.JpegQuality;
            bool isAllPagesSelected = host.IsAllPagesSelected;
            string pageRange = host.PageRange;
            string documentName = PageImageFileNameHelper.GetDocumentName(host.FilePath);

            // 書式の誤りは Word 変換やフォルダー選択の前に知らせる。総ページ数を超えていないかの確認だけは変換後に行う
            if (!isAllPagesSelected && !TryValidatePageRangeFormat(host, pageRange))
            {
                return;
            }

            host.ProgressValue = 0;
            host.PrepareCancellation();
            CancellationToken cancellationToken = host.GetCancellationToken();
            host.IsBusy = true;
            host.IsSaving = true;
            host.IsProgressBarVisible = true;
            host.SetStatus("保存処理を開始しています...", StatusKind.Progress);
            ApplicationLogger.Info(
                "Save",
                $"Starting image export: file={Path.GetFileName(host.FilePath)}, format={outputImageFormat}, mode={resolutionMode}");

            try
            {
                if (DocumentFileHelper.IsWordFile(host.FilePath))
                {
                    CoordinatorHelpers.ReportWordToPdfConversionProgress(host);
                }

                string pdfPath = await _documentPdfSourceService.GetPdfPathAsync(host.FilePath, cancellationToken);

                // Word 文書が更新されて再変換された場合、読み込み時の host.PageCount は古い可能性があるため、保存対象の PDF から取り直す
                int pageCount = await _pdfService.GetPdfPageCountAsync(pdfPath, cancellationToken);

                string? folderPath = _dialogService.ShowFolderBrowserDialog();
                if (folderPath == null)
                {
                    host.SetStatus("保存先フォルダーの選択がキャンセルされました。", StatusKind.Info);
                    return;
                }

                IEnumerable<int>? pageIndexes = null;
                if (!isAllPagesSelected)
                {
                    try
                    {
                        pageIndexes = PageRangeParser.Parse(pageRange, pageCount);
                        host.PageRangeValidationMessage = null;
                    }
                    catch (Exception ex)
                    {
                        string message = ExceptionFormattingHelper.GetUserMessage(ex);
                        host.PageRangeValidationMessage = message;
                        host.SetStatus($"ページ範囲の指定が不正です: {message}", StatusKind.Warning);
                        return;
                    }
                }
                else
                {
                    host.PageRangeValidationMessage = null;
                }

                if (!ConfirmOverwriteExistingFiles(isAllPagesSelected, folderPath, documentName, pageIndexes, pageCount, outputImageFormat))
                {
                    host.SetStatus("保存処理はキャンセルされました。", StatusKind.Info);
                    return;
                }

                var progress = new Progress<SaveProgressReport>(report =>
                {
                    host.ProgressValue = report.Percentage;
                    host.SetStatus(report.Message, StatusKind.Progress);
                });

                await _pendingSaveTracker.Track(_pdfService.SavePdfPagesToImagesAsync(
                    pdfPath,
                    pageIndexes,
                    folderPath,
                    documentName,
                    isAllPagesSelected,
                    resolutionMode,
                    resolutionValue,
                    outputImageFormat,
                    preserveTransparency,
                    jpegQuality,
                    progress,
                    cancellationToken));

                host.ProgressValue = 100;
                host.SetStatus("画像の保存が完了しました。", StatusKind.Success);
                ApplicationLogger.Info("Save", $"Image export completed: folder={folderPath}, pages={pageCount}");
            }
            catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
            {
                ApplicationLogger.Info("Save", "Image export cancelled");
                host.SetStatus("保存処理はキャンセルされました。", StatusKind.Info);
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Save", "Image export failed", ex);
                host.SetStatus($"保存処理中にエラーが発生しました: {ExceptionFormattingHelper.GetUserMessage(ex)}", StatusKind.Error);
            }
            finally
            {
                host.IsSaving = false;
                host.IsBusy = false;
                host.IsProgressBarVisible = false;
                host.DisposeCancellation();
            }
        }

        /// <inheritdoc/>
        public async Task SavePdfAsync(ISaveCoordinatorHost host)
        {
            if (string.IsNullOrEmpty(host.FilePath) || !DocumentFileHelper.IsWordFile(host.FilePath))
            {
                return;
            }

            host.PrepareCancellation();
            CancellationToken cancellationToken = host.GetCancellationToken();
            host.IsBusy = true;
            host.IsSaving = true;
            host.IsProgressBarVisible = true;
            host.SetStatus("PDF 保存処理を開始しています...", StatusKind.Progress);
            ApplicationLogger.Info("Save", $"Starting PDF export: file={Path.GetFileName(host.FilePath)}");

            try
            {
                CoordinatorHelpers.ReportWordToPdfConversionProgress(host);
                string pdfPath = await _documentPdfSourceService.GetPdfPathAsync(host.FilePath, cancellationToken);

                string suggestedFileName = Path.GetFileNameWithoutExtension(host.FilePath) + ".pdf";
                string? destinationPath = _dialogService.ShowSavePdfFileDialog(suggestedFileName);
                if (destinationPath == null)
                {
                    host.SetStatus("PDF の保存がキャンセルされました。", StatusKind.Info);
                    return;
                }

                if (File.Exists(destinationPath)
                    && !_dialogService.ShowYesNo(
                        $"以下のファイルは既に存在します。上書きしますか？\n\n{Path.GetFileName(destinationPath)}",
                        "上書きの確認",
                        DialogIcon.Warning,
                        "上書きする",
                        "キャンセル"))
                {
                    host.SetStatus("PDF の保存がキャンセルされました。", StatusKind.Info);
                    return;
                }

                // 大きな PDF やネットワークドライブへの保存で UI スレッドを塞がないよう、コピーはスレッドプールで行う
                // 失敗・キャンセル時に既存ファイルを壊さないよう、一時ファイルへ書き出してから置き換える
                await _pendingSaveTracker.Track(
                    Task.Run(() => AtomicFileCopyHelper.CopyAsync(pdfPath, destinationPath, overwrite: true, cancellationToken), cancellationToken));
                host.SetStatus($"PDF を保存しました: {destinationPath}", StatusKind.Success);
                ApplicationLogger.Info("Save", $"PDF export completed: {destinationPath}");
            }
            catch (Exception ex) when (CancellationExceptionHelper.IsOrContainsCancellation(ex))
            {
                ApplicationLogger.Info("Save", "PDF export cancelled");
                host.SetStatus("PDF の保存はキャンセルされました。", StatusKind.Info);
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Save", "PDF export failed", ex);
                host.SetStatus($"PDF の保存中にエラーが発生しました: {ExceptionFormattingHelper.GetUserMessage(ex)}", StatusKind.Error);
            }
            finally
            {
                host.IsSaving = false;
                host.IsBusy = false;
                host.IsProgressBarVisible = false;
                host.DisposeCancellation();
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// ページ範囲の書式 (空・番号・範囲の形) を、総ページ数に依存しない形で検証する
        /// </summary>
        /// <param name="host">メインビューモデル</param>
        /// <param name="pageRange">保存開始時に確定したページ範囲</param>
        /// <returns>true: 書式が正しい / false: 誤りがあり、通知済み</returns>
        private static bool TryValidatePageRangeFormat(ISaveCoordinatorHost host, string pageRange)
        {
            if (string.IsNullOrWhiteSpace(pageRange))
            {
                host.PageRangeValidationMessage = "保存対象のページ番号または範囲を入力してください。";
                host.SetStatus("保存対象のページ番号または範囲を指定してください。", StatusKind.Warning);
                return false;
            }

            try
            {
                // 総ページ数に依存しない誤りだけを検出する
                PageRangeParser.ValidateFormat(pageRange);
                return true;
            }
            catch (Exception ex)
            {
                string message = ExceptionFormattingHelper.GetUserMessage(ex);
                host.PageRangeValidationMessage = message;
                host.SetStatus($"ページ範囲の指定が不正です: {message}", StatusKind.Warning);
                return false;
            }
        }

        /// <summary>
        /// 既存のファイルとの上書き確認を行う
        /// </summary>
        /// <param name="isAllPagesSelected">保存開始時に確定した、全ページ保存かどうか</param>
        /// <param name="folderPath">保存先フォルダーのパス</param>
        /// <param name="documentName">出力ファイル名に使う文書名</param>
        /// <param name="pageIndexes">保存するページのインデックス</param>
        /// <param name="pageCount">保存対象の PDF の総ページ数 (ファイル名の桁数の決定に使う)</param>
        /// <param name="outputImageFormat">保存開始時に確定した出力画像形式</param>
        /// <returns>true: 保存を続行してよい (既存ファイルがない、または上書きが承認された) / false: 上書きが承認されなかった</returns>
        private bool ConfirmOverwriteExistingFiles(
            bool isAllPagesSelected,
            string folderPath,
            string documentName,
            IEnumerable<int>? pageIndexes,
            int pageCount,
            OutputImageFormat outputImageFormat)
        {
            IEnumerable<int> pagesToSave = isAllPagesSelected || pageIndexes == null
                ? Enumerable.Range(0, pageCount)
                : pageIndexes;

            var existingFiles = pagesToSave
                .Select(index => Path.Combine(folderPath, PageImageFileNameHelper.GetFileName(documentName, index, pageCount, outputImageFormat)))
                .Where(File.Exists)
                .Select(Path.GetFileName)
                .ToList();

            if (existingFiles.Count == 0)
            {
                return true;
            }

            string message = existingFiles.Count <= 5
                ? $"以下のファイルは既に存在します。上書きしますか？\n\n{string.Join("\n", existingFiles)}"
                : $"{existingFiles.Count} 件のファイルが既に存在します。上書きしますか？";

            return _dialogService.ShowYesNo(message, "上書きの確認", DialogIcon.Warning, "上書きする", "キャンセル");
        }
    }
}
