using System.Windows.Media.Imaging;
using PdfConverter.Models;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// 表示したプレビューの描画条件と結果を保持する
    /// </summary>
    internal sealed class PreviewRenderState
    {
        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 描画条件と結果を指定して初期化する
        /// </summary>
        /// <param name="pdfPath">描画した PDF の絶対パス</param>
        /// <param name="pageIndex">描画したページインデックス (0 始まり)</param>
        /// <param name="resolutionMode">解像度の指定方法</param>
        /// <param name="resolutionValue">解像度の値</param>
        /// <param name="preserveTransparency">透明度を保持したかどうか</param>
        /// <param name="preview">描画したプレビュー</param>
        public PreviewRenderState(
            string pdfPath,
            int pageIndex,
            ResolutionMode resolutionMode,
            double resolutionValue,
            bool preserveTransparency,
            PdfPagePreview preview)
        {
            PdfPath = pdfPath;
            PageIndex = pageIndex;
            ResolutionMode = resolutionMode;
            ResolutionValue = resolutionValue;
            PreserveTransparency = preserveTransparency;
            Preview = preview;
        }


        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>描画した PDF の絶対パス</summary>
        public string PdfPath { get; }

        /// <summary>描画したページインデックス (0 始まり)</summary>
        public int PageIndex { get; }

        /// <summary>解像度の指定方法</summary>
        public ResolutionMode ResolutionMode { get; }

        /// <summary>解像度の値</summary>
        public double ResolutionValue { get; }

        /// <summary>透明度を保持したかどうか</summary>
        public bool PreserveTransparency { get; }

        /// <summary>描画したプレビュー</summary>
        public PdfPagePreview Preview { get; }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// このプレビューが表示中で、出力解像度より縮小して描画されているかどうかを判定する
        /// </summary>
        /// <param name="displayedImage">表示中の画像</param>
        /// <returns>true: 表示中かつ縮小描画 / false: 表示されていない、または出力解像度のまま</returns>
        public bool IsDisplayedAndDownscaled(BitmapSource? displayedImage)
        {
            return displayedImage != null
                && ReferenceEquals(displayedImage, Preview.Image)
                && Preview.IsDownscaled;
        }
    }
}
