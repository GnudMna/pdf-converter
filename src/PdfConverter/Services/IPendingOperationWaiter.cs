using System;

namespace PdfConverter.Services
{
    /// <summary>
    /// キャンセル直後も裏で続く処理 (変換・保存とその後始末) の完了を待てるサービス
    /// </summary>
    public interface IPendingOperationWaiter
    {
        /********************************************************************************/
        /*                                 抽象メソッド                                 */
        /********************************************************************************/
        /// <summary>
        /// 実行中の処理と、キャンセルにより開始した終了処理がすべて終わるまで待つ<br/>
        /// キャンセルは後始末の完了前に処理が戻るため、直後にプロセスを閉じる呼び出し元が外部プロセスや作業中のファイルを残さないために使う
        /// </summary>
        /// <param name="timeout">待機上限時間</param>
        void WaitForPending(TimeSpan timeout);
    }
}
