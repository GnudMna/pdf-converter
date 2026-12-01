using System;
using System.IO;
using System.Threading.Tasks;
using PdfConverter.Services;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="PendingSaveTracker"/> の保存処理の記録と完了待ちを検証する
    /// </summary>
    public class PendingSaveTrackerTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 保存処理が記録されていない場合はすぐに戻ることを検証する
        /// </summary>
        [Fact]
        public void WaitForPending_NoSaveTracked_ReturnsImmediately()
        {
            new PendingSaveTracker().WaitForPending(TimeSpan.FromSeconds(30));
        }

        /// <summary>
        /// 渡した保存処理がそのまま返ることを検証する
        /// </summary>
        [Fact]
        public void Track_ReturnsSameTask()
        {
            var save = new TaskCompletionSource();

            Task tracked = new PendingSaveTracker().Track(save.Task);

            Assert.Same(save.Task, tracked);
        }

        /// <summary>
        /// 失敗した保存処理を待っても例外が送出されないことを検証する
        /// </summary>
        [Fact]
        public async Task WaitForPending_SaveFails_DoesNotThrow()
        {
            var tracker = new PendingSaveTracker();
            var save = new TaskCompletionSource();
            Task tracked = tracker.Track(save.Task);
            Task waiting = Task.Run(() => tracker.WaitForPending(TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);

            save.SetException(new IOException("失敗"));

            await waiting;
            await Assert.ThrowsAsync<IOException>(() => tracked);
        }
    }
}
