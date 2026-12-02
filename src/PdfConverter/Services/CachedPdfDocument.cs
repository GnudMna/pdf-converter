using System;

namespace PdfConverter.Services
{
    /// <summary>
    /// 開いたまま再利用する PDFium の文書と、その使用数を管理する
    /// </summary>
    /// <remarks>
    /// キャッシュから外された (<see cref="Evict"/>) 後、使用中の参照がすべて解放された時点で文書を閉じる
    /// </remarks>
    internal sealed class CachedPdfDocument
    {
        /********************************************************************************/
        /*                                 ローカル変数                                 */
        /********************************************************************************/
        /// <summary>使用数と破棄状態を保護するロックオブジェクト</summary>
        private readonly object _referenceLock = new object();

        /// <summary>文書を開いたファイルのパス</summary>
        private readonly string _filePath;

        /// <summary>文書を開いた時点のファイル最終更新日時 (UTC)</summary>
        private readonly DateTime _lastWrite;

        /// <summary>文書を開いた時点のファイルサイズ (バイト)</summary>
        private readonly long _fileSize;

        /// <summary>使用中の参照の数</summary>
        private int _referenceCount;

        /// <summary>キャッシュから外されたかどうか</summary>
        private bool _evicted;


        /********************************************************************************/
        /*                                コンストラクタ                                */
        /********************************************************************************/
        /// <summary>
        /// 開いた文書を、参照を 1 つ取得した状態で保持する
        /// </summary>
        /// <param name="document">開いた文書</param>
        /// <param name="filePath">文書を開いたファイルのパス</param>
        /// <param name="lastWrite">文書を開いた時点のファイル最終更新日時 (UTC)</param>
        /// <param name="fileSize">文書を開いた時点のファイルサイズ (バイト)</param>
        public CachedPdfDocument(PdfiumDocument document, string filePath, DateTime lastWrite, long fileSize)
        {
            Document = document;
            _filePath = filePath;
            _lastWrite = lastWrite;
            _fileSize = fileSize;
            _referenceCount = 1;
        }


        /********************************************************************************/
        /*                                  プロパティ                                  */
        /********************************************************************************/
        /// <summary>PDFium の文書</summary>
        public PdfiumDocument Document { get; }


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 指定したファイルの現在の状態から開いた文書かどうかを返す
        /// </summary>
        /// <param name="filePath">ファイルのパス</param>
        /// <param name="lastWrite">ファイル最終更新日時 (UTC)</param>
        /// <param name="fileSize">ファイルサイズ (バイト)</param>
        /// <returns>一致する場合は <c>true</c></returns>
        public bool Matches(string filePath, DateTime lastWrite, long fileSize)
        {
            return string.Equals(_filePath, filePath, StringComparison.OrdinalIgnoreCase) && _lastWrite == lastWrite && _fileSize == fileSize;
        }

        /// <summary>
        /// 参照を 1 つ取得する
        /// </summary>
        /// <returns>取得できた場合は <c>true</c>、キャッシュから外されている場合は <c>false</c></returns>
        public bool TryAddReference()
        {
            lock (_referenceLock)
            {
                if (_evicted)
                {
                    return false;
                }

                _referenceCount++;
                return true;
            }
        }

        /// <summary>
        /// 参照を 1 つ解放し、キャッシュから外されていて参照がなくなった場合は文書を閉じる
        /// </summary>
        public void Release()
        {
            bool shouldDispose;
            lock (_referenceLock)
            {
                _referenceCount--;
                shouldDispose = _evicted && _referenceCount == 0;
            }

            if (shouldDispose)
            {
                Document.Dispose();
            }
        }

        /// <summary>
        /// キャッシュから外し、参照がなければ文書を閉じる
        /// </summary>
        public void Evict()
        {
            bool shouldDispose;
            lock (_referenceLock)
            {
                if (_evicted)
                {
                    return;
                }

                _evicted = true;
                shouldDispose = _referenceCount == 0;
            }

            if (shouldDispose)
            {
                Document.Dispose();
            }
        }
    }
}
