using System;
using PdfConverter.Services;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="PdfRenderScale"/> のプレビュー倍率・目標ピクセル数に達する倍率の計算を検証する
    /// </summary>
    /// <remarks>解像度モードからの倍率計算は PDF 文書を要するため <see cref="PdfConversionServiceTests"/> で検証する</remarks>
    public sealed class PdfRenderScaleTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// プレビューの描画倍率は、出力解像度を上限に最大サイズへ収まる倍率になることを検証する
        /// </summary>
        [Theory]
        [InlineData(200, 200, 4.0, 100, 100, 0.5)]
        [InlineData(200, 100, 4.0, 100, 100, 0.5)]
        [InlineData(200, 200, 1.0, 1000, 1000, 1.0)]
        [InlineData(1000, 1, 1.0, 10, 10, 1.0)]
        public void ComputePreview_VariousSizes_ReturnsScaleWithinMaxSize(double pageWidth, double pageHeight, double renderScale, int maxPixelWidth, int maxPixelHeight, double expected)
        {
            double scale = PdfRenderScale.ComputePreview(pageWidth, pageHeight, renderScale, maxPixelWidth, maxPixelHeight);

            Assert.Equal(expected, scale, precision: 9);
        }

        /// <summary>

        /// <summary>
        /// 実数の長さに掛けて切り捨てた値が、ちょうど目標のピクセル数になる倍率を返すことを検証する
        /// </summary>
        [Theory]
        [InlineData(841.92, 1000)]
        [InlineData(595.32, 1754)]
        [InlineData(612, 2550)]
        [InlineData(0.3, 1)]
        public void ScaleToReachLength_FractionalLength_ReachesTargetPixels(double naturalLength, int targetPixels)
        {
            double scale = PdfRenderScale.ScaleToReachLength(naturalLength, targetPixels);

            Assert.Equal(targetPixels, (int)Math.Floor(naturalLength * scale));
        }

        /// <summary>
        /// 長さが 0 の場合は有限でない倍率をそのまま返すことを検証する
        /// </summary>
        [Fact]
        public void ScaleToReachLength_ZeroLength_ReturnsNonFiniteScale()
        {
            Assert.False(double.IsFinite(PdfRenderScale.ScaleToReachLength(0, 100)));
        }
    }
}
