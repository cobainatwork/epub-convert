# 直排 EPUB/MOBI 轉換器 — 設計文件

- 日期：2026-06-15
- 狀態：設計待使用者最終審閱
- 專案路徑：`D:\pro\epub-convert`

## 1. 目標與範圍

### 1.1 目標

把簡體 EPUB 轉成**繁體（台灣正體）直排**的 EPUB，並可另外輸出 Kindle 用的直排 MOBI。提供桌面 UI，支援拖曳/瀏覽上傳來源、選擇輸出格式與內嵌字型。

### 1.2 納入範圍

- 單檔轉換：簡體 EPUB → 繁體直排 EPUB
- 直排 EPUB → 直排 MOBI（經 kindlegen.exe）
- 簡轉繁：OpenCC `s2twp_jieba`（台灣正體＋慣用詞＋jieba 分詞）
- 直排排版正規化：標點、數字、英文分軸處理
- 字型：內建思源宋體與思源黑體，使用者二選一，逐書子集化嵌入
- 零外部安裝：kindlegen.exe 與字型隨應用程式

### 1.3 不納入範圍（YAGNI）

- 批次/資料夾轉換
- EPUB 內容編輯器
- 橫排輸出選項
- 雲端/網路功能
- 內建 EPUBCheck（外部 jar，違反零安裝原則，列為人工選用）

## 2. 既有資產與前置事實

- `OpenCCConverter.cs`：OpenCC 1.3.1 的 C# P/Invoke 綁定（namespace `OpenCCSharp`），已可用。
- `opencc-data\`：x64 原生 DLL、設定檔、字典（含 `s2twp_jieba.json` 與 `jieba_dict\`），已備齊。
- `kindlegen.exe`：KindleGen v2.9（最後版本），已置於專案根目錄，實測可執行、接受 `.epub` 輸入。
- `assets\fonts\`：思源宋體 `NotoSerifCJKtc-Regular.otf`（24.5 MB）、思源黑體 `NotoSansCJKtc-Regular.otf`（16.4 MB），已下載並驗證含完整直排表（SIL OFL，可免費嵌入）。
- `assets\hb-subset\`：`hb-subset.exe`（HarfBuzz 14.2.1）+ 7 個依賴 DLL（約 6 MB），已下載並實測可子集化、保留直排表。
- **git**：已 `git init`，初始 commit 已建立。
- **平台限制**：opencc.dll 為 x64，專案必須 `PlatformTarget=x64`。

## 3. 系統架構

### 3.1 技術堆疊

- C# WPF 桌面應用（.NET，x64）
- NuGet：`AngleSharp`（XHTML 解析）
- 既有 OpenCC kit（P/Invoke）
- 隨附外部執行檔（皆子行程呼叫，零安裝）：
  - `kindlegen.exe`（KindleGen v2.9，MOBI 輸出）
  - `hb-subset.exe`（HarfBuzz 14.2.1 官方 Windows 二進位，字型子集化；HarfBuzzSharp 受管 API 不提供 subset，故改用 CLI）

### 3.2 處理管線（資料流）

```
來源簡體 EPUB
  → EpubPackage.Load：解壓、解析 container.xml → OPF（manifest/spine/metadata）
  → 逐一處理每個 XHTML 內文檔：
        AngleSharp 解析 DOM
        → TextConverter：只轉文字節點（OpenCC s2twp_jieba），跳過 script/style
        → PunctuationNormalizer：標點轉全形（上下文感知）、數字包 tcy span
        → 序列化回 DOM
  → 蒐集全書使用到的字碼（codepoints）
  → FontSubsetter：呼叫 hb-subset.exe 子集化所選字型（--layout-features=* 保留 vert/vrt2/vmtx/VORG）→ 嵌入
  → VerticalCssInjector：注入 vertical.css（覆蓋層）+ 改 OPF（spine rtl、primary-writing-mode）
  → EpubPackage.Save：重新打包為直排 EPUB（mimetype 不壓縮置首）
  → （若勾選 MOBI）MobiExporter：呼叫 kindlegen.exe → 直排 MOBI
