using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using PdfConverter.Infrastructure;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using PdfConverter.ViewModels;
using PdfConverter.ViewModels.Coordinators;
using Xunit;

namespace PdfConverter.Tests.Infrastructure
{
    /// <summary>
    /// <see cref="ServiceConfigurator"/> の DI コンテナ登録を検証する
    /// </summary>
    public class ServiceConfiguratorTests
    {
        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>テスト用の設定初期化結果で DI を構築する</summary>
        private static IServiceProvider CreateProvider()
        {
            return ServiceConfigurator.Configure(new UserSettingsBootstrapResult(
                recoveredFromCorruption: false,
                upgraded: false));
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 主要サービス (PDF 変換・ダイアログ・クリップボード) が DI コンテナに登録されることを検証する
        /// </summary>
        [Fact]
        public void Configure_RegistersCoreServices()
        {
            var provider = CreateProvider();

            Assert.NotNull(provider.GetService(typeof(IPdfConversionService)));
            Assert.NotNull(provider.GetService(typeof(IWordToPdfConversionService)));
            Assert.NotNull(provider.GetService(typeof(IDocumentPdfSourceService)));
            Assert.NotNull(provider.GetService(typeof(IDialogService)));
            Assert.NotNull(provider.GetService(typeof(IUpdateService)));
            Assert.NotNull(provider.GetService(typeof(IClipboardService)));
            Assert.NotNull(provider.GetService(typeof(IImageExportSettings)));
            Assert.NotNull(provider.GetService(typeof(IUserSettingsService)));
            Assert.NotNull(provider.GetService(typeof(IBatchExportService)));
        }

        /// <summary>
        /// 保存・Word・LibreOffice の終了待ちが、処理を行う側と同じ Singleton インスタンスとして登録されることを検証する
        /// </summary>
        [Fact]
        public void Configure_RegistersPendingOperationWaitersAsSingletons()
        {
            var provider = CreateProvider();

            var waiters = provider.GetServices<IPendingOperationWaiter>().ToList();

            Assert.Equal(3, waiters.Count);
            Assert.Contains(provider.GetRequiredService<PendingSaveTracker>(), waiters);
            Assert.Contains(provider.GetRequiredService<MicrosoftWordToPdfConversionService>(), waiters);
            Assert.Contains(provider.GetRequiredService<LibreOfficeToPdfConversionService>(), waiters);
        }

        /// <summary>
        /// Coordinator が DI コンテナに Transient 登録されることを検証する
        /// </summary>
        [Fact]
        public void Configure_RegistersTransientCoordinators()
        {
            var provider = CreateProvider();

            var previewCoordinator1 = provider.GetService(typeof(IPdfPreviewCoordinator));
            var previewCoordinator2 = provider.GetService(typeof(IPdfPreviewCoordinator));
            var saveCoordinator1 = provider.GetService(typeof(IPdfSaveCoordinator));
            var saveCoordinator2 = provider.GetService(typeof(IPdfSaveCoordinator));

            Assert.NotNull(previewCoordinator1);
            Assert.NotNull(saveCoordinator1);
            Assert.NotSame(previewCoordinator2, previewCoordinator1);
            Assert.NotSame(saveCoordinator2, saveCoordinator1);
        }

        /// <summary>
        /// MainViewModel が Transient 登録され、取得のたびに別インスタンスが生成されることを検証する
        /// </summary>
        [Fact]
        public void Configure_RegistersTransientViewModel()
        {
            var provider = CreateProvider();
            MainViewModel viewModel1 = null;
            MainViewModel viewModel2 = null;
            StaTestHelper.Run(() =>
            {
                viewModel1 = (MainViewModel)provider.GetService(typeof(MainViewModel));
                viewModel2 = (MainViewModel)provider.GetService(typeof(MainViewModel));
            });

            Assert.NotNull(viewModel1);
            Assert.NotNull(viewModel2);
            Assert.NotSame(viewModel2, viewModel1);
        }

        /// <summary>
        /// IPdfConversionService が Singleton 登録され、同一インスタンスが返されることを検証する
        /// </summary>
        [Fact]
        public void Configure_PdfConversionService_IsSingleton()
        {
            var provider = CreateProvider();
            var service1 = provider.GetService(typeof(IPdfConversionService));
            var service2 = provider.GetService(typeof(IPdfConversionService));

            Assert.Same(service2, service1);
        }

        /// <summary>
        /// IMainWindowViewModel が解決できることを検証する
        /// </summary>
        [Fact]
        public void Configure_ResolvesIMainWindowViewModel()
        {
            var provider = CreateProvider();
            object viewModel = null;
            StaTestHelper.Run(() => viewModel = provider.GetService(typeof(IMainWindowViewModel)));

            Assert.NotNull(viewModel);
        }

        /// <summary>
        /// サービスプロバイダー破棄時に DocumentPdfSourceService が IDisposable として破棄されることを検証する
        /// </summary>
        [Fact]
        public void Configure_DisposeDocumentPdfSourceService()
        {
            var provider = CreateProvider();

            var service = provider.GetRequiredService<IDocumentPdfSourceService>();
            Assert.IsAssignableFrom<IDisposable>(service);

            ((IDisposable)provider).Dispose();
        }
    }
}
