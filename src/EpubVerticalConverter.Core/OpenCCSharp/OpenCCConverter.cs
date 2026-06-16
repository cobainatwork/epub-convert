using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenCCSharp
{
    /// <summary>
    /// OpenCC 簡繁轉換的 P/Invoke 綁定（對應自建的 OpenCC 1.3.1 opencc.dll，x64）。
    /// 典型用法：
    ///     var occ = new OpenCCConverter();
    ///     occ.Open("s2twp.json");           // 解析為「應用程式目錄\s2twp.json」
    ///     occ.Convert("简体文字", out var t);
    ///     // ... 同一實例可重複轉換（jieba 大字典只載入一次）...
    ///     occ.Close();
    /// 注意：opencc.dll 為 64 位元，呼叫端必須以 x64 執行（PlatformTarget=x64）。
    /// </summary>
    public class OpenCCConverter
    {
        // 標識一個 opencc 實例的指標
        private IntPtr ptrOpencc = IntPtr.Zero;

        // 寬字元 API（OpenCC 1.3.x MSVC 版提供），可正確處理含非 ASCII 字元的設定檔路徑
        [DllImport("opencc", CharSet = CharSet.Unicode)]
        private static extern IntPtr opencc_open_w([MarshalAs(UnmanagedType.LPWStr)] string configFileName);

        [DllImport("opencc")]
        private static extern int opencc_close(IntPtr opencc);

        [DllImport("opencc")]
        private static extern IntPtr opencc_convert_utf8(IntPtr opencc, IntPtr input, Int64 length);

        [DllImport("opencc")]
        private static extern void opencc_convert_utf8_free(IntPtr str);

        [DllImport("opencc")]
        private static extern IntPtr opencc_error();

        /// <summary>
        /// 開啟 OpenCC。configFileName 可為相對檔名（例如 "s2twp.json"），會解析為應用程式目錄下的絕對路徑；
        /// OpenCC 再以該設定檔所在目錄解析其引用的 .ocd2 與 jieba_dict 等相對資源。
        /// </summary>
        /// <returns>是否成功開啟。失敗時以 Error() 取得錯誤訊息。</returns>
        public bool Open(string configFileName)
        {
            // 防護：路徑為空時不嘗試開啟
            if (string.IsNullOrEmpty(configFileName))
            {
                ptrOpencc = IntPtr.Zero;
                return false;
            }

            // 相對檔名解析為應用程式目錄下的絕對路徑，避免受行程工作目錄影響
            if (!Path.IsPathRooted(configFileName))
                configFileName = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, configFileName);

            ptrOpencc = opencc_open_w(configFileName);
            return IsOpen();
        }

        /// <summary>是否已成功開啟（OpenCC 失敗時回傳 (void*)-1）。</summary>
        public bool IsOpen() => ptrOpencc != IntPtr.Zero && ptrOpencc != IntPtr.Zero - 1;

        /// <summary>關閉並釋放實例。回傳 0 表示成功。</summary>
        public int Close() => opencc_close(ptrOpencc);

        /// <summary>
        /// 進行 UTF-8 字串轉換。
        /// </summary>
        /// <param name="input">待轉換字串</param>
        /// <param name="output">轉換結果</param>
        /// <returns>是否成功。失敗時以 Error() 取得錯誤訊息。</returns>
        public bool Convert(string input, out string output)
        {
            byte[] utf8Bytes = Encoding.UTF8.GetBytes(input);
            IntPtr pStrInput = Marshal.AllocHGlobal(utf8Bytes.Length + 1);
            IntPtr pStrConverted;
            try
            {
                Marshal.Copy(utf8Bytes, 0, pStrInput, utf8Bytes.Length);
                Marshal.WriteByte(pStrInput + utf8Bytes.Length, 0); // 手動補上結尾 '\0'
                pStrConverted = opencc_convert_utf8(ptrOpencc, pStrInput, utf8Bytes.Length);
            }
            finally
            {
                Marshal.FreeHGlobal(pStrInput);
            }

            if (pStrConverted == IntPtr.Zero)
            {
                output = "";
                return false;
            }

            output = PtrToStringUtf8(pStrConverted);
            opencc_convert_utf8_free(pStrConverted);
            return true;
        }

        /// <summary>取得最後一個錯誤訊息（此函式非執行緒安全）。</summary>
        public string Error() => Marshal.PtrToStringAnsi(opencc_error()) ?? string.Empty;

        // 跨框架的 UTF-8 指標轉字串（不依賴 Marshal.PtrToStringUTF8，net472 亦可用）
        private static string PtrToStringUtf8(IntPtr ptr)
        {
            int length = 0;
            while (Marshal.ReadByte(ptr, length) != 0) length++;
            byte[] bytes = new byte[length];
            Marshal.Copy(ptr, bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }
    }
}