```

### 3.3 模組分解

每個模組單一職責、以明確介面溝通、可獨立測試。

| 模組 | 職責 | 對外介面 | 相依 |
|---|---|---|---|
| `OpenCCConverter`（既有） | 簡→繁字元轉換 | `Open/Convert/Close` | opencc.dll |
| `EpubPackage` | 解壓、解析 OPF、列舉內文/CSS/字型、重新打包 | `Load/Save/ContentDocuments/Opf/AddResource` | System.IO.Compression |
| `TextConverter` | 走訪 XHTML 文字節點並轉換，跳過 script/style | `ConvertDocument(dom)` | AngleSharp, OpenCC |
| `PunctuationNormalizer` | 標點轉全形（上下文感知）、數字包 tcy span | `Normalize(dom)` | AngleSharp |
| `FontSubsetter` | 子集化字型、保留直排表、嵌入、產生 @font-face | `SubsetAndEmbed(codepoints, font) -> href` | hb-subset.exe |
| `VerticalCssInjector` | 產生並注入 vertical.css、改 OPF spine 與 metadata | `Apply(package, options)` | — |
| `MobiExporter` | 子行程呼叫 kindlegen.exe | `Convert(epubPath, kindlegenPath) -> mobiPath` | kindlegen.exe |
| `ConversionPipeline` | 串接上述、回報進度與錯誤 | `Run(input, options, IProgress) -> Result` | 以上各模組 |
| `MainWindow`（WPF） | 拖曳/瀏覽、格式與字型選擇、進度、開啟結果 | — | ConversionPipeline |

## 4. 直排排版規格

### 4.1 直排 CSS（覆蓋層）

產生於 OPF 同層（即 `vertical.css`，與 OPF 及 `embedded.otf` 同目錄），注入為每個 XHTML head 的**最後一個** `<link>`（相對路徑，如 `../vertical.css`），確保等優先序時勝出：

```css
html {
  -epub-writing-mode: vertical-rl;
  -webkit-writing-mode: vertical-rl;
  writing-mode: vertical-rl !important;
  -webkit-text-orientation: mixed;
  text-orientation: mixed;
  line-height: 1.7 !important;   /* 解決沿用橫排數值造成的直行過寬 */
  font-family: "EmbeddedTC", serif;
}
.tcy {                            /* 縱中橫：連續數字橫向並排成一字寬 */
  -webkit-text-combine: horizontal;
  -epub-text-combine: horizontal;
  text-combine-upright: all;
}
img, svg {                        /* 直排下約束圖片尺寸，避免沿 block 軸溢出破版 */
  max-block-size: 100%;
  max-inline-size: 100%;
  height: auto;
}
@font-face {
  font-family: "EmbeddedTC";
  src: url("embedded.otf");   /* 與 vertical.css 同層 */
}
```

### 4.2 OPF 修改

- `<spine page-progression-direction="rtl">`：右翻頁。
- EPUB3 metadata：`<meta property="primary-writing-mode">vertical-rl</meta>`。
- Kindle/KindleGen 相容：`<meta name="primary-writing-mode" content="vertical-rl"/>`。
- manifest 新增 vertical.css 與子集字型項目。

### 4.3 半形字元方向政策（核心深坑）

依 Unicode Vertical_Orientation（UAX #50），`text-orientation: mixed` 下：全形/CJK 直立（U）、半形拉丁/數字/標點旋轉躺下（R）。故依字元類型分軸處理：

| 字元類型 | 做法 | 機制 |
|---|---|---|
| 半形**標點** | 轉全形（上下文感知） | 全形 Vertical_Orientation=U，任何 CJK 算繪引擎皆直立，相容性最強（含舊 Kindle） |
| **數字** | 縱中橫 tcy（2 至 4 位） | `text-combine-upright: all`，橫向並排成一格 |
| 英文**字母/單字** | 維持 mixed 旋轉 | CJK 直排標準慣例，保留可讀與可搜尋，不全形化 |

### 4.4 標點轉全形的上下文感知規則（避免誤傷）

半形標點僅在下列條件**才**轉全形，否則維持半形（隨所在 Latin/數字 run 旋轉，屬正常）：

- 條件：該標點至少一側鄰接 CJK 字元。
- 數字守則：`.` `,` `:` 若兩側皆為數字（小數 `3.14`、千分位 `1,000`、時間 `12:30`）則**不轉**。
- 英文守則：標點若處於純拉丁 token 內（如 `Mr.`、`http://`）則**不轉**。

