using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PdfConverter.Services
{
    /// <summary>
    /// 実行中の保存処理を記録し、アプリケーションの終了前に完了を待てるようにする
    /// </summary>
    /// <remarks>
    /// 保存先のステージングディレクトリや一時ファイルは保存処理の後始末で削除するため、完了前にプロセスを閉じると保存先に残る<br/>
    /// 終了時は UI スレッドを塞いで待つため、記録する処理は UI スレッドへ戻らずに完了するものに限る
    /// </remarks>
    public sealed class PendingSaveTracker : IPendingOperationWaiter
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>まだ終わっていない保存処理の完了通知 (値は使わない)</summary>
        private readonly ConcurrentDictionary<Task, byte> _pendingSaves = new ConcurrentDictionary<Task, byte>();


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 開始した保存処理を、完了するまで <see cref="WaitForPending"/> の対象にする
        /// </summary>
        /// <param name="saveTask">開始した保存処理</param>
        /// <returns><paramref name="saveTask"/> そのもの (結果と例外は呼び出し元が受け取る)</returns>
        public Task Track(Task saveTask)
        {
            ArgumentNullException.ThrowIfNull(saveTask);

            // キャンセル・失敗は呼び出し元が扱うため、待機側には例外を送出しない完了通知を記録する
            Task completion = saveTask.ContinueWith(
                static _ => { },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            _pendingSaves.TryAdd(completion, 0);
            _ = completion.ContinueWith(
                completed => _pendingSaves.TryRemove(completed, out _),
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);

            return saveTask;
        }

        /// <inheritdoc/>
        public void WaitForPending(TimeSpan timeout)
        {
            Task.WaitAll(_pendingSaves.Keys.ToArray(), timeout);
        }
    }
}
