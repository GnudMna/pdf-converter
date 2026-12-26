using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using PdfConverter.Models;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using PdfConverter.ViewModels.Coordinators;
using Xunit;

namespace PdfConverter.Tests.ViewModels.Coordinators
{
    /// <summary>
    /// <see cref="PdfSaveCoordinator"/> の一括保存フローと上書き確認を検証する
    /// </summary>
    public class PdfSaveCoordinatorTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// ファイルパスが空の場合に保存処理が開始されないことを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_EmptyFilePath_DoesNothing()
        {
            var coordinator = CreateCoordinator(out var pdf, out _);
            var host = new TestMainViewModelHost();

            await coordinator.SaveAsync(host);

            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<int>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<ResolutionMode>(),
                It.IsAny<double>(),
                It.IsAny<OutputImageFormat>(),
                It.IsAny<bool>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Never);
        }

        /// <summary>
        /// フォルダー選択ダイアログがキャンセルされた場合にステータスが更新され、Busy/Saving が false に戻ることを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_FolderDialogCancelled_SetsStatusMessage()
        {
            var coordinator = CreateCoordinator(out _, out var dialog);
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                ResolutionValue = "1080",
            };
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns((string)null);

            await coordinator.SaveAsync(host);

            Assert.Contains("キャンセル", host.StatusMessage);
            Assert.False(host.IsBusy);
            Assert.False(host.IsSaving);
        }

        /// <summary>
        /// 不正なページ範囲指定時に検証メッセージが設定され、保存が実行されないことを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_InvalidPageRange_SetsValidationAndStops()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                PageRange = "invalid",
                ResolutionValue = "1080",
            };
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);

            await coordinator.SaveAsync(host);

            Assert.False(string.IsNullOrWhiteSpace(host.PageRangeValidationMessage));
            Assert.Equal(StatusKind.Warning, host.StatusKind);
            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<int>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<ResolutionMode>(),
                It.IsAny<double>(),
                It.IsAny<OutputImageFormat>(),
                It.IsAny<bool>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Never);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// ページ範囲の書式が不正な場合に、PDF の取得とフォルダー選択の前に停止することを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_MalformedPageRange_StopsBeforeConversionAndFolderDialog()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                PageRange = "1--3",
                ResolutionValue = "1080",
            };

            await coordinator.SaveAsync(host);

            Assert.False(string.IsNullOrWhiteSpace(host.PageRangeValidationMessage));
            Assert.Equal(StatusKind.Warning, host.StatusKind);
            pdf.Verify(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
            dialog.Verify(d => d.ShowFolderBrowserDialog(), Times.Never);
        }

        /// <summary>
        /// 既存ファイルの上書き確認で「いいえ」が選択された場合に保存が実行されないことを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_OverwriteDeclined_DoesNotSave()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            File.WriteAllText(Path.Combine(folder, "sample_page_001.png"), "existing");
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 1,
                PageRange = "1",
                ResolutionValue = "1080",
                OutputImageFormat = OutputImageFormat.Png,
            };
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);
            dialog.Setup(d => d.ShowYesNo(It.IsAny<string>(), It.IsAny<string>(), DialogIcon.Warning)).Returns(false);

            await coordinator.SaveAsync(host);

            Assert.Contains("キャンセル", host.StatusMessage);
            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<int>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<ResolutionMode>(),
                It.IsAny<double>(),
                It.IsAny<OutputImageFormat>(),
                It.IsAny<bool>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Never);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// 保存の直前の再変換でページ数の桁数が 3 桁を超えた場合、保存対象の PDF のページ数でファイル名を求めて上書き確認することを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_PageCountChangedByReconversion_ConfirmsOverwriteWithRefreshedPageCount()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            File.WriteAllText(Path.Combine(folder, "sample_page_0001.png"), "existing");
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 999,
                IsAllPagesSelected = true,
                ResolutionValue = "1080",
                OutputImageFormat = OutputImageFormat.Png,
            };
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(1000);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);
            dialog.Setup(d => d.ShowYesNo(
                    It.Is<string>(m => m.Contains("sample_page_0001.png")),
                    It.IsAny<string>(),
                    DialogIcon.Warning,
                    It.IsAny<string>(),
                    It.IsAny<string>()))
                .Returns(false);

            await coordinator.SaveAsync(host);

            dialog.Verify(d => d.ShowYesNo(
                It.Is<string>(m => m.Contains("sample_page_0001.png")),
                It.IsAny<string>(),
                DialogIcon.Warning,
                It.IsAny<string>(),
                It.IsAny<string>()), Times.Once);
            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<int>>(),
                It.IsAny<string>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<ResolutionMode>(),
                It.IsAny<double>(),
                It.IsAny<OutputImageFormat>(),
                It.IsAny<bool>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Never);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// 保存の直前の再変換でページ数が増えた場合、増えたページを含むページ範囲を受け付けることを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_PageCountIncreasedByReconversion_AcceptsRangeWithinRefreshedPageCount()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                PageRange = "3",
                ResolutionValue = "1080",
            };
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(3);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);

            await coordinator.SaveAsync(host);

            Assert.Null(host.PageRangeValidationMessage);
            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.Is<IEnumerable<int>>(indexes => indexes != null && indexes.Single() == 2),
                folder,
                It.IsAny<string>(),
                false,
                It.IsAny<ResolutionMode>(),
                It.IsAny<double>(),
                It.IsAny<OutputImageFormat>(),
                It.IsAny<bool>(),
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Once);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// 保存処理中にキャンセルされた場合、完了メッセージを表示せずキャンセル文言を設定することを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_CancellationRequested_SetsCancelledStatus()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                PageRange = "1-2",
                ResolutionValue = "1080",
            };
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(2);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);
            pdf.Setup(p => p.SavePdfPagesToImagesAsync(
                    It.IsAny<string>(),
                    It.IsAny<IEnumerable<int>>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    It.IsAny<ResolutionMode>(),
                    It.IsAny<double>(),
                    It.IsAny<OutputImageFormat>(),
                    It.IsAny<bool>(),
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()))
                .Callback(() => host.Cancel())
                .ThrowsAsync(new OperationCanceledException());

            await coordinator.SaveAsync(host);

            Assert.Contains("キャンセル", host.StatusMessage);
            Assert.NotEqual(StatusKind.Success, host.StatusKind);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// 正常な保存リクエストでページ保存が実行され、進捗 100% と完了メッセージが設定されることを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_ValidRequest_SavesPages()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog);
            string folder = CreateTempDirectory();
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
                PageRange = "1-2",
                ResolutionValue = "1080",
                OutputImageFormat = OutputImageFormat.Png,
            };
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(2);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);
            pdf.Setup(p => p.SavePdfPagesToImagesAsync(
                    host.FilePath,
                    It.IsAny<IEnumerable<int>>(),
                    folder,
                    "sample",
                    false,
                    host.ResolutionMode,
                    1080,
                    host.OutputImageFormat,
                    true,
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            await coordinator.SaveAsync(host);

            Assert.Equal(100, host.ProgressValue);
            Assert.Contains("完了", host.StatusMessage);
            Assert.Equal(StatusKind.Success, host.StatusKind);
            pdf.VerifyAll();
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// 保存の開始後 (PDF 取得の待機中) に解像度の指定方法・出力形式・透過設定が変更されても、開始時の設定で保存することを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_SettingsChangedWhileWaiting_UsesSettingsAtStart()
        {
            var coordinator = CreateCoordinator(out var pdf, out var dialog, out var documentPdfSource);
            string folder = CreateTempDirectory();
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 1,
                IsAllPagesSelected = true,
                ResolutionMode = ResolutionMode.Dpi,
                ResolutionValue = "300",
                OutputImageFormat = OutputImageFormat.Png,
                PreserveTransparency = true,
            };
            documentPdfSource.Setup(d => d.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback(() =>
                {
                    host.ResolutionMode = ResolutionMode.Width;
                    host.OutputImageFormat = OutputImageFormat.Jpeg;
                    host.PreserveTransparency = false;
                })
                .ReturnsAsync(host.FilePath);
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(1);
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);

            await coordinator.SaveAsync(host);

            pdf.Verify(p => p.SavePdfPagesToImagesAsync(
                It.IsAny<string>(),
                It.IsAny<IEnumerable<int>>(),
                folder,
                It.IsAny<string>(),
                true,
                ResolutionMode.Dpi,
                300,
                OutputImageFormat.Png,
                true,
                It.IsAny<int>(),
                It.IsAny<IProgress<SaveProgressReport>>(),
                It.IsAny<CancellationToken>()), Times.Once);
            Directory.Delete(folder, recursive: true);
        }

        /// <summary>
        /// PDF ファイル入力時に PDF 保存処理が開始されないことを検証する
        /// </summary>
        [Fact]
        public async Task SavePdfAsync_NonWordFile_DoesNothing()
        {
            var coordinator = CreateCoordinator(out _, out var dialog, out _);
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 2,
            };

            await coordinator.SavePdfAsync(host);

            dialog.Verify(d => d.ShowSavePdfFileDialog(It.IsAny<string>()), Times.Never);
        }

        /// <summary>
        /// PDF 保存ダイアログがキャンセルされた場合にステータスが更新され、Busy が false に戻ることを検証する
        /// </summary>
        [Fact]
        public async Task SavePdfAsync_SaveDialogCancelled_SetsStatusMessage()
        {
            var coordinator = CreateCoordinator(out _, out var dialog, out _);
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.docx",
                PageCount = 2,
            };
            dialog.Setup(d => d.ShowSavePdfFileDialog("sample.pdf")).Returns((string)null);

            await coordinator.SavePdfAsync(host);

            Assert.Contains("キャンセル", host.StatusMessage);
            Assert.False(host.IsBusy);
        }

        /// <summary>
        /// 変換済み PDF が指定先にコピーされ、成功ステータスが設定されることを検証する
        /// </summary>
        [Fact]
        public async Task SavePdfAsync_CopiesPdfToDestination_SetsSuccess()
        {
            string tempDir = CreateTempDirectory();
            string sourcePdf = Path.Combine(tempDir, "source.pdf");
            File.WriteAllText(sourcePdf, "pdf-content");
            string destinationPdf = Path.Combine(tempDir, "output.pdf");

            var coordinator = CreateCoordinator(out _, out var dialog, out var documentPdfSource);
            documentPdfSource.Setup(d => d.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(sourcePdf);
            dialog.Setup(d => d.ShowSavePdfFileDialog("sample.pdf")).Returns(destinationPdf);

            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.docx",
                PageCount = 1,
            };

            await coordinator.SavePdfAsync(host);

            Assert.Equal("pdf-content", File.ReadAllText(destinationPdf));
            Assert.Equal(StatusKind.Success, host.StatusKind);
            Assert.Contains("PDF を保存しました", host.StatusMessage);
            Assert.False(host.IsBusy);
            Directory.Delete(tempDir, recursive: true);
        }

        /// <summary>
        /// 保存ダイアログで既存のファイルを選んだ場合に、重ねて確認せず上書きすることを検証する
        /// </summary>
        [Fact]
        public async Task SavePdfAsync_ExistingDestination_OverwritesWithoutSecondConfirmation()
        {
            string tempDir = CreateTempDirectory();
            string sourcePdf = Path.Combine(tempDir, "source.pdf");
            File.WriteAllText(sourcePdf, "new-content");
            string destinationPdf = Path.Combine(tempDir, "output.pdf");
            File.WriteAllText(destinationPdf, "existing-content");

            var coordinator = CreateCoordinator(out _, out var dialog, out var documentPdfSource);
            documentPdfSource.Setup(d => d.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(sourcePdf);
            dialog.Setup(d => d.ShowSavePdfFileDialog("sample.pdf")).Returns(destinationPdf);

            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.docx",
                PageCount = 1,
            };

            await coordinator.SavePdfAsync(host);

            Assert.Equal("new-content", File.ReadAllText(destinationPdf));
            Assert.Equal(StatusKind.Success, host.StatusKind);
            dialog.Verify(
                d => d.ShowYesNo(
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<DialogIcon>(),
                    It.IsAny<string>(),
                    It.IsAny<string>()),
                Times.Never);
            Directory.Delete(tempDir, recursive: true);
        }


        /// <summary>
        /// キャンセル後も画像の保存処理が後始末を終えるまで、終了待ちが完了しないことを検証する
        /// </summary>
        [Fact]
        public async Task SaveAsync_CancelledWhileSaving_WaitForPendingBlocksUntilSaveCompletes()
        {
            var tracker = new PendingSaveTracker();
            var pdf = new Mock<IPdfConversionService>();
            var dialog = new Mock<IDialogService>();
            var coordinator = new PdfSaveCoordinator(
                pdf.Object, DocumentPdfSourceTestHelper.CreatePassthrough().Object, dialog.Object, tracker);
            var serviceSave = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string folder = CreateTempDirectory();
            dialog.Setup(d => d.ShowFolderBrowserDialog()).Returns(folder);
            pdf.Setup(p => p.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            pdf.Setup(p => p.SavePdfPagesToImagesAsync(
                    It.IsAny<string>(),
                    It.IsAny<IEnumerable<int>>(),
                    It.IsAny<string>(),
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    It.IsAny<ResolutionMode>(),
                    It.IsAny<double>(),
                    It.IsAny<OutputImageFormat>(),
                    It.IsAny<bool>(),
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(serviceSave.Task);
            var host = new TestMainViewModelHost
            {
                FilePath = "C:\\sample.pdf",
                PageCount = 1,
                ResolutionValue = "1080",
            };

            try
            {
                Task save = coordinator.SaveAsync(host);
                Task waiting = Task.Run(() => tracker.WaitForPending(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);

                Task first = await Task.WhenAny(waiting, Task.Delay(200, TestContext.Current.CancellationToken));
                Assert.NotSame(waiting, first);

                serviceSave.SetCanceled(TestContext.Current.CancellationToken);
                await waiting;
                await save;

                Assert.Contains("キャンセル", host.StatusMessage);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/

        private static PdfSaveCoordinator CreateCoordinator(out Mock<IPdfConversionService> pdf, out Mock<IDialogService> dialog)
        {
            return CreateCoordinator(out pdf, out dialog, out _);
        }

        private static PdfSaveCoordinator CreateCoordinator(
            out Mock<IPdfConversionService> pdf,
            out Mock<IDialogService> dialog,
            out Mock<IDocumentPdfSourceService> documentPdfSource)
        {
            pdf = new Mock<IPdfConversionService>();
            dialog = new Mock<IDialogService>();
            documentPdfSource = DocumentPdfSourceTestHelper.CreatePassthrough();
            return new PdfSaveCoordinator(pdf.Object, documentPdfSource.Object, dialog.Object, new PendingSaveTracker());
        }

        private static string CreateTempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"pdf-converter-test-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            return path;
        }
    }
}
