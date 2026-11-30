using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfConverter.Models;
using PdfConverter.Services;
using PdfConverter.Tests.Helpers;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="ImageBitmapHelper"/> の拡張子取得・透明度処理・ファイル保存を検証する
    /// </summary>
    public class ImageBitmapHelperTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 各出力形式に対応するファイル拡張子が正しく返されることを検証する
        /// </summary>
        [Theory]
        [InlineData(OutputImageFormat.Png, ".png")]
        [InlineData(OutputImageFormat.Jpeg, ".jpg")]
        [InlineData(OutputImageFormat.Bmp, ".bmp")]
        public void GetFileExtension_ReturnsExpectedExtension(OutputImageFormat format, string expected)
        {
            Assert.Equal(expected, ImageBitmapHelper.GetFileExtension(format));
        }

        /// <summary>
        /// 未対応の出力形式で ArgumentOutOfRangeException がスローされることを検証する
        /// </summary>
        [Fact]
        public void GetFileExtension_UnsupportedFormat_Throws()
        {
            Action act = () => ImageBitmapHelper.GetFileExtension((OutputImageFormat)999);

            Assert.Throws<ArgumentOutOfRangeException>(act);
        }

        /// <summary>
        /// PNG のみ透明度対応、BMP/JPEG は透明度非対応であることを検証する
        /// </summary>
        [Theory]
        [InlineData(OutputImageFormat.Png, true)]
        [InlineData(OutputImageFormat.Bmp, false)]
        [InlineData(OutputImageFormat.Jpeg, false)]
        public void SupportsTransparency_ReturnsExpectedValue(OutputImageFormat format, bool expected)
        {
            Assert.Equal(expected, ImageBitmapHelper.SupportsTransparency(format));
        }

        /// <summary>
        /// 透明度保持時に元の BitmapSource インスタンスがそのまま返されることを検証する
        /// </summary>
        [Fact]
        public void ApplyTransparency_WhenPreserved_ReturnsSameInstance()
        {
            StaTestHelper.Run(() =>
            {
                var source = BitmapTestHelper.CreateBitmap();

                var result = ImageBitmapHelper.ApplyTransparency(source, preserveTransparency: true);

                Assert.Same(source, result);
            });
        }

        /// <summary>
        /// 透明度を保持しない場合に白背景へ合成された別インスタンスの Freeze 済みビットマップが返されることを検証する
        /// </summary>
        [Fact]
        public void ApplyTransparency_WhenFlattened_ReturnsDifferentFrozenBitmap()
        {
            StaTestHelper.Run(() =>
            {
                var source = BitmapTestHelper.CreateBitmap();

                var result = ImageBitmapHelper.ApplyTransparency(source, preserveTransparency: false);

                Assert.NotSame(source, result);
                Assert.True(result.IsFrozen);
                Assert.Equal(source.PixelWidth, result.PixelWidth);
            });
        }

        /// <summary>
        /// 96 DPI 以外の画像でも、白背景への合成後に画像全体が元の画素位置のまま描かれることを検証する
        /// </summary>
        /// <param name="dpi">元画像の DPI</param>
        [Theory]
        [InlineData(41.6)]
        [InlineData(192.0)]
        public void ApplyTransparency_WhenFlattenedWithNon96Dpi_CoversWholeBitmap(double dpi)
        {
            StaTestHelper.Run(() =>
            {
                const int size = 40;
                byte[] pixels = new byte[size * size * 4];
                for (int i = 0; i < pixels.Length; i += 4)
                {
                    // 不透明な青 (BGRA)
                    pixels[i] = 255;
                    pixels[i + 3] = 255;
                }

                var source = BitmapSource.Create(size, size, dpi, dpi, PixelFormats.Bgra32, null, pixels, size * 4);

                var result = ImageBitmapHelper.ApplyTransparency(source, preserveTransparency: false);

                byte[] corner = new byte[4];
                result.CopyPixels(new System.Windows.Int32Rect(size - 1, size - 1, 1, 1), corner, 4, 0);
                Assert.Equal(size, result.PixelWidth);
                Assert.Equal(dpi, result.DpiX, 3);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, corner);
            });
        }

        /// <summary>
        /// 透明・半透明・不透明の画素が、アルファ値に応じて白と合成され、すべて不透明になることを検証する
        /// </summary>
        [Fact]
        public void ApplyTransparency_WhenFlattened_BlendsEachPixelWithWhite()
        {
            StaTestHelper.Run(() =>
            {
                // BGRA (乗算前) で、透明な黒・半透明の黒・不透明な赤を縦に並べる
                byte[] pixels =
                [
                    0, 0, 0, 0,
                    0, 0, 0, 128,
                    0, 0, 255, 255,
                ];
                var source = BitmapSource.Create(1, 3, 96, 96, PixelFormats.Bgra32, null, pixels, 4);

                var result = ImageBitmapHelper.ApplyTransparency(source, preserveTransparency: false);

                byte[] actual = new byte[pixels.Length];
                result.CopyPixels(actual, 4, 0);
                Assert.Equal(
                    new byte[]
                    {
                        255, 255, 255, 255,
                        127, 127, 127, 255,
                        0, 0, 255, 255,
                    },
                    actual);
            });
        }

        /// <summary>
        /// null の BitmapSource を渡した場合に ArgumentNullException がスローされることを検証する
        /// </summary>
        [Fact]
        public void ApplyTransparency_NullSource_ThrowsArgumentNullException()
        {
            StaTestHelper.Run(() =>
            {
                Action act = () => ImageBitmapHelper.ApplyTransparency(null, true);

                Assert.Throws<ArgumentNullException>(act);
            });
        }

        /// <summary>
        /// ビットマップが指定パスに画像ファイルとして書き込まれることを検証する
        /// </summary>
        [Fact]
        public void SaveToFile_WritesImageFile()
        {
            StaTestHelper.Run(() =>
            {
                var source = BitmapTestHelper.CreateBitmap();
                string outputPath = Path.Combine(Path.GetTempPath(), $"pdf-converter-test-{Guid.NewGuid():N}.png");

                try
                {
                    ImageBitmapHelper.SaveToFile(source, outputPath, OutputImageFormat.Png);

                    Assert.True(File.Exists(outputPath));
                    Assert.True(new FileInfo(outputPath).Length > 0);
                }
                finally
                {
                    if (File.Exists(outputPath))
                    {
                        File.Delete(outputPath);
                    }
                }
            });
        }

        /// <summary>
        /// 出力パスが空の場合に ArgumentException がスローされることを検証する
        /// </summary>
        [Fact]
        public void SaveToFile_EmptyPath_ThrowsArgumentException()
        {
            StaTestHelper.Run(() =>
            {
                var source = BitmapTestHelper.CreateBitmap();

                Action act = () => ImageBitmapHelper.SaveToFile(source, "", OutputImageFormat.Png);

                Assert.Throws<ArgumentException>(act);
            });
        }

        /// <summary>
        /// JPEG 品質が低いほどファイルサイズが小さくなることを検証する
        /// </summary>
        [Fact]
        public void SaveToFile_JpegQuality_AffectsFileSize()
        {
            StaTestHelper.Run(() =>
            {
                BitmapSource source = CreateNoisyBitmap();
                string lowPath = Path.Combine(Path.GetTempPath(), $"pdf-converter-test-{Guid.NewGuid():N}.jpg");
                string highPath = Path.Combine(Path.GetTempPath(), $"pdf-converter-test-{Guid.NewGuid():N}.jpg");

                try
                {
                    ImageBitmapHelper.SaveToFile(source, lowPath, OutputImageFormat.Jpeg, 10);
                    ImageBitmapHelper.SaveToFile(source, highPath, OutputImageFormat.Jpeg, 100);

                    Assert.True(new FileInfo(lowPath).Length < new FileInfo(highPath).Length);
                }
                finally
                {
                    File.Delete(lowPath);
                    File.Delete(highPath);
                }
            });
        }

        /// <summary>
        /// JPEG 品質が範囲外の場合に ArgumentOutOfRangeException がスローされることを検証する
        /// </summary>
        [Theory]
        [InlineData(0)]
        [InlineData(101)]
        public void SaveToFile_JpegQualityOutOfRange_ThrowsArgumentOutOfRangeException(int quality)
        {
            StaTestHelper.Run(() =>
            {
                var source = BitmapTestHelper.CreateBitmap();
                string outputPath = Path.Combine(Path.GetTempPath(), $"pdf-converter-test-{Guid.NewGuid():N}.jpg");

                Action act = () => ImageBitmapHelper.SaveToFile(source, outputPath, OutputImageFormat.Jpeg, quality);

                Assert.Throws<ArgumentOutOfRangeException>(act);
                Assert.False(File.Exists(outputPath));
            });
        }

        /// <summary>
        /// 品質の差が出るよう、ノイズ状のピクセルを持つビットマップを生成する
        /// </summary>
        private static BitmapSource CreateNoisyBitmap()
        {
            const int size = 64;
            var pixels = new byte[size * size * 4];
            new Random(1).NextBytes(pixels);
            var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
