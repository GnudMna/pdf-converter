using System.Globalization;

namespace PdfConverter.ViewModels.Coordinators
{
    /// <summary>
    /// プレビューで描画するページ番号を、入力欄の値またはプレビュー対象のページから決めて検証する
    /// </summary>
    internal static class PreviewPageNumberResolver
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 描画するページ番号を決めて検証する
        /// </summary>
        /// <param name="useDisplayedPage">入力欄ではなく、プレビュー対象のページを使うかどうか (未描画の場合は入力値を使う)</param>
        /// <param name="displayedPageNumber">プレビュー対象のページ番号 (1 始まり、未描画の場合は 0)</param>
        /// <param name="pageNumberText">ページ番号の入力値</param>
        /// <param name="pageCount">PDF のページ数 (未確定の場合は 0 で、上限は検査しない)</param>
        /// <returns>検証結果</returns>
        public static Result Resolve(bool useDisplayedPage, int displayedPageNumber, string? pageNumberText, int pageCount)
        {
            // 再描画は入力途中の値ではなく、プレビュー対象のページにする
            int pageNumber = useDisplayedPage ? displayedPageNumber : 0;
            if (pageNumber < 1 && (!int.TryParse(pageNumberText, out pageNumber) || pageNumber < 1))
            {
                return Result.Invalid(
                    "1 以上のページ番号を入力してください。",
                    "有効なページ番号を入力してください。");
            }

            // ページ数が未確定 (0) の間は上限を判定できないため、検査しない
            if (pageCount > 0 && pageNumber > pageCount)
            {
                return Result.Invalid(
                    $"1 ～ {pageCount.ToString(CultureInfo.CurrentCulture)} のページ番号を入力してください。",
                    "ページ番号が PDF のページ数の範囲外です。");
            }

            return Result.Valid(pageNumber);
        }


        /********************************************************************************/
        /*                                   ネスト型                                   */
        /********************************************************************************/
        /// <summary>
        /// ページ番号の検証結果
        /// </summary>
        /// <param name="PageNumber">描画するページ番号 (1 始まり。無効な場合は 0)</param>
        /// <param name="FieldMessage">入力欄に表示する検証メッセージ (有効な場合は <c>null</c>)</param>
        /// <param name="StatusMessage">ステータスに表示するメッセージ (有効な場合は <c>null</c>)</param>
        internal readonly record struct Result(int PageNumber, string? FieldMessage, string? StatusMessage)
        {
            /// <summary>有効なページ番号かどうか</summary>
            public bool IsValid => StatusMessage == null;

            /// <summary>
            /// 有効な結果を生成する
            /// </summary>
            /// <param name="pageNumber">描画するページ番号 (1 始まり)</param>
            /// <returns>有効な結果</returns>
            public static Result Valid(int pageNumber) => new Result(pageNumber, null, null);

            /// <summary>
            /// 無効な結果を生成する
            /// </summary>
            /// <param name="fieldMessage">入力欄に表示する検証メッセージ</param>
            /// <param name="statusMessage">ステータスに表示するメッセージ</param>
            /// <returns>無効な結果</returns>
            public static Result Invalid(string fieldMessage, string statusMessage) => new Result(0, fieldMessage, statusMessage);
        }
    }
}
