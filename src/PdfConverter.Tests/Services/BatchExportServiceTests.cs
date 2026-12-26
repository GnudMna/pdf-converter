using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using PdfConverter.Infrastructure;
using PdfConverter.Models;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="BatchExportService"/> のバッチ変換処理を検証する
    /// </summary>
    public sealed class BatchExportServiceTests : IDisposable
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>テスト中に作成した一時ファイル・ディレクトリのパス</summary>
        private readonly List<string> _tempPaths = new List<string>();


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// テスト中に作成した一時ファイル・ディレクトリを削除する
        /// </summary>
        public void Dispose()
        {
            foreach (string path in _tempPaths)
            {
                PdfTestAssetFactory.DeleteIfExists(path);
                PdfTestAssetFactory.DeleteDirectoryIfExists(path);
            }
        }

        /// <summary>
        /// ヘルプ表示時は成功終了コードを返すことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ShowHelp_ReturnsSuccess()
        {
            var service = CreateService();

            int exitCode = await service.RunAsync(new BatchCliOptions { ShowHelp = true }, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
        }

        /// <summary>
        /// 画像出力時に PDF 変換サービスへ期待どおりの引数が渡されることを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ImageExport_CallsPdfConversionService()
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(2);
            pdfService
                .Setup(s => s.SavePdfPagesToImagesAsync(
                    pdfPath,
                    It.IsAny<IEnumerable<int>>(),
                    outputDir,
                    Path.GetFileNameWithoutExtension(pdfPath),
                    true,
                    ResolutionMode.Width,
                    1080,
                    OutputImageFormat.Png,
                    false,
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(Task.CompletedTask);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Width,
                ResolutionValue = "1080",
                PreserveTransparency = false,
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            pdfService.VerifyAll();
            documentService.VerifyAll();
        }

        /// <summary>
        /// 解像度の方式と数値の指定に応じて、保存済みの数値 (幅 800) か指定した方式の既定値を使うことを検証する
        /// </summary>
        [Theory]
        [InlineData(null, null, ResolutionMode.Width, 800)]
        [InlineData(ResolutionMode.Width, null, ResolutionMode.Width, 800)]
        [InlineData(ResolutionMode.Height, null, ResolutionMode.Height, 1920)]
        [InlineData(ResolutionMode.Dpi, null, ResolutionMode.Dpi, 150)]
        [InlineData(ResolutionMode.Dpi, "300", ResolutionMode.Dpi, 300)]
        [InlineData(null, "640", ResolutionMode.Width, 640)]
        public async Task RunAsync_ResolutionOptions_ResolvesValueForMode(
            ResolutionMode? modeOption,
            string valueOption,
            ResolutionMode expectedMode,
            double expectedValue)
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            // 既定値 (幅 1080) と区別できるよう、保存済みの数値は別の値にする
            var settings = ImageExportSettingsTestHelper.Create();
            settings.SetupGet(s => s.ResolutionValue).Returns("800");

            var service = CreateService(pdfService.Object, documentService.Object, settings.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ResolutionMode = modeOption,
                ResolutionValue = valueOption,
                Quiet = true,
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            pdfService.Verify(
                s => s.SavePdfPagesToImagesAsync(
                    pdfPath,
                    It.IsAny<IEnumerable<int>>(),
                    outputDir,
                    It.IsAny<string>(),
                    It.IsAny<bool>(),
                    expectedMode,
                    expectedValue,
                    It.IsAny<OutputImageFormat>(),
                    It.IsAny<bool>(),
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()),
                Times.Once);
        }

        /// <summary>
        /// 既存ファイルがあり上書き指定がない場合は失敗終了コードを返すことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ExistingOutputWithoutOverwrite_ReturnsFailure()
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            string existingFile = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(pdfPath) + "_page_001.png");
            File.WriteAllText(existingFile, "existing");

            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            pdfService.Verify(
                s => s.SavePdfPagesToImagesAsync(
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
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        /// <summary>
        /// 変換中にキャンセルされた場合は失敗終了コードを返し、残りの入力ファイルを処理しないことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_CanceledDuringConversion_ReturnsFailureAndSkipsRemainingFiles()
        {
            string outputDir = CreateTempDirectory();
            string firstPdfPath = CreateTempPdfPath();
            string secondPdfPath = CreateTempPdfPath();

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(firstPdfPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                Quiet = true,
            };
            options.InputFiles.Add(firstPdfPath);
            options.InputFiles.Add(secondPdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            documentService.Verify(
                s => s.GetPdfPathAsync(secondPdfPath, It.IsAny<CancellationToken>()),
                Times.Never);
        }

        /// <summary>
        /// Word の PDF 出力時に変換結果をコピーすることを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ExportPdf_CopiesGeneratedPdf()
        {
            string outputDir = CreateTempDirectory();
            string wordPath = CreateTempWordPath();
            string generatedPdf = CreateTempPdfPath();
            File.WriteAllText(generatedPdf, "pdf");

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(generatedPdf);

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                OverwriteExisting = true,
            };
            options.InputFiles.Add(wordPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            string destinationPath = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(wordPath) + ".pdf");
            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            Assert.True(File.Exists(destinationPath));
            Assert.Equal("pdf", File.ReadAllText(destinationPath));
        }

        /// <summary>
        /// 入力ごとに変換結果の一時 PDF を破棄し、処理が終わるまで溜め込まないことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_MultipleWordFiles_InvalidatesEachInputAfterProcessing()
        {
            string outputDir = CreateTempDirectory();
            string wordA = CreateNamedTempFile("a", "a.docx");
            string wordB = CreateNamedTempFile("b", "b.docx");
            string pdf = CreateTempPdfPath();
            var events = new List<string>();

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Callback<string, CancellationToken>((path, _) => events.Add("get:" + path))
                .ReturnsAsync(pdf);
            documentService
                .Setup(s => s.Invalidate(It.IsAny<string>()))
                .Callback<string>(path => events.Add("invalidate:" + path));

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                OverwriteExisting = true,
                Quiet = true,
            };
            options.InputFiles.Add(wordA);
            options.InputFiles.Add(wordB);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            Assert.Equal(
                new[] { "get:" + wordA, "invalidate:" + wordA, "get:" + wordB, "invalidate:" + wordB },
                events);
        }

        /// <summary>
        /// 変換に失敗した場合も、その入力の一時 PDF を破棄することを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ConversionFails_InvalidatesInput()
        {
            string outputDir = CreateTempDirectory();
            string wordPath = CreateTempWordPath();

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("変換失敗"));

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                OverwriteExisting = true,
                Quiet = true,
            };
            options.InputFiles.Add(wordPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            documentService.Verify(s => s.Invalidate(wordPath), Times.Once);
        }

        /// <summary>
        /// 変換中にキャンセルされた場合も、その入力の一時 PDF を破棄することを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_CanceledDuringConversion_InvalidatesInput()
        {
            string outputDir = CreateTempDirectory();
            string wordPath = CreateTempWordPath();

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new OperationCanceledException());

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                OverwriteExisting = true,
                Quiet = true,
            };
            options.InputFiles.Add(wordPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            documentService.Verify(s => s.Invalidate(wordPath), Times.Once);
        }

        /// <summary>
        /// 別フォルダーの同名 Word 文書を PDF 出力しても、互いを上書きせず連番を付けることを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ExportPdfWithSameFileNames_AssignsNumberedDestinations()
        {
            string outputDir = CreateTempDirectory();
            string wordA = CreateNamedTempFile("a", "x.docx");
            string wordB = CreateNamedTempFile("b", "x.docx");
            string pdfA = CreateTempPdfPath();
            string pdfB = CreateTempPdfPath();
            File.WriteAllText(pdfA, "pdf-a");
            File.WriteAllText(pdfB, "pdf-b");

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordA, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfA);
            documentService
                .Setup(s => s.GetPdfPathAsync(wordB, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfB);

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                OverwriteExisting = true,
                Quiet = true,
            };
            options.InputFiles.Add(wordA);
            options.InputFiles.Add(wordB);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            Assert.Equal("pdf-a", File.ReadAllText(Path.Combine(outputDir, "x.pdf")));
            Assert.Equal("pdf-b", File.ReadAllText(Path.Combine(outputDir, "x_2.pdf")));
        }

        /// <summary>
        /// 別フォルダーの同名ファイルを画像出力しても、出力サブフォルダーと画像の文書名が重ならず連番が付くことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ImageExportWithSameFileNames_AssignsNumberedFolders()
        {
            string outputDir = CreateTempDirectory();
            string pdfA = CreateNamedTempFile("a", "x.pdf");
            string pdfB = CreateNamedTempFile("b", "x.pdf");
            var savedFolders = new List<string>();
            var savedDocumentNames = new List<string>();

            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);
            pdfService
                .Setup(s => s.SavePdfPagesToImagesAsync(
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
                .Callback<string, IEnumerable<int>, string, string, bool, ResolutionMode, double, OutputImageFormat, bool, int, IProgress<SaveProgressReport>, CancellationToken>(
                    (_, _, folder, documentName, _, _, _, _, _, _, _, _) =>
                    {
                        savedFolders.Add(folder);
                        savedDocumentNames.Add(documentName);
                    })
                .Returns(Task.CompletedTask);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string path, CancellationToken _) => path);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                OverwriteExisting = true,
                Quiet = true,
            };
            options.InputFiles.Add(pdfA);
            options.InputFiles.Add(pdfB);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            Assert.Equal(
                new[] { Path.Combine(outputDir, "x"), Path.Combine(outputDir, "x_2") },
                savedFolders);
            Assert.Equal(new[] { "x", "x_2" }, savedDocumentNames);
        }

        /// <summary>
        /// 継続を処理しない SynchronizationContext (ブロック中の UI スレッド相当) 上で
        /// 同期的に完了を待ってもデッドロックしないことを検証する
        /// </summary>
        [Fact]
        public void RunAsync_BlockingWaitOnNonPumpingContext_DoesNotDeadlock()
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    await Task.Delay(50);
                    return 1;
                });
            pdfService
                .Setup(s => s.SavePdfPagesToImagesAsync(
                    pdfPath,
                    It.IsAny<IEnumerable<int>>(),
                    outputDir,
                    It.IsAny<string>(),
                    true,
                    It.IsAny<ResolutionMode>(),
                    It.IsAny<double>(),
                    It.IsAny<OutputImageFormat>(),
                    It.IsAny<bool>(),
                    It.IsAny<int>(),
                    It.IsAny<IProgress<SaveProgressReport>>(),
                    It.IsAny<CancellationToken>()))
                .Returns(() => Task.Delay(50));

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .Returns(async () =>
                {
                    await Task.Delay(50);
                    return pdfPath;
                });

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                Quiet = true,
            };
            options.InputFiles.Add(pdfPath);

            int? exitCode = null;
            Exception failure = null;
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new NonPumpingSynchronizationContext());
                try
                {
                    exitCode = service.RunAsync(options).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            })
            {
                IsBackground = true,
            };

            thread.Start();
            bool completed = thread.Join(TimeSpan.FromSeconds(10));

            Assert.True(completed, "RunAsync の同期待機がデッドロックした");
            Assert.Null(failure);
            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
        }


        /// <summary>
        /// パスワードを指定した場合は、PDF を開く前に PDF 変換サービスへ設定することを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_PasswordOption_SetsPasswordOnPdfConversionService()
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                Password = "secret",
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            pdfService.Verify(s => s.SetPdfPassword(pdfPath, "secret"), Times.Once);
        }

        /// <summary>
        /// パスワード付き PDF にパスワードが指定されていない場合は、保存せずに失敗終了コードを返すことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_PasswordRequiredWithoutOption_ReturnsFailureWithoutSaving()
        {
            string outputDir = CreateTempDirectory();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new PdfPasswordRequiredException(wasPasswordProvided: false));

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            pdfService.Verify(s => s.SetPdfPassword(It.IsAny<string>(), It.IsAny<string>()), Times.Never);
            pdfService.Verify(
                s => s.SavePdfPagesToImagesAsync(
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
                    It.IsAny<CancellationToken>()),
                Times.Never);
        }

        /// <summary>
        /// ページ範囲が不正で複数ファイルの変換が失敗しても、出力先に空フォルダーを残さないことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_InvalidPageRangeWithMultipleFiles_DoesNotCreateOutputFolders()
        {
            string outputDir = Path.Combine(CreateTempDirectory(), "out");
            string firstPdfPath = CreateTempPdfPath();
            string secondPdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((string path, CancellationToken _) => path);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                PageRange = "5",
                Quiet = true,
            };
            options.InputFiles.Add(firstPdfPath);
            options.InputFiles.Add(secondPdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            Assert.False(Directory.Exists(outputDir));
        }

        /// <summary>
        /// パスワード未指定でパスワード付き PDF の変換が失敗しても、出力先フォルダーを作らないことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_PasswordRequiredWithoutOption_DoesNotCreateOutputFolder()
        {
            string outputDir = Path.Combine(CreateTempDirectory(), "out");
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new PdfPasswordRequiredException(wasPasswordProvided: false));

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                Format = OutputImageFormat.Png,
                ResolutionMode = ResolutionMode.Default,
                Quiet = true,
            };
            options.InputFiles.Add(pdfPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            Assert.False(Directory.Exists(outputDir));
        }

        /// <summary>
        /// PDF 出力の変換が失敗しても、出力先フォルダーを作らないことを検証する
        /// </summary>
        [Fact]
        public async Task RunAsync_ExportPdfConversionFails_DoesNotCreateOutputFolder()
        {
            string outputDir = Path.Combine(CreateTempDirectory(), "out");
            string wordPath = CreateTempWordPath();

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()))
                .ThrowsAsync(new InvalidOperationException("変換失敗"));

            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = true,
                Quiet = true,
            };
            options.InputFiles.Add(wordPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.RuntimeErrorExitCode, exitCode);
            Assert.False(Directory.Exists(outputDir));
        }

        /// <summary>
        /// 不正な --resolution は、文書を変換せずに引数エラーの終了コードを返すことを検証する
        /// </summary>
        [Theory]
        [InlineData(null, "abc")]
        [InlineData(null, "0")]
        [InlineData(null, "")]
        [InlineData(ResolutionMode.Dpi, "1201")]
        [InlineData(ResolutionMode.Height, "30001")]
        public async Task RunAsync_InvalidResolution_ReturnsInvalidArgumentsWithoutConversion(
            ResolutionMode? modeOption,
            string valueOption)
        {
            string outputDir = Path.Combine(CreateTempDirectory(), "out");
            var documentService = new Mock<IDocumentPdfSourceService>(MockBehavior.Strict);
            var service = CreateService(documentPdfSourceService: documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ResolutionMode = modeOption,
                ResolutionValue = valueOption,
                Quiet = true,
            };
            options.InputFiles.Add(CreateTempWordPath());

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.InvalidArgumentsExitCode, exitCode);
            Assert.False(Directory.Exists(outputDir));
        }

        /// <summary>
        /// 解像度の数値を使わない PDF 出力と方式 default では、不正な --resolution を無視して成功することを検証する
        /// </summary>
        [Theory]
        [InlineData(true, null)]
        [InlineData(false, ResolutionMode.Default)]
        public async Task RunAsync_UnusedInvalidResolution_ReturnsSuccess(bool exportPdfOnly, ResolutionMode? modeOption)
        {
            string outputDir = CreateTempDirectory();
            string wordPath = CreateTempWordPath();
            string pdfPath = CreateTempPdfPath();
            var pdfService = new Mock<IPdfConversionService>();
            pdfService
                .Setup(s => s.GetPdfPageCountAsync(pdfPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(1);

            var documentService = new Mock<IDocumentPdfSourceService>();
            documentService
                .Setup(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()))
                .ReturnsAsync(pdfPath);

            var service = CreateService(pdfService.Object, documentService.Object);
            var options = new BatchCliOptions
            {
                OutputPath = outputDir,
                ExportPdfOnly = exportPdfOnly,
                ResolutionMode = modeOption,
                ResolutionValue = "abc",
                Quiet = true,
            };
            options.InputFiles.Add(wordPath);

            int exitCode = await service.RunAsync(options, cancellationToken: TestContext.Current.CancellationToken);

            Assert.Equal(BatchCliParser.SuccessExitCode, exitCode);
            documentService.Verify(s => s.GetPdfPathAsync(wordPath, It.IsAny<CancellationToken>()), Times.Once);
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        private static BatchExportService CreateService(
            IPdfConversionService pdfConversionService = null,
            IDocumentPdfSourceService documentPdfSourceService = null,
            IImageExportSettings imageExportSettings = null)
        {
            return new BatchExportService(
                pdfConversionService ?? new Mock<IPdfConversionService>().Object,
                documentPdfSourceService ?? new Mock<IDocumentPdfSourceService>().Object,
                imageExportSettings ?? ImageExportSettingsTestHelper.Create().Object);
        }

        private string CreateTempDirectory()
        {
            string path = Path.Combine(Path.GetTempPath(), $"pdf-converter-batch-{Guid.NewGuid():N}");
            Directory.CreateDirectory(path);
            _tempPaths.Add(path);
            return path;
        }

        private string CreateTempPdfPath()
        {
            string path = Path.Combine(Path.GetTempPath(), $"pdf-converter-batch-{Guid.NewGuid():N}.pdf");
            File.WriteAllBytes(path, new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D });
            _tempPaths.Add(path);
            return path;
        }

        private string CreateNamedTempFile(string subFolder, string fileName)
        {
            string directory = Path.Combine(CreateTempDirectory(), subFolder);
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            File.WriteAllText(path, "content");
            return path;
        }

        private string CreateTempWordPath()
        {
            string path = Path.Combine(Path.GetTempPath(), $"pdf-converter-batch-{Guid.NewGuid():N}.docx");
            File.WriteAllText(path, "word");
            _tempPaths.Add(path);
            return path;
        }


        /********************************************************************************/
        /*                                   ネスト型                                   */
        /********************************************************************************/
        /// <summary>
        /// 投稿された継続を一切実行しない SynchronizationContext<br/>
        /// メッセージループが同期待機でブロックされた UI スレッドを模擬する
        /// </summary>
        private sealed class NonPumpingSynchronizationContext : SynchronizationContext
        {
            /// <inheritdoc/>
            public override void Post(SendOrPostCallback d, object state)
            {
            }

            /// <inheritdoc/>
            public override void Send(SendOrPostCallback d, object state)
            {
            }
        }
    }
}
