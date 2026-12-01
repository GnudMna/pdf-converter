using System;
using System.Globalization;
using System.IO;
using PdfConverter.Models;

namespace PdfConverter.Services
{
    /// <summary>
    /// ページ画像の出力ファイル名を生成するユーティリティ
    /// </summary>
    public static class PageImageFileNameHelper
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>ページ番号をゼロ埋めする最低桁数</summary>
        private const int MinPageNumberDigits = 3;

        /// <summary>文書のパスからファイル名が得られない場合に使う文書名</summary>
        private const string FallbackDocumentName = "output";


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 出力ファイル名に使う文書名 (拡張子を除いたファイル名) を返す
        /// </summary>
        /// <param name="documentPath">入力ドキュメントのパス (Word の場合は変換後の一時 PDF ではなく元の文書)</param>
        /// <returns>文書名 (<c>.pdf</c> のように拡張子を除くと空になる場合は <c>output</c>)</returns>
        public static string GetDocumentName(string documentPath)
        {
            string name = Path.GetFileNameWithoutExtension(documentPath);
            return string.IsNullOrWhiteSpace(name) ? FallbackDocumentName : name;
        }

        /// <summary>
        /// ページ画像の出力ファイル名を返す
        /// </summary>
        /// <remarks>
        /// 名前順で並べてもページ順になるよう、ページ番号を総ページ数の桁数 (最低 3 桁) までゼロ埋めする<br/>
        /// 最低桁数を固定し、999 ページまでは総ページ数が変わっても同じページが同じ名前になるようにする<br/>
        /// 例: 文書名 <c>report</c> の 3 ページ目は <c>report_page_003.png</c>
        /// </remarks>
        /// <param name="documentName">文書名 (<see cref="GetDocumentName"/> の結果)</param>
        /// <param name="pageIndex">ページインデックス (0 始まり)</param>
        /// <param name="pageCount">PDF の総ページ数</param>
        /// <param name="format">出力画像形式</param>
        /// <returns>出力ファイル名 (拡張子を含む)</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> が範囲外の場合</exception>
        public static string GetFileName(string documentName, int pageIndex, int pageCount, OutputImageFormat format)
        {
            if (pageIndex < 0 || pageIndex >= pageCount)
            {
                throw new ArgumentOutOfRangeException(nameof(pageIndex), pageIndex, "ページインデックスが範囲外です。");
            }

            int digitCount = Math.Max(MinPageNumberDigits, pageCount.ToString(CultureInfo.InvariantCulture).Length);
            string pageNumber = (pageIndex + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digitCount, '0');
            return $"{documentName}_page_{pageNumber}{ImageBitmapHelper.GetFileExtension(format)}";
        }
    }
}
