using System.Threading.Tasks;
using PdfConverter.ViewModels.Coordinators;
using Xunit;

namespace PdfConverter.Tests.ViewModels.Coordinators
{
    /// <summary>
    /// <see cref="PreviewOperationTracker"/> の世代番号・読み込み状態・実行中タスクの待機を検証する
    /// </summary>
    public sealed class PreviewOperationTrackerTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 新しい操作を始めると、それまでの操作は最新ではなくなることを検証する
        /// </summary>
        [Fact]
        public void Begin_NewOperation_MakesPreviousOperationStale()
        {
            var tracker = new PreviewOperationTracker();

            long first = tracker.Begin();
            Assert.True(tracker.IsCurrent(first));

            long second = tracker.Begin();
            Assert.False(tracker.IsCurrent(first));
            Assert.True(tracker.IsCurrent(second));
        }

        /// <summary>
        /// 最新の操作を読み込みとして記録した場合のみ読み込み中になり、別の操作が始まると読み込み中でなくなることを検証する
        /// </summary>
        [Fact]
        public void IsLoadInProgress_LoadingOperationSuperseded_ReturnsFalse()
        {
            var tracker = new PreviewOperationTracker();
            Assert.False(tracker.IsLoadInProgress);

            long loading = tracker.Begin();
            tracker.MarkLoading(loading);
            Assert.True(tracker.IsLoadInProgress);

            tracker.Begin();
            Assert.False(tracker.IsLoadInProgress);
        }

        /// <summary>
        /// 読み込みの終了は、その世代の記録だけを消し、後から始まった読み込みの記録は残すことを検証する
        /// </summary>
        [Fact]
        public void EndLoading_OlderGeneration_KeepsNewerLoading()
        {
            var tracker = new PreviewOperationTracker();
            long first = tracker.Begin();
            tracker.MarkLoading(first);
            long second = tracker.Begin();
            tracker.MarkLoading(second);

            tracker.EndLoading(first);
            Assert.True(tracker.IsLoadInProgress);

            tracker.EndLoading(second);
            Assert.False(tracker.IsLoadInProgress);
        }

        /// <summary>
        /// 追跡中のタスクがない場合は、すぐに待機が終わることを検証する
        /// </summary>
        [Fact]
        public void WaitForPendingAsync_NoTask_CompletesImmediately()
        {
            var tracker = new PreviewOperationTracker();

            Assert.True(tracker.WaitForPendingAsync().IsCompleted);
        }

        /// <summary>
        /// 待機中に追跡を始めたタスクも、完了するまで待つことを検証する
        /// </summary>
        [Fact]
        public async Task WaitForPendingAsync_TaskTrackedWhileWaiting_WaitsForLatestTask()
        {
            var tracker = new PreviewOperationTracker();
            var first = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tracker.Track(first.Task);

            Task waiting = tracker.WaitForPendingAsync();
            tracker.Track(second.Task);
            first.SetResult();
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Assert.False(waiting.IsCompleted);

            second.SetResult();
            await waiting.WaitAsync(System.TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        /// <summary>
        /// 追跡中のタスクがキャンセルで終わっても、例外を送出せずに待機が終わることを検証する
        /// </summary>
        [Fact]
        public async Task WaitForPendingAsync_CancelledTask_CompletesWithoutThrowing()
        {
            var tracker = new PreviewOperationTracker();
            var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tracker.Track(source.Task);

            Task waiting = tracker.WaitForPendingAsync();
            source.SetCanceled(TestContext.Current.CancellationToken);

            await waiting.WaitAsync(System.TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }
}
