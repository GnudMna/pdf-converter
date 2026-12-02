using System.Windows.Media.Imaging;
using PdfConverter.Models;
using PdfConverter.Tests.Helpers;
using PdfConverter.ViewModels.Coordinators;
using Xunit;

namespace PdfConverter.Tests.ViewModels.Coordinators
{
    /// <summary>
    /// <see cref="PreviewViewportSizing"/> のプレビューの最大サイズと、描画し直す必要の判定を検証する
    /// </summary>
    public sealed class PreviewViewportSizingTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 表示領域のサイズが確定している場合は、そのサイズを最大サイズにすることを検証する
        /// </summary>
        [Fact]
        public void ResolveMaxPixelSize_KnownViewport_ReturnsViewportSize()
        {
            Assert.Equal((800, 600), PreviewViewportSizing.ResolveMaxPixelSize(800, 600));
        }

        /// <summary>
        /// 表示領域の幅・高さのどちらかが未確定の場合は、既定の最大サイズを使うことを検証する
        /// </summary>
        [Theory]
        [InlineData(0, 600)]
        [InlineData(800, 0)]
        [InlineData(-1, -1)]
        public void ResolveMaxPixelSize_UnknownViewport_ReturnsFallbackSize(int width, int height)
        {
            Assert.Equal(
                (PreviewViewportSizing.FallbackMaxPixelSize, PreviewViewportSizing.FallbackMaxPixelSize),
                PreviewViewportSizing.ResolveMaxPixelSize(width, height));
        }

        /// <summary>
        /// 縮小描画したプレビューが表示中で、表示領域がしきい値以上に広がった場合は描画し直すと判定することを検証する
        /// </summary>
        [Fact]
        public void NeedsSharperPreview_DownscaledAndViewportGrown_ReturnsTrue()
        {
            BitmapSource image = BitmapTestHelper.CreateBitmap(100, 100);
            PreviewRenderState state = CreateState(image, outputPixelSize: 400);

            Assert.True(PreviewViewportSizing.NeedsSharperPreview(state, image, 105, 105));
        }

        /// <summary>
        /// 表示領域の拡大がしきい値未満の場合や縮んだ場合は、描画し直さないと判定することを検証する
        /// </summary>
        [Theory]
        [InlineData(104, 104)]
        [InlineData(200, 100)]
        [InlineData(50, 50)]
        public void NeedsSharperPreview_ViewportNotGrownEnough_ReturnsFalse(int viewportWidth, int viewportHeight)
        {
            BitmapSource image = BitmapTestHelper.CreateBitmap(100, 100);
            PreviewRenderState state = CreateState(image, outputPixelSize: 400);

            Assert.False(PreviewViewportSizing.NeedsSharperPreview(state, image, viewportWidth, viewportHeight));
        }

        /// <summary>
        /// 出力解像度のまま描画したプレビューは、表示領域が広がっても描画し直さないと判定することを検証する
        /// </summary>
        [Fact]
        public void NeedsSharperPreview_NotDownscaled_ReturnsFalse()
        {
            BitmapSource image = BitmapTestHelper.CreateBitmap(100, 100);
            PreviewRenderState state = CreateState(image, outputPixelSize: 100);

            Assert.False(PreviewViewportSizing.NeedsSharperPreview(state, image, 1000, 1000));
        }

        /// <summary>
        /// 直近のプレビューがない場合や、別の画像が表示されている場合は描画し直さないと判定することを検証する
        /// </summary>
        [Fact]
        public void NeedsSharperPreview_NoPreviewOrOtherImageDisplayed_ReturnsFalse()
        {
            BitmapSource image = BitmapTestHelper.CreateBitmap(100, 100);
            PreviewRenderState state = CreateState(image, outputPixelSize: 400);

            Assert.False(PreviewViewportSizing.NeedsSharperPreview(null, image, 1000, 1000));
            Assert.False(PreviewViewportSizing.NeedsSharperPreview(state, BitmapTestHelper.CreateBitmap(100, 100), 1000, 1000));
            Assert.False(PreviewViewportSizing.NeedsSharperPreview(state, null, 1000, 1000));
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 指定した画像と出力サイズのプレビューの描画結果を生成する
        /// </summary>
        private static PreviewRenderState CreateState(BitmapSource image, int outputPixelSize)
        {
            return new PreviewRenderState(
                "C:\\test.pdf",
                0,
                ResolutionMode.Default,
                0,
                preserveTransparency: true,
                new PdfPagePreview(image, outputPixelSize, outputPixelSize));
        }
    }
}
