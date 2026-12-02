using System;
using PdfConverter.Models;

namespace PdfConverter.Services
{
    /// <summary>
    /// 解像度の指定・プレビューの表示サイズから PDFium の描画倍率 (1.0 = 72 DPI) を求める
    /// </summary>
    internal static class PdfRenderScale
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 解像度モードと値から PDFium のレンダリングスケールを計算する
        /// </summary>
        /// <param name="document">PDF 文書</param>
        /// <param name="samplePageIndex">Width/Height モードで自然サイズを取得するページインデックス</param>
        /// <param name="mode">解像度の指定方法</param>
        /// <param name="value">解像度の値</param>
        /// <returns>PDFium レンダリングスケール (1.0 = 72 DPI)</returns>
        public static double Compute(PdfiumDocument document, int samplePageIndex, ResolutionMode mode, double value)
        {
            if (mode == ResolutionMode.Default || value <= 0)
            {
                return 1.0;
            }

            if (mode == ResolutionMode.Dpi)
            {
                return value / PdfiumDocument.NativeDpi;
            }

            // 切り捨て前の実数サイズで倍率を求める (整数化すると A4 の 841.92pt などで出力が 1px ずれる)
            (double naturalWidth, double naturalHeight) = document.GetPageSize(samplePageIndex);
            double naturalLength = mode == ResolutionMode.Width ? naturalWidth : naturalHeight;

            return ScaleToReachLength(naturalLength, value);
        }

        /// <summary>
        /// 出力解像度の描画倍率を上限に、ページが指定サイズに収まるプレビューの描画倍率を返す
        /// </summary>
        /// <remarks>
        /// 出力解像度で収まる場合は出力解像度のまま描画し、拡大はしない<br/>
        /// 極端に細長いページでも短辺が 1px 未満にならないよう、短辺が 1px になる倍率を下限とする
        /// </remarks>
        /// <param name="pageWidth">ページの幅 (ポイント)</param>
        /// <param name="pageHeight">ページの高さ (ポイント)</param>
        /// <param name="renderScale">出力解像度の描画倍率</param>
        /// <param name="maxPixelWidth">プレビュー画像の最大幅 (px)</param>
        /// <param name="maxPixelHeight">プレビュー画像の最大高さ (px)</param>
        /// <returns>プレビューの描画倍率 (1.0 = 72 DPI)</returns>
        public static double ComputePreview(double pageWidth, double pageHeight, double renderScale, int maxPixelWidth, int maxPixelHeight)
        {
            double fitRatio = Math.Min(maxPixelWidth / (pageWidth * renderScale), maxPixelHeight / (pageHeight * renderScale));

            // NaN (不正なページサイズ) も出力解像度のまま描画し、描画サイズの検証で失敗させる
            if (!(fitRatio < 1.0))
            {
                return renderScale;
            }

            double minimumScale = ScaleToReachLength(Math.Min(pageWidth, pageHeight), 1);
            return Math.Min(renderScale, Math.Max(renderScale * fitRatio, minimumScale));
        }

        /// <summary>
        /// 実数の長さに掛けて切り捨てたとき、ちょうど目標のピクセル数になる倍率を返す
        /// </summary>
        /// <remarks>
        /// 浮動小数点の丸め誤差で <c>naturalLength * scale</c> が目標をわずかに下回ると、切り捨てで 1px 小さくなる<br/>
        /// そのため下回る間は倍率を最小単位だけ引き上げる
        /// </remarks>
        /// <param name="naturalLength">倍率 1.0 での長さ (ポイント)</param>
        /// <param name="targetPixels">目標のピクセル数</param>
        /// <returns>PDFium レンダリングスケール (1.0 = 72 DPI)</returns>
        public static double ScaleToReachLength(double naturalLength, double targetPixels)
        {
            double scale = targetPixels / naturalLength;
            if (!double.IsFinite(scale))
            {
                return scale;
            }

            double floorTarget = Math.Floor(targetPixels);
            while (Math.Floor(naturalLength * scale) < floorTarget)
            {
                scale = Math.BitIncrement(scale);
            }

            return scale;
        }
    }
}
