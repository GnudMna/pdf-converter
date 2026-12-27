using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Text.RegularExpressions;

namespace PdfConverter.Infrastructure
{
    /// <summary>
    /// 例外メッセージをユーザー向け表示用に整形する
    /// </summary>
    public static partial class ExceptionFormattingHelper
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>他のプロセスが使用中のファイルを開こうとしたときの HResult</summary>
        private const int SharingViolationHResult = unchecked((int)0x80070020);

        /// <summary>同名のファイルが存在するときの HResult (ERROR_FILE_EXISTS)</summary>
        private const int FileExistsHResult = unchecked((int)0x80070050);

        /// <summary>同名のファイル・フォルダーが存在するときの HResult (ERROR_ALREADY_EXISTS)</summary>
        private const int AlreadyExistsHResult = unchecked((int)0x800700B7);

        /// <summary>他のプロセスがクリップボードを開いているときの HResult (CLIPBRD_E_CANT_OPEN)</summary>
        private const int ClipboardCannotOpenHResult = unchecked((int)0x800401D0);


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// ユーザー向けに表示する例外メッセージを返す<br/>
        /// .NET が英語で生成する代表的な例外のメッセージは日本語に置き換える<br/>
        /// 根本原因のメッセージが異なる場合は内部例外のメッセージを括弧付きで付加する
        /// </summary>
        /// <param name="exception">対象の例外</param>
        /// <returns>表示用メッセージ</returns>
        public static string GetUserMessage(Exception? exception)
        {
            if (exception == null)
            {
                return string.Empty;
            }

            Exception root = Unwrap(exception);
            string message = GetPlainMessage(root);

            Exception? inner = root.InnerException;
            while (inner != null)
            {
                string innerMessage = GetPlainMessage(inner);
                if (!string.IsNullOrWhiteSpace(innerMessage)
                    && !string.Equals(message, innerMessage, StringComparison.Ordinal)
                    && message.IndexOf(innerMessage, StringComparison.Ordinal) < 0)
                {
                    message = $"{message} ({innerMessage})";
                    break;
                }

                inner = inner.InnerException;
            }

            return message;
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 例外メッセージを返す<br/>
        /// <see cref="ArgumentException"/> が自動で付加する "(Parameter 'xxx')" と、
        /// <see cref="ArgumentOutOfRangeException"/> が付加する "Actual value was ..." は利用者に不要なため取り除く
        /// </summary>
        /// <param name="exception">対象の例外</param>
        /// <returns>引数名や実際の値を含まないメッセージ</returns>
        private static string GetPlainMessage(Exception exception)
        {
            string? translated = Translate(exception);
            if (translated != null)
            {
                return translated;
            }

            string message = exception.Message ?? string.Empty;
            if (exception is not ArgumentException argumentException)
            {
                return message;
            }

            if (argumentException is ArgumentOutOfRangeException { ActualValue: not null })
            {
                int actualValueIndex = message.LastIndexOf('\n');
                if (actualValueIndex >= 0)
                {
                    message = message[..actualValueIndex].TrimEnd('\r');
                }
            }

            if (!string.IsNullOrEmpty(argumentException.ParamName))
            {
                string parameterSuffix = $" (Parameter '{argumentException.ParamName}')";
                if (message.EndsWith(parameterSuffix, StringComparison.Ordinal))
                {
                    message = message[..^parameterSuffix.Length];
                }
            }

            return message;
        }

        /// <summary>
        /// .NET が英語で生成する例外メッセージを日本語に置き換える<br/>
        /// 同じ型をアプリ自身が日本語のメッセージ付きで投げることがあるため、型だけでなく HResult や文面でも判定する
        /// </summary>
        /// <param name="exception">対象の例外</param>
        /// <returns>日本語のメッセージ。置き換えの対象外なら null</returns>
        private static string? Translate(Exception exception)
        {
            string message = exception.Message ?? string.Empty;
            return exception switch
            {
                IOException { HResult: SharingViolationHResult }
                    => WithPath("ファイルが他のプログラムで使用中です", message),
                IOException { HResult: FileExistsHResult or AlreadyExistsHResult }
                    => WithPath("同じ名前のファイルまたはフォルダーが既に存在します", message),
                UnauthorizedAccessException when !ContainsJapaneseOutsidePath(message)
                    => WithPath("アクセスが拒否されました", message),
                DirectoryNotFoundException when !ContainsJapaneseOutsidePath(message)
                    => WithPath("フォルダーが見つかりません", message),
                PathTooLongException when !ContainsJapaneseOutsidePath(message)
                    => WithPath("パスが長すぎます", message),
                FileNotFoundException when !ContainsJapaneseOutsidePath(message)
                    => WithPath("ファイルが見つかりません", message),
                InvalidDataException when !ContainsJapaneseOutsidePath(message)
                    => "データの形式が不正か、破損しています。",
                // ソケットの失敗は文面に OS の日本語が混ざるため、日本語の有無では判定しない
                HttpIOException or IOException { InnerException: SocketException }
                    => "サーバーとの通信が途中で切断されました。",
                HttpRequestException { StatusCode: { } statusCode }
                    => $"サーバーがエラーを返しました (HTTP {(int)statusCode})。",
                HttpRequestException => "サーバーに接続できませんでした。",
                AuthenticationException => "安全な接続を確立できませんでした。",
                COMException { HResult: ClipboardCannotOpenHResult }
                    => "他のプログラムがクリップボードを使用中です。",
                OutOfMemoryException when !ContainsJapaneseOutsidePath(message) => "メモリが不足しています。",
                _ => null,
            };
        }

        /// <summary>元のメッセージが引用符で囲んで含むパスを、日本語の説明の後ろに付ける</summary>
        /// <param name="description">日本語の説明</param>
        /// <param name="originalMessage">元の例外メッセージ</param>
        /// <returns>パスがあれば "説明: パス"、なければ "説明。"</returns>
        private static string WithPath(string description, string originalMessage)
        {
            Match match = QuotedPathRegex().Match(originalMessage);
            return match.Success ? $"{description}: {match.Groups[1].Value}" : $"{description}。";
        }

        /// <summary>
        /// パスを除いた部分に日本語が含まれるかを返す<br/>
        /// 英語のメッセージでも、パスに日本語が含まれることがあるため除いて調べる
        /// </summary>
        /// <param name="message">例外メッセージ</param>
        /// <returns>true: 日本語のメッセージ / false: それ以外</returns>
        private static bool ContainsJapaneseOutsidePath(string message)
        {
            return JapaneseRegex().IsMatch(QuotedPathRegex().Replace(message, string.Empty));
        }

        /// <summary>引用符で囲まれたパス (パス内の引用符も含めて、最初から最後の引用符まで)</summary>
        [GeneratedRegex("'(.+)'")]
        private static partial Regex QuotedPathRegex();

        /// <summary>ひらがな・カタカナ・漢字</summary>
        [GeneratedRegex(@"[\u3040-\u30FF\u4E00-\u9FFF]")]
        private static partial Regex JapaneseRegex();

        /// <summary>AggregateException を単一の根本原因例外に展開する</summary>
        /// <param name="exception">展開する例外</param>
        /// <returns>展開後の例外</returns>
        private static Exception Unwrap(Exception exception)
        {
            if (exception is AggregateException aggregate)
            {
                return aggregate.Flatten().InnerException ?? exception;
            }

            return exception;
        }
    }
}
