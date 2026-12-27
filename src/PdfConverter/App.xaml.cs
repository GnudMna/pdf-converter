using System;
using System.Windows;
using System.Windows.Controls;
using PdfConverter.Infrastructure;
using PdfConverter.Infrastructure.Startup;
using PdfConverter.Services;

namespace PdfConverter
{
    /// <summary>
    /// アプリケーションのエントリーポイント<br/>
    /// 共通の初期化を行い、起動引数に応じた起動経路へ振り分ける
    /// </summary>
    public partial class App : Application
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>GUI の起動経路 (GUI 以外で起動した場合は <c>null</c>)</summary>
        private GuiStartup? _guiStartup;


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <inheritdoc/>
        protected override void OnStartup(StartupEventArgs e)
        {
            ToolTipService.InitialShowDelayProperty.OverrideMetadata(
                typeof(FrameworkElement),
                new FrameworkPropertyMetadata(200));

            GlobalExceptionHandler.Register();

            // ポータブル版の更新処理は展開先から起動されるため、設定・一時ファイルに触れる前に分岐する
            if (PortableUpdateCommand.TryParse(e.Args, out PortableUpdateOptions? portableUpdateOptions))
            {
                RunWithoutMainWindow(() =>
                {
                    PortableUpdateCommand.Run(portableUpdateOptions);
                    return BatchCliParser.SuccessExitCode;
                });
                return;
            }

            UserSettingsBootstrapResult settingsBootstrap = UserSettingsInitializer.Initialize();
            CleanupPreviousRunFiles();

            if (BatchCliParser.TryParse(e.Args, out BatchCliOptions? batchOptions, out string? parseError, out string? parseErrorLog))
            {
                RunWithoutMainWindow(() => new BatchStartup(settingsBootstrap).Run(batchOptions, parseError, parseErrorLog));
                return;
            }

            base.OnStartup(e);

            // 起動の途中で例外が出ても OnExit で後片付けできるよう、開始前に保持する
            _guiStartup = new GuiStartup(settingsBootstrap);
            _guiStartup.Start(e.Args);
        }

        /// <inheritdoc/>
        protected override void OnExit(ExitEventArgs e)
        {
            _guiStartup?.Exit();
            GlobalExceptionHandler.Unregister();
            PdfConverterTempDirectory.CleanupInstanceDirectory();

            base.OnExit(e);
        }

        /// <summary>以前の起動で残った一時ファイルと、ポータブル版の更新の退避フォルダーを削除する</summary>
        private static void CleanupPreviousRunFiles()
        {
            PdfConverterTempDirectory.CleanupStaleEntries(PdfConverterTempDirectory.DefaultStaleAge);
            if (PortableMode.IsEnabled)
            {
                PortableUpdateApplier.CleanupLeftoverBackups(PortableMode.AppDirectory);
            }
        }

        /// <summary>メインウィンドウを表示しない起動経路を実行し、終了コードを付けてアプリを終了する</summary>
        /// <param name="run">実行する処理。戻り値はプロセス終了コード</param>
        private void RunWithoutMainWindow(Func<int> run)
        {
            // 処理中に出したダイアログを閉じても、アプリが自動で終了しないようにする
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int exitCode = BatchCliParser.RuntimeErrorExitCode;
            try
            {
                exitCode = run();
            }
            finally
            {
                Shutdown(exitCode);
            }
        }
    }
}
