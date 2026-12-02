using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PdfConverter.Infrastructure
{
    /// <summary>
    /// バッチモード向けのコンソール出力補助
    /// </summary>
    internal static class BatchConsoleHelper
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>親プロセスのコンソールへ接続するための識別子</summary>
        private const int AttachParentProcess = -1;


        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>コンソールを確保済みかどうか</summary>
        private static volatile bool _consoleReady;

        /// <summary>コンソール確保処理の排他用 (並列保存の進捗通知から同時に呼ばれうるため)</summary>
        private static readonly object ConsoleLock = new object();


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>標準出力へ 1 行書き込む</summary>
        /// <param name="message">メッセージ</param>
        public static void WriteLine(string? message)
        {
            EnsureConsole();
            Console.Out.WriteLine(message ?? string.Empty);
        }

        /// <summary>標準エラーへ 1 行書き込む</summary>
        /// <param name="message">メッセージ</param>
        public static void WriteErrorLine(string? message)
        {
            EnsureConsole();
            Console.Error.WriteLine(message ?? string.Empty);
        }

        /// <summary>
        /// 親プロセスのコンソールがあれば接続する (無い場合に新しいコンソールは作らない)<br/>
        /// Ctrl+C の受信は、コンソールへ接続した後に登録したハンドラーでないと届かないため、受信を登録する前に呼び出す
        /// </summary>
        /// <returns>true: コンソールへ接続済み / false: 親のコンソールが無い</returns>
        public static bool TryAttachParentConsole()
        {
            lock (ConsoleLock)
            {
                if (_consoleReady)
                {
                    return true;
                }

                if (!AttachConsole(AttachParentProcess))
                {
                    return false;
                }

                InitializeWriters();
                return true;
            }
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>コンソール出力先を利用可能にする</summary>
        private static void EnsureConsole()
        {
            if (_consoleReady)
            {
                return;
            }

            lock (ConsoleLock)
            {
                if (_consoleReady)
                {
                    return;
                }

                if (!AttachConsole(AttachParentProcess))
                {
                    AllocConsole();
                }

                InitializeWriters();
            }
        }

        /// <summary>接続済みのコンソールへ書き込むライターを設定し、利用可能にする (<see cref="ConsoleLock"/> 取得中に呼ぶ)</summary>
        private static void InitializeWriters()
        {
            try
            {
                // Console.SetOut / SetError は同期化されたライターを設定するため、複数スレッドからの書き込みも安全
                // StreamWriter の既定は UTF-8 のため、コンソールのコードページ (日本語環境の既定は 932) を指定しないと文字化けする
                // リダイレクト・パイプの場合も、cmd や PowerShell が受け取り側で使うコードページに合わせて同じ文字コードで書き込む
                Encoding consoleEncoding = Console.OutputEncoding;
                Console.SetOut(CreateWriter(Console.OpenStandardOutput(), consoleEncoding));
                Console.SetError(CreateWriter(Console.OpenStandardError(), consoleEncoding));
            }
            catch (IOException)
            {
            }

            _consoleReady = true;
        }

        /// <summary>コンソールの文字コードで書き込むライターを作成する (UTF-8 の場合も BOM は出力しない)</summary>
        /// <param name="stream">書き込み先</param>
        /// <param name="consoleEncoding">コンソールの出力コードページに対応する文字コード</param>
        /// <returns>書き込むたびにフラッシュするライター</returns>
        internal static StreamWriter CreateWriter(Stream stream, Encoding consoleEncoding)
        {
            Encoding encoding = consoleEncoding.CodePage == Encoding.UTF8.CodePage
                ? new UTF8Encoding(false)
                : consoleEncoding;
            return new StreamWriter(stream, encoding) { AutoFlush = true };
        }


        /********************************************************************************/
        /*                                Win32 API 定義                                */
        /********************************************************************************/
        /// <summary>指定したプロセスのコンソールへ接続する (<c>-1</c> で親プロセス)</summary>
        /// <param name="dwProcessId">接続先のプロセス ID</param>
        /// <returns>接続できた場合は <c>true</c></returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        /// <summary>このプロセス用の新しいコンソールを割り当てる</summary>
        /// <returns>割り当てられた場合は <c>true</c></returns>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AllocConsole();
    }
}
