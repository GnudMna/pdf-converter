using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PdfConverter.Services;

namespace PdfConverter.Views
{
    /// <summary>
    /// アプリのテーマに合わせた確認ダイアログ
    /// </summary>
    public partial class ConfirmDialog : Window
    {
        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>ダイアログの結果</summary>
        public bool Result { get; private set; }


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 指定したメッセージ、タイトル、アイコン、肯定ボタンのラベル、否定ボタンのラベルを使用して確認ダイアログを初期化する
        /// </summary>
        /// <param name="message">表示するメッセージ</param>
        /// <param name="title">ダイアログのタイトル</param>
        /// <param name="icon">表示するアイコン</param>
        /// <param name="yesText">肯定ボタンのラベル</param>
        /// <param name="noText">否定ボタンのラベル</param>
        public ConfirmDialog(string message, string title, DialogIcon icon, string yesText, string noText)
            : this(message, title, icon, yesText, noText, showNoButton: true)
        {
        }

        /// <summary>
        /// OK のみのメッセージダイアログとして初期化する
        /// </summary>
        /// <param name="message">表示するメッセージ</param>
        /// <param name="title">ダイアログのタイトル</param>
        /// <param name="icon">表示するアイコン</param>
        /// <param name="okText">OK ボタンのラベル</param>
        public ConfirmDialog(string message, string title, DialogIcon icon, string okText)
            : this(message, title, icon, okText, noText: null, showNoButton: false)
        {
        }

        /// <summary>
        /// 公開コンストラクターの共通処理として、メッセージの要約と詳細・アイコン・ボタンを設定する
        /// </summary>
        /// <param name="message">表示するメッセージ (空行 1 行を挟んだ後ろの部分は詳細として別枠に表示する)</param>
        /// <param name="title">ダイアログのタイトル</param>
        /// <param name="icon">表示するアイコン</param>
        /// <param name="yesText">肯定ボタンのラベル</param>
        /// <param name="noText">否定ボタンのラベル (<paramref name="showNoButton"/> が <c>false</c> の場合は未使用)</param>
        /// <param name="showNoButton">否定ボタンを表示するかどうか</param>
        private ConfirmDialog(
            string message,
            string title,
            DialogIcon icon,
            string yesText,
            string? noText,
            bool showNoButton)
        {
            InitializeComponent();
            Title = title;
            TitleText.Text = title;
            MessageText.Text = GetSummaryMessage(message);
            YesButton.Content = yesText;
            ApplyIcon(icon);

            if (showNoButton)
            {
                NoButton.Content = noText;
            }
            else
            {
                NoButton.Visibility = Visibility.Collapsed;
            }

            ApplyKeyboardButtons(icon, showNoButton);

            string? detail = GetDetailMessage(message);
            if (!string.IsNullOrEmpty(detail))
            {
                DetailText.Text = detail;
                DetailScroll.Visibility = Visibility.Visible;
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 肯定ボタンがクリックされたときの処理
        /// </summary>
        /// <param name="sender">イベントの送信元</param>
        /// <param name="e">イベントの引数</param>
        private void YesButton_Click(object sender, RoutedEventArgs e)
        {
            Result = true;
            DialogResult = true;
            Close();
        }

        /// <summary>
        /// 否定ボタンがクリックされたときの処理
        /// </summary>
        /// <param name="sender">イベントの送信元</param>
        /// <param name="e">イベントの引数</param>
        private void NoButton_Click(object sender, RoutedEventArgs e)
        {
            Result = false;
            DialogResult = false;
            Close();
        }

        /// <summary>
        /// Esc と Enter に対応するボタンを設定する
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        /// <param name="showNoButton">否定ボタンを表示するかどうか</param>
        private void ApplyKeyboardButtons(DialogIcon icon, bool showNoButton)
        {
            (bool cancelWithNo, bool defaultToNo) = SelectKeyboardButtons(icon, showNoButton);
            Button cancelButton = cancelWithNo ? NoButton : YesButton;
            cancelButton.IsCancel = true;

            Button defaultButton = defaultToNo ? NoButton : YesButton;
            defaultButton.IsDefault = true;

            // Enter で押されるボタンが分かるように、開いた直後のフォーカスを合わせる
            FocusManager.SetFocusedElement(this, defaultButton);
        }

        /// <summary>
        /// Esc と Enter に割り当てるボタンを決める<br/>
        /// Esc は否定ボタン (OK のみの場合は OK ボタン)。Enter の既定は、警告の確認では取り消せない操作を避けるため否定ボタン、それ以外は肯定ボタン
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        /// <param name="showNoButton">否定ボタンを表示するかどうか</param>
        /// <returns>Esc と Enter のそれぞれに否定ボタンを割り当てるかどうか</returns>
        internal static (bool CancelWithNo, bool DefaultToNo) SelectKeyboardButtons(DialogIcon icon, bool showNoButton)
        {
            // アイコン未指定は警告アイコンで表示するため、警告と同じ扱いにする
            bool isWarning = icon is DialogIcon.Warning or DialogIcon.None;
            return (showNoButton, showNoButton && isWarning);
        }

        /// <summary>
        /// メッセージの要約を取得する
        /// </summary>
        /// <param name="message">メッセージ</param>
        /// <returns>要約</returns>
        private static string GetSummaryMessage(string message)
        {
            int separator = message.IndexOf("\n\n", StringComparison.Ordinal);
            return separator >= 0 ? message.Substring(0, separator) : message;
        }

        /// <summary>
        /// メッセージの詳細を取得する
        /// </summary>
        /// <param name="message">メッセージ</param>
        /// <returns>詳細</returns>
        private static string? GetDetailMessage(string message)
        {
            int separator = message.IndexOf("\n\n", StringComparison.Ordinal);
            return separator >= 0 ? message.Substring(separator + 2) : null;
        }

        /// <summary>
        /// アイコンを適用する
        /// </summary>
        /// <param name="icon">表示するアイコン</param>
        private void ApplyIcon(DialogIcon icon)
        {
            switch (icon)
            {
                case DialogIcon.Error:
                    SetIcon(
                        (Brush)FindResource("StatusErrorBackgroundBrush"),
                        (Brush)FindResource("StatusErrorForegroundBrush"),
                        "M12 2 A10 10 0 1 0 12 22 A10 10 0 1 0 12 2 M8 8 L16 16 M16 8 L8 16");
                    break;
                case DialogIcon.Information:
                    SetIcon(
                        (Brush)FindResource("StatusInfoBackgroundBrush"),
                        (Brush)FindResource("StatusInfoForegroundBrush"),
                        "M12 2 A10 10 0 1 0 12 22 A10 10 0 1 0 12 2 M12 10 L12 11 M12 14 L12 16");
                    break;
                case DialogIcon.Warning:
                default:
                    SetIcon(
                        (Brush)FindResource("StatusWarningBackgroundBrush"),
                        (Brush)FindResource("StatusWarningForegroundBrush"),
                        "M12 2 L22 20 L2 20 Z M12 9 L12 14 M12 17 L12 17");
                    break;
            }
        }

        /// <summary>
        /// アイコンを設定する
        /// </summary>
        /// <param name="background">背景</param>
        /// <param name="foreground">前景</param>
        /// <param name="geometry">ジオメトリ</param>
        private void SetIcon(Brush background, Brush foreground, string geometry)
        {
            IconBorder.Background = background;
            IconPath.Fill = foreground;
            IconPath.Data = Geometry.Parse(geometry);
        }
    }
}
