using System.Linq;
using PdfConverter.Services;
using Xunit;

namespace PdfConverter.Tests.Services
{
    /// <summary>
    /// <see cref="PdfDocumentProvider"/> の PDF ヘッダーの検出を検証する
    /// </summary>
    /// <remarks>文書の取得・キャッシュ・パスワードは <see cref="PdfConversionServiceTests"/> で公開 API を通して検証する</remarks>
    public sealed class PdfDocumentProviderTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// PDF ヘッダーの探索位置の境界・不正入力を検証する
        /// </summary>
        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 1)]
        [InlineData(1024, 1024)]
        [InlineData(1025, -1)]
        public void FindPdfHeaderOffset_LeadingBytes_ReturnsExpectedOffset(int leadingLength, int expected)
        {
            byte[] bytes = Enumerable.Repeat((byte)0, leadingLength)
                .Concat(new[] { (byte)'%', (byte)'P', (byte)'D', (byte)'F', (byte)'-' })
                .ToArray();

            Assert.Equal(expected, PdfDocumentProvider.FindPdfHeaderOffset(bytes));
        }

        /// <summary>
        /// null・4 バイト未満・ヘッダーなしの入力で -1 を返すことを検証する
        /// </summary>
        [Fact]
        public void FindPdfHeaderOffset_InvalidInput_ReturnsMinusOne()
        {
            Assert.Equal(-1, PdfDocumentProvider.FindPdfHeaderOffset(null));
            Assert.Equal(-1, PdfDocumentProvider.FindPdfHeaderOffset(new byte[] { (byte)'%', (byte)'P', (byte)'D' }));
            Assert.Equal(-1, PdfDocumentProvider.FindPdfHeaderOffset(System.Text.Encoding.ASCII.GetBytes("NOT A PDF FILE")));
        }
    }
}
