using System;
using Microsoft.Extensions.DependencyInjection;
using PdfConverter.Services;

namespace PdfConverter.Infrastructure.Startup
{
    /// <summary>
    /// プロセスを閉じる前に、裏で続く Word・LibreOffice の終了処理を待つ
    /// </summary>
    internal static class PendingConversionCleanup
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>終了時に Word の終了処理を待つ時間のうち、正常終了の待機上限を超えて許容する分 (強制終了の完了待ち)</summary>
        private static readonly TimeSpan Margin = TimeSpan.FromSeconds(5);


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// キャンセル直後も裏で続く Word・LibreOffice の終了処理が終わるまで待つ<br/>
        /// 変換用スレッドはバックグラウンドスレッドのため、終わる前にプロセスを閉じると Word が残り、使用中の LibreOffice プロファイルも削除してしまう
        /// </summary>
        /// <param name="serviceProvider">サービスプロバイダー。依存関係を組み立てる前の場合は <c>null</c> (何もしない)</param>
        public static void Wait(IServiceProvider? serviceProvider)
        {
            if (serviceProvider == null)
            {
                return;
            }

            TimeSpan timeout = MicrosoftWordToPdfConversionService.CleanupGracePeriod + Margin;
            foreach (IPendingConversionWaiter waiter in serviceProvider.GetServices<IPendingConversionWaiter>())
            {
                waiter.WaitForPending(timeout);
            }
        }
    }
}
