using PdfConverter.Services;
using PdfConverter.Views;
using Xunit;

namespace PdfConverter.Tests.Views
{
    /// <summary>
    /// <see cref="ConfirmDialog"/> の Esc と Enter に割り当てるボタンの選択を検証する
    /// </summary>
    public class ConfirmDialogTests
    {
        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/

        /// <summary>
        /// 警告の確認では、Esc と Enter の両方が否定ボタンになることを検証する
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        [Theory]
        [InlineData(DialogIcon.Warning)]
        [InlineData(DialogIcon.None)]
        public void SelectKeyboardButtons_WarningConfirmation_UsesNoForBoth(DialogIcon icon)
        {
            (bool cancelWithNo, bool defaultToNo) = ConfirmDialog.SelectKeyboardButtons(icon, showNoButton: true);

            Assert.True(cancelWithNo);
            Assert.True(defaultToNo);
        }

        /// <summary>
        /// 警告以外の確認では、Esc が否定ボタン、Enter が肯定ボタンになることを検証する
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        [Theory]
        [InlineData(DialogIcon.Information)]
        [InlineData(DialogIcon.Error)]
        public void SelectKeyboardButtons_OtherConfirmation_UsesYesForEnter(DialogIcon icon)
        {
            (bool cancelWithNo, bool defaultToNo) = ConfirmDialog.SelectKeyboardButtons(icon, showNoButton: true);

            Assert.True(cancelWithNo);
            Assert.False(defaultToNo);
        }

        /// <summary>
        /// OK のみの場合は、アイコンによらず Esc と Enter の両方が OK ボタンになることを検証する
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        [Theory]
        [InlineData(DialogIcon.None)]
        [InlineData(DialogIcon.Information)]
        [InlineData(DialogIcon.Warning)]
        [InlineData(DialogIcon.Error)]
        public void SelectKeyboardButtons_OkOnly_UsesOkForBoth(DialogIcon icon)
        {
            (bool cancelWithNo, bool defaultToNo) = ConfirmDialog.SelectKeyboardButtons(icon, showNoButton: false);

            Assert.False(cancelWithNo);
            Assert.False(defaultToNo);
        }
    }
}
