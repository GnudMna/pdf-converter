using System;
using System.IO;
using PdfConverter.Infrastructure;
using PdfConverter.Tests.Helpers;
using Xunit;

namespace PdfConverter.Tests.Infrastructure
{
    /// <summary>
    /// 引数エラーのログ用メッセージに指定値が残らないことを検証する
    /// </summary>
    [Collection(GlobalStateTestCollection.Name)]
    public class ArgumentErrorTextTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 指定値は画面用のメッセージに残し、ログ用では伏せることを検証する
        /// </summary>
        [Theory]
        [InlineData("--pasword=secret")]
        [InlineData("--password:secret")]
        [InlineData("--overwrite=secret")]
        [InlineData("--format=secret")]
        [InlineData("--resolution-mode=secret")]
        [InlineData("--jpeg-quality=secret")]
        [InlineData("--pages=secret")]
        public void TryParse_InvalidValue_HidesValueOnlyInLogMessage(string arg)
        {
            bool isBatch = BatchCliParser.TryParse(["-o", "out", arg, "a.pdf"], out _, out string errorMessage, out string logMessage);

            Assert.True(isBatch);
            Assert.Contains("secret", errorMessage);
            Assert.DoesNotContain("secret", logMessage);
            Assert.Contains("***", logMessage);
        }

        /// <summary>
        /// 真偽値の誤りでは、ログにオプション名を残すことを検証する
        /// </summary>
        [Fact]
        public void TryParse_InvalidFlagValue_KeepsOptionNameInLogMessage()
        {
            bool isBatch = BatchCliParser.TryParse(["-o", "out", "--overwrite=secret", "a.pdf"], out _, out string errorMessage, out string logMessage);

            Assert.True(isBatch);
            Assert.Equal("オプション --overwrite=secret の値は true または false で指定してください。", errorMessage);
            Assert.Equal("オプション --overwrite=*** の値は true または false で指定してください。", logMessage);
        }

        /// <summary>
        /// 指定値が 2 箇所あるメッセージは、それぞれを伏せて間の文字を残すことを検証する
        /// </summary>
        [Fact]
        public void TryParse_InvalidPages_HidesEachValueSeparately()
        {
            bool isBatch = BatchCliParser.TryParse(["-o", "out", "--pages=secret", "a.pdf"], out _, out _, out string logMessage);

            Assert.True(isBatch);
            Assert.Equal("--pages の指定が不正です: *** (***)", logMessage);
        }

        /// <summary>
        /// パスワードファイルを読み取れない場合、値は伏せ、原因の型名をログに記録することを検証する
        /// </summary>
        [Fact]
        public void TryResolve_MissingPasswordFile_LogsExceptionTypeWithoutPath()
        {
            string logDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            string path = Path.Combine(logDirectory, "secret.txt");
            var options = new BatchCliOptions { PasswordFilePath = path };
            ApplicationLogger.LogDirectory = logDirectory;
            try
            {
                bool resolved = BatchPasswordResolver.TryResolve(options, () => Stream.Null, _ => null, out _, out string logMessage);

                Assert.False(resolved);
                Assert.Equal("パスワードファイルを読み取れませんでした: *** (***)", logMessage);

                string log = File.ReadAllText(Path.Combine(logDirectory, "error.log"));
                Assert.Contains("NotFoundException", log);
                Assert.DoesNotContain("secret", log);
            }
            finally
            {
                ApplicationLogger.LogDirectory = null;
                Directory.Delete(logDirectory, recursive: true);
            }
        }

        /// <summary>
        /// 環境変数名は画面用のメッセージに残し、ログ用では伏せることを検証する
        /// </summary>
        [Fact]
        public void TryResolve_UnsetEnvironmentVariable_HidesNameOnlyInLogMessage()
        {
            var options = new BatchCliOptions { PasswordEnvironmentVariable = "secret" };

            bool resolved = BatchPasswordResolver.TryResolve(options, () => Stream.Null, _ => null, out string errorMessage, out string logMessage);

            Assert.False(resolved);
            Assert.Contains("secret", errorMessage);
            Assert.DoesNotContain("secret", logMessage);
        }

        /// <summary>
        /// 指定値に印の文字が含まれていても、値の全体を伏せることを検証する
        /// </summary>
        [Fact]
        public void ForLog_ValueContainingMarker_HidesWholeValue()
        {
            string marked = $"不正: {ArgumentErrorText.Mark("a\u0002secret")}";

            Assert.Equal("不正: ***", ArgumentErrorText.ForLog(marked));
        }
    }
}
