using System.Text.RegularExpressions;

namespace PdfConverter.Infrastructure
{
    /// <summary>
    /// 引数エラーのメッセージに含める指定値を扱う<br/>
    /// 打ち間違いでパスワードが指定値に紛れてもログへ残らないよう、指定値に印を付け、表示用とログ用を作り分ける
    /// </summary>
    internal static class ArgumentErrorText
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>指定値の開始を示す印</summary>
        private const char ValueStart = '\u0001';

        /// <summary>指定値の終了を示す印</summary>
        private const char ValueEnd = '\u0002';

        /// <summary>印を付けた 1 箇所の範囲</summary>
        private static readonly Regex MarkedValue = new Regex($"{ValueStart}[^{ValueEnd}]*{ValueEnd}");


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>メッセージへ埋め込む指定値に印を付ける</summary>
        /// <param name="value">指定値</param>
        /// <returns>印を付けた指定値 (指定値に含まれる印の文字は、範囲が途中で終わらないよう取り除く)</returns>
        public static string Mark(string? value)
        {
            return $"{ValueStart}{ForDisplay(value ?? string.Empty)}{ValueEnd}";
        }

        /// <summary>印を取り除き、画面に表示するメッセージにする</summary>
        /// <param name="marked">指定値に印を付けたメッセージ</param>
        /// <returns>表示用のメッセージ</returns>
        public static string ForDisplay(string marked)
        {
            return marked.Replace(ValueStart.ToString(), string.Empty).Replace(ValueEnd.ToString(), string.Empty);
        }

        /// <summary>指定値を伏せて、ログに記録するメッセージにする</summary>
        /// <param name="marked">指定値に印を付けたメッセージ</param>
        /// <returns>ログ用のメッセージ</returns>
        public static string ForLog(string marked)
        {
            return MarkedValue.Replace(marked, "***");
        }
    }
}