對應半形→全形映射（在條件成立時套用）：
`!`→`！`、`?`→`？`、`,`→`，`、`:`→`：`、`;`→`；`、`(`→`（`、`)`→`）`、`.`→`。`。

### 4.5 引號正規化

- `“`→`「`、`”`→`」`、`‘`→`『`、`’`→`』`。
- 邊界情況：`’` 在英文中為省略符（apostrophe）。規則：僅在 CJK 上下文或成對出現時轉；夾在拉丁字母間（如 `don't`）不動。屬刻意取捨，殘餘風險記錄在案。

### 4.6 縱中橫包裹規則

- 連續 2 至 4 位半形數字以 `<span class="tcy">` 包裹（年份、頁碼橫向並排成一格）。
- 5 位以上不包（過長橫排反而破版），維持 mixed 旋轉。
- 單一數字維持 mixed 旋轉（不另包 tcy）。

### 4.7 字型與直排字形的協作

- 內容層：標點轉全形使 Vertical_Orientation=U（直立定位）。
- 字型層：CJK 字型的 `vert`/`vrt2` OpenType 特性提供括號、引號等的正確直排字形與標點位置。
- 兩層協作才完整，故 FontSubsetter 必須保留 `vert`/`vrt2`/`vmtx`/`VORG`。

### 4.8 圖片與非文字資源

- `EpubPackage` 重新打包時，圖片（jpg/png/gif/svg）、既有內嵌字型等**非文字資源逐位元組複製**，不經任何處理，EPUB 輸出全保真。
- MOBI 輸出由 kindlegen.exe 將圖片打包進 KF8；KF8/MOBI 容器支援 JPEG/GIF/PNG/BMP（依 MOBI 格式，圖片以獨立區塊存放、不受文字 4096 byte 限制）。
- 直排下圖片以第 4.1 節的 `img, svg` 約束規則防止溢出破版。

## 5. 字型子集化策略

1. **執行期逐書子集**：先掃全書字碼，只嵌入該書用到的字，體積最小、不缺字。
2. **代價**：因逐書子集，App 必須隨附完整來源字型（思源宋體＋思源黑體，各約 16 MB）作為子集化來源，安裝包約增加 30 至 40 MB。
3. **工具**：隨附 `hb-subset.exe`（HarfBuzz 14.2.1 官方 Windows 二進位 + 7 個依賴 DLL，約 6 MB），以子行程呼叫。命令形如 `hb-subset.exe <font> --text-file=<chars> --layout-features=* --output-file=<out>`。已實測：思源宋體 24.5 MB 子集化至約 19 KB（少量字），輸出保留 `VORG/vert/vrt2/vmtx/vhea`。
4. **正確性保證**：`--layout-features=*` 保留所有版面特性與直排表；單元測試斷言輸出字型含 `vert`/`vmtx`/`VORG`，避免標點躺下。

## 6. UI 設計（WPF 單一視窗）

- 來源區：大面積拖曳區 + 「瀏覽」按鈕，接受單一 `.epub`。
- 輸出格式：核取方塊 EPUB / MOBI（可複選）。
- 字型選擇：宋體 / 黑體（單選）。
- 直排選項（預設全開，對應第 4 節政策）：標點轉全形、數字縱中橫、引號正規化。
- 動作：轉換按鈕、進度列、結果區（成功訊息＋「開啟輸出資料夾」）。
- 錯誤呈現：Status / Root Cause / Suggested Fix 三段式。

## 7. 錯誤處理（fail-fast）

