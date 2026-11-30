using System;

namespace PdfConverter.Services
{
    /// <summary>
    /// キャンセル直後も裏で続く変換・終了処理の完了を待てるサービス
    /// </summary>
    public interface IPendingConversionWaiter
    {
        /********************************************************************************/
        /*                                 抽象メソッド                                 */
        /********************************************************************************/
        /// <summary>
        /// 実行中の変換と、キャンセルにより開始した終了処理がすべて終わるまで待つ<br/>
        /// キャンセルは終了処理の完了を待たずに通知されるため、直後にプロセスを閉じる呼び出し元が外部プロセスや使用中のファイルを残さないために使う
        /// </summary>
        /// <param name="timeout">待機上限時間</param>
        void WaitForPending(TimeSpan timeout);
    }
}
