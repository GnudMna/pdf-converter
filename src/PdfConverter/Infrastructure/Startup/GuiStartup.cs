using System;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using PdfConverter.Services;
using PdfConverter.Themes;
using PdfConverter.ViewModels;
using PdfConverter.Views;

namespace PdfConverter.Infrastructure.Startup
{
    /// <summary>
    /// 画面を表示する起動経路。アプリの実行中は依存関係を保持し、終了時に後片付けをする
    /// </summary>
    internal sealed class GuiStartup
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>起動時のユーザー設定初期化結果</summary>
        private readonly UserSettingsBootstrapResult _settingsBootstrap;

        /// <summary>アプリケーション全体で共有するサービスプロバイダー</summary>
        private IServiceProvider? _serviceProvider;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// GUI の起動経路を作成する
        /// </summary>
        /// <param name="settingsBootstrap">起動時のユーザー設定初期化結果</param>
        public GuiStartup(UserSettingsBootstrapResult settingsBootstrap)
        {
            _settingsBootstrap = settingsBootstrap;
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// テーマを適用してメインウィンドウを表示し、起動後の処理を予約する
        /// </summary>
        /// <param name="args">起動引数</param>
        public void Start(string[] args)
        {
            ThemeManager.Initialize();

            _serviceProvider = ServiceConfigurator.Configure(_settingsBootstrap);
            var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
            mainWindow.Show();

            OpenInitialDocument(mainWindow, args);

            if (_settingsBootstrap.RecoveredFromCorruption)
            {
                NotifySettingsRecovered(mainWindow, _serviceProvider.GetRequiredService<IDialogService>());
            }
        }

        /// <summary>
        /// 変換の後片付けを待ち、テーマの監視を止めて依存関係を破棄する
        /// </summary>
        public void Exit()
        {
            PendingConversionCleanup.Wait(_serviceProvider);

            ThemeManager.Shutdown();

            if (_serviceProvider is IDisposable disposable)
            {
                disposable.Dispose();
                _serviceProvider = null;
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>起動引数にドキュメントのパスがあれば、画面の読み込み後に開く</summary>
        /// <param name="mainWindow">メインウィンドウ</param>
        /// <param name="args">起動引数</param>
        private static void OpenInitialDocument(MainWindow mainWindow, string[] args)
        {
            if (ApplicationStartupHelper.TryGetInitialDocumentPath(args, out string? initialFilePath)
                && mainWindow.DataContext is IMainWindowViewModel viewModel)
            {
                mainWindow.Dispatcher.BeginInvoke(
                    new Action(() => viewModel.HandleDroppedDocument(initialFilePath)),
                    DispatcherPriority.Loaded);
            }
        }

        /// <summary>破損したユーザー設定を既定値に戻したことを、画面の読み込み後に知らせる</summary>
        /// <param name="mainWindow">メインウィンドウ</param>
        /// <param name="dialogService">ダイアログの表示先</param>
        private static void NotifySettingsRecovered(MainWindow mainWindow, IDialogService dialogService)
        {
            mainWindow.Dispatcher.BeginInvoke(
                new Action(() => dialogService.ShowMessage(
                    "ユーザー設定ファイルが破損していたため、既定値に戻しました。",
                    "設定の初期化",
                    DialogIcon.Warning)),
                DispatcherPriority.Loaded);
        }
    }
}