| 情境 | 處理 |
|---|---|
| 非法 EPUB（無 container.xml/OPF） | 中止並說明檔案結構問題 |
| OpenCC 開啟失敗 | 提示檢查 x64 與 DLL/字典同層 |
| 字型來源缺失 | 報錯並指出缺哪個字型檔 |
| 字型子集化失敗 | 報錯（不靜默嵌入完整字型造成體積暴增） |
| kindlegen 找不到 | 顯示路徑提示，允許手動指定 |
| kindlegen 非零結束 | 顯示其 stderr 內容 |

## 8. 測試策略

### 8.1 單元測試

- `TextConverter`：輸入含標籤/屬性/實體的 XHTML，斷言只有文字被轉換、標籤結構不變。
- `PunctuationNormalizer`：
  - 標點轉全形上下文規則（CJK 鄰接才轉；`3.14`/`12:30`/`Mr.` 不轉）。
  - 引號配對與巢狀。
  - tcy 包裹（2 至 4 位包、5 位以上與單一數字不包）。
- `FontSubsetter`：輸出字型含 `vert`/`vmtx`/`VORG` 表。
- `VerticalCssInjector`：OPF 正確加上 spine rtl 與 primary-writing-mode、manifest 含新資源。

### 8.2 整合測試

- 小型簡體 EPUB 樣本跑完整管線 → 驗證輸出 EPUB 含 vertical.css、OPF 設定正確、字型已嵌入子集 → kindlegen 產出 mobi。

### 8.3 人工驗證

- 以直排相容閱讀器與 Kindle Previewer 確認：標點直立、數字縱中橫、英文旋轉、右翻頁、行距正常。

## 9. 已知風險

1. **字型子集保留直排表**：最大技術風險，以單元測試斷言緩解。
2. **標點/引號上下文規則的邊界情況**：混語內容（URL、程式碼、專有名詞）可能仍有零星誤判，採保守規則並記錄殘餘風險。
3. **KindleGen 對嵌入字型與直排的算繪**：以 Kindle Previewer 人工驗證。
4. **舊 Kindle 對 tcy 支援弱**：數字縱中橫在極舊裝置可能退化為旋轉，屬可接受退化。
5. **來源字型體積**：安裝包增大 30 至 40 MB，為「兩種內建＋逐書子集」的必然成本。
6. **KindleGen 圖片有損**：kindlegen.exe v2.9 對超尺寸圖片會降採樣並以 JPEG 重壓縮，MOBI 內圖片可能略降畫質；EPUB 輸出不受影響（原樣保留）。SVG 在 KF8 支援度較差，可能需轉點陣。

## 10. 專案結構（規劃）

為利於測試（WPF 專案難以單元測試），邏輯放在無 UI 相依的 Core 類別庫，App 僅做 UI。

```
epub-convert\
  EpubVerticalConverter.sln
  src\
    EpubVerticalConverter.Core\        ← 類別庫（net8.0，x64）；全部邏輯
      OpenCCSharp\OpenCCConverter.cs    ← 既有，移入
      Epub\EpubPackage.cs
      Convert\TextConverter.cs
      Convert\PunctuationNormalizer.cs
      Fonts\FontSubsetter.cs
      Css\VerticalCssInjector.cs
      Mobi\MobiExporter.cs
      Pipeline\ConversionPipeline.cs
      Options\ConversionOptions.cs
    EpubVerticalConverter.App\          ← WPF（net8.0-windows，x64）；僅 UI
      MainWindow.xaml(.cs)
      App.xaml(.cs)
    EpubVerticalConverter.Tests\        ← xUnit（net8.0，x64）
  assets\
    fonts\  NotoSerifCJKtc-Regular.otf, NotoSansCJKtc-Regular.otf
    hb-subset\  hb-subset.exe + 7 DLL
  kindlegen.exe                         ← 專案根目錄（既有）
  opencc-data\                          ← 既有
```

App 建置時，`assets\fonts`、`assets\hb-subset`、`kindlegen.exe`、`opencc-data` 皆以 `CopyToOutputDirectory=PreserveNewest` 複製到輸出目錄。
