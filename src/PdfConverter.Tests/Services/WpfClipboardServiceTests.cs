using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="WpfClipboardService"/> がクリップボードに載せるデータを検証する
    /// </summary>
    /// <remarks>実際のクリップボードは、テストを実行する PC の操作と競合するため使わない</remarks>
    public class WpfClipboardServiceTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 透過保持の有無によらず、標準ビットマップが載ることを検証する
        /// </summary>
        /// <param name="preserveTransparency">透過を保持するかどうか</param>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CreateDataObject_AnyTransparency_ContainsImage(bool preserveTransparency)
        {
            StaTestHelper.Run(() =>
            {
                DataObject data = WpfClipboardService.CreateDataObject(BitmapTestHelper.CreateBitmap(), preserveTransparency);

                Assert.True(data.ContainsImage());
            });
        }

        /// <summary>
        /// 透過保持を有効にすると、アルファを保持した PNG 形式も載ることを検証する
        /// </summary>
        [Fact]
        public void CreateDataObject_WithTransparency_ContainsAlphaPreservedPng()
        {
            StaTestHelper.Run(() =>
            {
                // 全ピクセルが完全透明の画像
                var image = BitmapTestHelper.CreateBitmap();
                DataObject data = WpfClipboardService.CreateDataObject(image, preserveTransparency: true);

                var png = Assert.IsType<MemoryStream>(data.GetData(WpfClipboardService.PngFormat));
                var decoder = new PngBitmapDecoder(png, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                var converted = new FormatConvertedBitmap(decoder.Frames[0], PixelFormats.Bgra32, null, 0);
                var pixels = new byte[converted.PixelWidth * converted.PixelHeight * 4];
                converted.CopyPixels(pixels, converted.PixelWidth * 4, 0);

                for (var i = 3; i < pixels.Length; i += 4)
                {
                    Assert.Equal(0, pixels[i]);
                }
            });
        }

        /// <summary>
        /// 透過保持を無効にすると、PNG 形式は載らないことを検証する
        /// </summary>
        [Fact]
        public void CreateDataObject_WithoutTransparency_DoesNotContainPng()
        {
            StaTestHelper.Run(() =>
            {
                DataObject data = WpfClipboardService.CreateDataObject(BitmapTestHelper.CreateBitmap(), preserveTransparency: false);

                Assert.False(data.GetDataPresent(WpfClipboardService.PngFormat));
            });
        }
    }
}
