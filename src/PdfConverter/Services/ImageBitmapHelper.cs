using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PdfConverter.Models;

namespace PdfConverter.Services
{
    /// <summary>
    /// ビットマップの透明度処理・エンコードに関する共通処理
    /// </summary>
    public static class ImageBitmapHelper
    {
        /********************************************************************************/
        /*                                     定数                                     */
        /********************************************************************************/
        /// <summary>Pbgra32 の 1 画素あたりのバイト数</summary>
        private const int BytesPerPixel = 4;


        /********************************************************************************/
        /*                              パブリックメソッド                              */
        /********************************************************************************/
        /// <summary>
        /// 透明度設定に応じてビットマップを加工する
        /// </summary>
        /// <param name="source">元画像</param>
        /// <param name="preserveTransparency"><c>true</c> の場合は透明度を保持する</param>
        /// <returns>加工後のビットマップ</returns>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> が <c>null</c> の場合</exception>
        public static BitmapSource ApplyTransparency(BitmapSource source, bool preserveTransparency)
        {
            ArgumentNullException.ThrowIfNull(source);

            if (preserveTransparency)
            {
                return source;
            }

            return FlattenOntoWhiteBackground(source);
        }

        /// <summary>
        /// 指定形式でビットマップをファイルに保存する
        /// </summary>
        /// <param name="source">保存する画像</param>
        /// <param name="outputPath">出力ファイルの絶対パス</param>
        /// <param name="format">出力形式</param>
        /// <param name="jpegQuality">JPEG 品質 (1〜100。JPEG 以外の形式では無視する)</param>
        /// <exception cref="ArgumentNullException"><paramref name="source"/> が <c>null</c> の場合</exception>
        /// <exception cref="ArgumentException"><paramref name="outputPath"/> が <c>null</c>・空文字・空白のみの場合</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="jpegQuality"/> が 1〜100 の範囲外の場合 (JPEG 形式のみ)</exception>
        public static void SaveToFile(BitmapSource source, string outputPath, OutputImageFormat format, int jpegQuality = JpegQuality.Default)
        {
            ArgumentNullException.ThrowIfNull(source);

            if (string.IsNullOrWhiteSpace(outputPath))
            {
                throw new ArgumentException("出力パスが指定されていません。", nameof(outputPath));
            }

            BitmapEncoder encoder = CreateEncoder(format, jpegQuality);
            encoder.Frames.Add(BitmapFrame.Create(source));

            using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
            {
                encoder.Save(fs);
            }
        }

        /// <summary>
        /// 出力形式に対応するファイル拡張子を返す (先頭のドットを含む)
        /// </summary>
        /// <param name="format">出力形式</param>
        /// <returns>ファイル拡張子 (先頭のドットを含む)</returns>
        /// <exception cref="ArgumentOutOfRangeException">未対応の出力形式の場合</exception>
        public static string GetFileExtension(OutputImageFormat format)
        {
            switch (format)
            {
                case OutputImageFormat.Png:
                    return ".png";
                case OutputImageFormat.Jpeg:
                    return ".jpg";
                case OutputImageFormat.Bmp:
                    return ".bmp";
                default:
                    throw new ArgumentOutOfRangeException(nameof(format), format, "未対応の出力形式です。");
            }
        }

        /// <summary>
        /// 指定形式が透明度をサポートするかどうかを返す
        /// </summary>
        /// <remarks>
        /// BMP はアルファ付きで書き出すと透明部分が (0,0,0,0) となり、黒く表示されるため非対応とする。
        /// </remarks>
        /// <param name="format">出力形式</param>
        /// <returns>true: 透明度をサポートする / false: 透明度をサポートしない</returns>
        public static bool SupportsTransparency(OutputImageFormat format)
        {
            return format == OutputImageFormat.Png;
        }


        /********************************************************************************/
        /*                             プライベートメソッド                             */
        /********************************************************************************/
        /// <summary>
        /// 透明チャンネルを持つ画像を白背景に合成する
        /// </summary>
        /// <param name="source">透明チャンネルを持つ画像</param>
        /// <returns>白背景に合成されたビットマップ</returns>
        /// <remarks>
        /// <see cref="RenderTargetBitmap"/> は表示先のないセッション (切断中のセッションなど) で何も描かないことがあるため、画素を直接計算する。
        /// </remarks>
        private static WriteableBitmap FlattenOntoWhiteBackground(BitmapSource source)
        {
            var width = source.PixelWidth;
            var height = source.PixelHeight;
            var premultiplied = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
            var bitmap = new WriteableBitmap(width, height, source.DpiX, source.DpiY, PixelFormats.Pbgra32, null);

            // 大きな画像でも追加のメモリが増えないよう、1 行ずつ処理する
            var stride = width * BytesPerPixel;
            var row = new byte[stride];
            for (int y = 0; y < height; y++)
            {
                premultiplied.CopyPixels(new Int32Rect(0, y, width, 1), row, stride, 0);
                BlendRowWithWhite(row);
                bitmap.WritePixels(new Int32Rect(0, y, width, 1), row, stride, 0);
            }

            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>
        /// 乗算済みアルファ (Pbgra32) の画素列を白背景に合成し、不透明にする
        /// </summary>
        /// <param name="row">合成する画素列 (結果で上書きする)</param>
        private static void BlendRowWithWhite(byte[] row)
        {
            for (int i = 0; i < row.Length; i += BytesPerPixel)
            {
                // 色は乗算済みのため、白の寄与 (255 - アルファ) を足すだけでよい
                int white = byte.MaxValue - row[i + 3];
                row[i] = (byte)(row[i] + white);
                row[i + 1] = (byte)(row[i + 1] + white);
                row[i + 2] = (byte)(row[i + 2] + white);
                row[i + 3] = byte.MaxValue;
            }
        }

        /// <summary>
        /// 出力形式に対応するビットマップエンコーダを返す
        /// </summary>
        /// <param name="format">出力形式</param>
        /// <param name="jpegQuality">JPEG 品質 (JPEG 以外の形式では無視する)</param>
        /// <returns>対応するビットマップエンコーダ</returns>
        /// <exception cref="ArgumentOutOfRangeException">未対応の出力形式、または JPEG 品質が範囲外の場合</exception>
        private static BitmapEncoder CreateEncoder(OutputImageFormat format, int jpegQuality)
        {
            switch (format)
            {
                case OutputImageFormat.Png:
                    return new PngBitmapEncoder();
                case OutputImageFormat.Jpeg:
                    if (!JpegQuality.IsValid(jpegQuality))
                    {
                        throw new ArgumentOutOfRangeException(nameof(jpegQuality), jpegQuality, $"JPEG 品質は {JpegQuality.Min}〜{JpegQuality.Max} で指定してください。");
                    }

                    return new JpegBitmapEncoder { QualityLevel = jpegQuality };
                case OutputImageFormat.Bmp:
                    return new BmpBitmapEncoder();
                default:
                    throw new ArgumentOutOfRangeException(nameof(format), format, "未対応の出力形式です。");
            }
        }
    }
}
