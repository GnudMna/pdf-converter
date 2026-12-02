using System;
using System.Threading;
using System.Threading.Tasks;
using PdfConverter.Infrastructure;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// プレビュー操作の世代番号と、バックグラウンドで実行中のプレビュータスクを管理する
    /// </summary>
    /// <remarks>
    /// 新しい操作を始めると世代番号が進み、古い操作は <see cref="IsCurrent"/> で結果を画面へ反映しないよう判定する<br/>
    /// 追跡したタスクの未処理例外は <see cref="GlobalExceptionHandler"/> へ報告する
    /// </remarks>
    internal sealed class PreviewOperationTracker
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>プレビュータスクの排他制御用オブジェクト</summary>
        private readonly object _taskLock = new object();

        /// <summary>プレビュー操作世代番号</summary>
        private long _generation;

        /// <summary>読み込み中のプレビュー操作世代番号 (読み込み中でない場合は 0)</summary>
        private long _loadingGeneration;

        /// <summary>最後に追跡を始めたプレビュータスク</summary>
        private Task _activeTask = Task.CompletedTask;


        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>最新のプレビュー操作が読み込みかどうか</summary>
        public bool IsLoadInProgress
        {
            get
            {
                long loadingGeneration = Volatile.Read(ref _loadingGeneration);
                return loadingGeneration != 0 && IsCurrent(loadingGeneration);
            }
        }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 新しいプレビュー操作の世代番号を発行する (それまでの操作は最新ではなくなる)
        /// </summary>
        /// <returns>今回の操作世代番号</returns>
        public long Begin()
        {
            return Interlocked.Increment(ref _generation);
        }

        /// <summary>
        /// 指定世代のプレビュー操作が最新かどうかを判定する
        /// </summary>
        /// <param name="generation">操作開始時に取得した世代番号</param>
        /// <returns>true: 最新の操作である / false: 最新の操作ではない</returns>
        public bool IsCurrent(long generation)
        {
            return generation == Volatile.Read(ref _generation);
        }

        /// <summary>
        /// 指定世代の操作を読み込みとして記録する
        /// </summary>
        /// <param name="generation">読み込み操作の世代番号</param>
        public void MarkLoading(long generation)
        {
            Volatile.Write(ref _loadingGeneration, generation);
        }

        /// <summary>
        /// 指定世代の読み込みが終わったことを記録する (後から始まった読み込みの記録は残す)
        /// </summary>
        /// <param name="generation">読み込み操作の世代番号</param>
        public void EndLoading(long generation)
        {
            Interlocked.CompareExchange(ref _loadingGeneration, 0, generation);
        }

        /// <summary>
        /// プレビュータスクを追跡対象に登録し、未処理例外を観測する
        /// </summary>
        /// <param name="task">プレビュー処理タスク</param>
        public void Track(Task task)
        {
            if (task == null)
            {
                return;
            }

            lock (_taskLock)
            {
                _activeTask = task;
            }

            if (task.IsCompleted)
            {
                ObserveFault(task);
                return;
            }

            task.ContinueWith(
                ObserveFault,
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }

        /// <summary>
        /// 追跡中のプレビュータスクがすべて完了するまで待つ (失敗は <see cref="Track"/> が報告する)
        /// </summary>
        /// <remarks>待っている間に追跡を始めたタスクも待つ</remarks>
        /// <returns>非同期操作のタスク</returns>
        public async Task WaitForPendingAsync()
        {
            while (true)
            {
                Task pendingTask;
                lock (_taskLock)
                {
                    pendingTask = _activeTask;
                }

                if (pendingTask.IsCompleted)
                {
                    return;
                }

                try
                {
                    await pendingTask;
                }
                catch (Exception)
                {
                    // 例外は Track の継続で報告済み
                }
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// プレビュータスクの未処理例外を観測する
        /// </summary>
        /// <param name="completedTask">完了したプレビュータスク</param>
        private static void ObserveFault(Task completedTask)
        {
            if (completedTask.IsFaulted && completedTask.Exception != null)
            {
                GlobalExceptionHandler.Report(completedTask.Exception, "PreviewTask");
            }
        }
    }
}
