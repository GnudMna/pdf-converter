using System.IO;
using System.Text;
using PdfConverter.Infrastructure;
using Xunit;

namespace PdfConverter.Tests.Infrastructure
{
    public class BatchConsoleHelperTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        [Fact]
        public void CreateWriter_ShiftJisConsole_WritesInConsoleEncoding()
        {
            Encoding shiftJis = GetShiftJis();
            using var stream = new MemoryStream();

            using (StreamWriter writer = BatchConsoleHelper.CreateWriter(stream, shiftJis))
            {
                writer.Write("変換中: 報告書.pdf");
            }

            Assert.Equal(shiftJis.GetBytes("変換中: 報告書.pdf"), stream.ToArray());
        }

        [Fact]
        public void CreateWriter_Utf8Console_WritesWithoutByteOrderMark()
        {
            using var stream = new MemoryStream();

            using (StreamWriter writer = BatchConsoleHelper.CreateWriter(stream, Encoding.UTF8))
            {
                writer.Write("完了");
            }

            Assert.Equal(new UTF8Encoding(false).GetBytes("完了"), stream.ToArray());
        }

        [Fact]
        public void CreateWriter_Write_FlushesImmediately()
        {
            using var stream = new MemoryStream();
            using StreamWriter writer = BatchConsoleHelper.CreateWriter(stream, Encoding.UTF8);

            writer.Write("a");

            Assert.Equal(1, stream.Length);
        }

        [Fact]
        public void HelpText_ShiftJisConsole_HasNoUnmappableCharacters()
        {
            Encoding shiftJis = GetShiftJis();
            string helpText = BatchCliParser.GetHelpText();

            Assert.Equal(helpText, shiftJis.GetString(shiftJis.GetBytes(helpText)));
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        private static Encoding GetShiftJis()
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(
                932, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)!;
        }
    }
}
