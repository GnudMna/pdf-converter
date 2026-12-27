using System;
using Microsoft.Extensions.DependencyInjection;
using PdfConverter.Services;

namespace PdfConverter.Infrastructure.Startup
{
    /// <summary>
    /// バッチ / ヘッドレスモードの起動経路。変換の実行から後片付けまでを行う
    /// </summary>
    internal sealed class BatchStartup
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>起動時のユーザー設定初期化結果</summary>
        private readonly UserSettingsBootstrapResult _settingsBootstrap;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// バッチモードの起動経路を作成する
        /// </summary>
        /// <param name="settingsBootstrap">起動時のユーザー設定初期化結果</param>
        public BatchStartup(UserSettingsBootstrapResult settingsBootstrap)
        {
            _settingsBootstrap = settingsBootstrap;
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 変換を完了まで実行し、後片付けをして終了コードを返す
        /// </summary>
        /// <remarks>
        /// 画面を出さず UI スレッドで処理するものが無いため、完了を同期的に待つ<br/>
        /// <see cref="IBatchExportService.RunAsync"/> は処理全体をスレッドプールで実行するため、デッドロックしない
        /// </remarks>
        /// <param name="options">解析済みのオプション。起動引数が不正な場合は <c>null</c></param>
        /// <param name="parseError">起動引数が不正な場合のエラーメッセージ</param>
        /// <param name="parseErrorLog">指定値を伏せた、ログに記録するエラーメッセージ</param>
        /// <returns>プロセス終了コード</returns>
        public int Run(BatchCliOptions? options, string? parseError, string? parseErrorLog)
        {
            GlobalExceptionHandler.IsHeadless = true;
            IServiceProvider? serviceProvider = null;

            try
            {
                if (options == null)
                {
                    // コンソールが無い (タスク スケジューラなど) と表示されないため、原因をログにも残す
                    ApplicationLogger.Error("Batch", $"Invalid arguments: {parseErrorLog}");
                    BatchConsoleHelper.WriteErrorLine(parseError);
                    BatchConsoleHelper.WriteLine(string.Empty);
                    BatchConsoleHelper.WriteLine(BatchCliParser.GetHelpText());
                    return BatchCliParser.InvalidArgumentsExitCode;
                }

                if (!BatchPasswordResolver.TryResolve(options, Console.OpenStandardInput, Environment.GetEnvironmentVariable, out string? passwordError, out string? passwordErrorLog))
                {
                    ApplicationLogger.Error("Batch", $"Password not resolved: {passwordErrorLog}");
                    BatchConsoleHelper.WriteErrorLine(passwordError);
                    return BatchCliParser.InvalidArgumentsExitCode;
                }

                serviceProvider = ServiceConfigurator.Configure(_settingsBootstrap);
                var batchExportService = serviceProvider.GetRequiredService<IBatchExportService>();

                using (var cancellationScope = new BatchCancellationScope())
                {
                    return batchExportService.RunAsync(options, cancellationScope.Token).GetAwaiter().GetResult();
                }
            }
            catch (Exception ex)
            {
                ApplicationLogger.Error("Batch", "Batch mode failed", ex);
                BatchConsoleHelper.WriteErrorLine(ExceptionFormattingHelper.GetUserMessage(ex));
                return BatchCliParser.RuntimeErrorExitCode;
            }
            finally
            {
                // キャンセル直後は Word の終了処理が裏で続いているため、終わる前にプロセスを閉じて Word を残さないよう待つ
                PendingOperationCleanup.Wait(serviceProvider);

                if (serviceProvider is IDisposable disposable)
                {
                    disposable.Dispose();
                }

                PdfConverterTempDirectory.CleanupInstanceDirectory();
                GlobalExceptionHandler.Unregister();
                GlobalExceptionHandler.IsHeadless = false;
            }
        }
    }
}
