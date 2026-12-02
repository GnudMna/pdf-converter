using PdfConverter.ViewModels.Coordinators;
using Xunit;

namespace PdfConverter.Tests.ViewModels.Coordinators
{
    /// <summary>
    /// <see cref="PreviewPageNumberResolver"/> の描画するページ番号の決定と検証を検証する
    /// </summary>
    public sealed class PreviewPageNumberResolverTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 範囲内の入力値はそのページ番号として有効になることを検証する
        /// </summary>
        [Fact]
        public void Resolve_ValidInput_ReturnsPageNumber()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: false, displayedPageNumber: 0, "3", pageCount: 5);

            Assert.True(result.IsValid);
            Assert.Equal(3, result.PageNumber);
            Assert.Null(result.FieldMessage);
            Assert.Null(result.StatusMessage);
        }

        /// <summary>
        /// 数値でない・1 未満の入力値は、入力欄とステータスのメッセージ付きで無効になることを検証する
        /// </summary>
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("0")]
        [InlineData("-1")]
        public void Resolve_NonPositiveOrNonNumericInput_ReturnsInvalid(string pageNumberText)
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: false, displayedPageNumber: 0, pageNumberText, pageCount: 5);

            Assert.False(result.IsValid);
            Assert.Equal("1 以上のページ番号を入力してください。", result.FieldMessage);
            Assert.Equal("有効なページ番号を入力してください。", result.StatusMessage);
        }

        /// <summary>
        /// ページ数を超える入力値は、範囲を示すメッセージ付きで無効になることを検証する
        /// </summary>
        [Fact]
        public void Resolve_InputBeyondPageCount_ReturnsInvalidWithRange()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: false, displayedPageNumber: 0, "6", pageCount: 5);

            Assert.False(result.IsValid);
            Assert.Equal("1 ～ 5 のページ番号を入力してください。", result.FieldMessage);
            Assert.Equal("ページ番号が PDF のページ数の範囲外です。", result.StatusMessage);
        }

        /// <summary>
        /// ページ数が未確定 (0) の間は上限を検査しないことを検証する
        /// </summary>
        [Fact]
        public void Resolve_UnknownPageCount_DoesNotCheckUpperBound()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: false, displayedPageNumber: 0, "100", pageCount: 0);

            Assert.True(result.IsValid);
            Assert.Equal(100, result.PageNumber);
        }

        /// <summary>
        /// 描画済みのページを使う指定では、入力途中の値ではなく描画済みのページ番号を使うことを検証する
        /// </summary>
        [Fact]
        public void Resolve_UseDisplayedPage_IgnoresInput()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: true, displayedPageNumber: 2, "abc", pageCount: 5);

            Assert.True(result.IsValid);
            Assert.Equal(2, result.PageNumber);
        }

        /// <summary>
        /// 描画済みのページを使う指定でも、未描画の場合は入力値を使うことを検証する
        /// </summary>
        [Fact]
        public void Resolve_UseDisplayedPageBeforeFirstRender_UsesInput()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: true, displayedPageNumber: 0, "4", pageCount: 5);

            Assert.True(result.IsValid);
            Assert.Equal(4, result.PageNumber);
        }

        /// <summary>
        /// 描画済みのページがページ数を超える場合 (ページ数の少ない PDF に変わった場合など) は無効になることを検証する
        /// </summary>
        [Fact]
        public void Resolve_DisplayedPageBeyondPageCount_ReturnsInvalid()
        {
            PreviewPageNumberResolver.Result result = PreviewPageNumberResolver.Resolve(useDisplayedPage: true, displayedPageNumber: 8, "1", pageCount: 5);

            Assert.False(result.IsValid);
            Assert.Equal("ページ番号が PDF のページ数の範囲外です。", result.StatusMessage);
        }
    }
}
