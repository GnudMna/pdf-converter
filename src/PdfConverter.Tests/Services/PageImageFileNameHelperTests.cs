using System;
using PdfConverter.Models;
using PdfConverter.Services;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="PageImageFileNameHelper"/> の出力ファイル名生成を検証する
    /// </summary>
    public class PageImageFileNameHelperTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// ページ番号が総ページ数の桁数 (最低 3 桁) までゼロ埋めされることを検証する
        /// </summary>
        [Theory]
        [InlineData(0, 1, "report_page_001.png")]
        [InlineData(8, 9, "report_page_009.png")]
        [InlineData(9, 10, "report_page_010.png")]
        [InlineData(4, 150, "report_page_005.png")]
        [InlineData(998, 999, "report_page_999.png")]
        [InlineData(0, 1000, "report_page_0001.png")]
        public void GetFileName_PadsPageNumberToAtLeastThreeDigits(int pageIndex, int pageCount, string expected)
        {
            Assert.Equal(expected, PageImageFileNameHelper.GetFileName("report", pageIndex, pageCount, OutputImageFormat.Png));
        }

        /// <summary>
        /// 出力形式に応じた拡張子が付くことを検証する
        /// </summary>
        [Theory]
        [InlineData(OutputImageFormat.Png, "report_page_002.png")]
        [InlineData(OutputImageFormat.Jpeg, "report_page_002.jpg")]
        [InlineData(OutputImageFormat.Bmp, "report_page_002.bmp")]
        public void GetFileName_AppendsFormatExtension(OutputImageFormat format, string expected)
        {
            Assert.Equal(expected, PageImageFileNameHelper.GetFileName("report", 1, 5, format));
        }

        /// <summary>
        /// 文書名が拡張子を除いたファイル名になり、得られない場合は output になることを検証する
        /// </summary>
        [Theory]
        [InlineData(@"C:\docs\report.pdf", "report")]
        [InlineData(@"C:\docs\見積書 v1.2.docx", "見積書 v1.2")]
        [InlineData(@"C:\docs\.pdf", "output")]
        public void GetDocumentName_ReturnsFileNameWithoutExtension(string documentPath, string expected)
        {
            Assert.Equal(expected, PageImageFileNameHelper.GetDocumentName(documentPath));
        }

        /// <summary>
        /// 範囲外のページインデックスで ArgumentOutOfRangeException になることを検証する
        /// </summary>
        [Theory]
        [InlineData(-1, 5)]
        [InlineData(5, 5)]
        [InlineData(0, 0)]
        public void GetFileName_OutOfRange_ThrowsArgumentOutOfRangeException(int pageIndex, int pageCount)
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => PageImageFileNameHelper.GetFileName("report", pageIndex, pageCount, OutputImageFormat.Png));
        }
    }
}
