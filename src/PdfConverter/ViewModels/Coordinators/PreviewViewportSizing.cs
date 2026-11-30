using System;
using System.Windows.Media.Imaging;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// プレビュー画像を表示する領域のサイズから、プレビューの最大サイズと描画し直す必要の有無を決める
    /// </summary>
    internal static class PreviewViewportSizing
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>表示領域のサイズが未確定の場合に使うプレビュー画像の最大幅・高さ (px)</summary>
        internal const int FallbackMaxPixelSize = 2048;

        /// <summary>表示領域の拡大でプレビューを描画し直す、表示中の画像に対する拡大率の下限</summary>
        internal const double RefreshGrowthThreshold = 1.05;


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// プレビュー画像の最大サイズを、表示領域のサイズ (未確定の場合は既定値) から決める
        /// </summary>
        /// <param name="viewportPixelWidth">表示領域の幅 (デバイス px、未確定の場合は 0)</param>
        /// <param name="viewportPixelHeight">表示領域の高さ (デバイス px、未確定の場合は 0)</param>
        /// <returns>最大幅と最大高さ (px)</returns>
        public static (int Width, int Height) ResolveMaxPixelSize(int viewportPixelWidth, int viewportPixelHeight)
        {
            if (viewportPixelWidth <= 0 || viewportPixelHeight <= 0)
            {
                return (FallbackMaxPixelSize, FallbackMaxPixelSize);
            }

            return (viewportPixelWidth, viewportPixelHeight);
        }

        /// <summary>
        /// 表示中のプレビューが縮小描画されており、現在の表示領域ならより大きく描画できるかどうかを判定する
        /// </summary>
        /// <remarks>表示領域が縮んだ場合は、表示中の画像を縮小表示すれば足りるため描画し直さない</remarks>
        /// <param name="lastPreview">直近に表示したプレビューの描画条件と結果</param>
        /// <param name="displayedImage">表示中の画像</param>
        /// <param name="viewportPixelWidth">表示領域の幅 (デバイス px、未確定の場合は 0)</param>
        /// <param name="viewportPixelHeight">表示領域の高さ (デバイス px、未確定の場合は 0)</param>
        /// <returns>true: 描画し直すと鮮明になる / false: 描画し直す必要がない</returns>
        public static bool NeedsSharperPreview(PreviewRenderState? lastPreview, BitmapSource? displayedImage, int viewportPixelWidth, int viewportPixelHeight)
        {
            if (lastPreview == null || !lastPreview.IsDisplayedAndDownscaled(displayedImage))
            {
                return false;
            }

            (int maxPixelWidth, int maxPixelHeight) = ResolveMaxPixelSize(viewportPixelWidth, viewportPixelHeight);
            BitmapSource image = lastPreview.Preview.Image;
            double growth = Math.Min(
                (double)maxPixelWidth / image.PixelWidth,
                (double)maxPixelHeight / image.PixelHeight);
            return growth >= RefreshGrowthThreshold;
        }
    }
}
