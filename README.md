# 簡轉繁直排（epub-convert）

把 **EPUB 或 TXT**（簡體、繁體都可以）轉成**繁體（台灣正體）直排** EPUB，並可另輸出 Kindle 用的 MOBI。提供 WPF 桌面介面，支援拖曳上傳、宋/黑字型選擇，以及「直排／橫排」切換。

## 功能

- **簡轉繁（台灣正體）**：以 OpenCC 轉換，預設 `s2twp_jieba`（含慣用詞，软件→軟體）。**UI 可切換規則**：台灣正體含慣用詞（jieba）／台灣正體含慣用詞／台灣正體僅字形／一般繁體／香港繁體／不轉換（已是繁體，不改字形，標點與直排照常）。轉換範圍涵蓋內文、目錄（NCX / EPUB3 nav）、OPF metadata（書名／作者／出版者、`file-as`）、原書 CSS 內中文，並把語言碼設為 `zh-TW`。
- **自動判斷原文簡繁**：轉換前從書的前、中、後段取樣判斷；原文已是繁體時整本不做簡轉繁（標點與直排照常），記錄區會寫「原文判斷為繁體」，避免把繁體書裡的「機械系」這類詞改壞。選了「不轉換」時不判斷。
- **直排排版**：`writing-mode: vertical-rl`、右翻頁（`page-progression-direction="rtl"`）、Kindle `primary-writing-mode`、`text-orientation: mixed`。
- **直排標點與英數字**（主視窗「排版」各項可個別關閉）：
  - 標點轉全形：半形標點依上下文轉全形（`3.14`、`12:30` 等數字情境不轉）；有中文鄰居時 `...` 轉 `……`、`~` 轉 `～`。
  - 數字縱中橫：中文旁 2–4 位數字橫排成一格（`text-combine-upright`），緊鄰其他半形字元時不做（`12:30`、`iPhone15`）。
  - 英數字直立：中文旁的 1 位或 5 位以上數字、單一字母與 2–3 個字母的大寫縮寫轉全形，直排時直立（「第１章」「ＮＢＡ球員」）；一般英文單字維持側躺。
  - 引號正規化：彎引號轉直角引號「」『』；同一段裡的直引號 `"`、`'` 兩兩配對成「」『』，英文撇號（`don't`）不受影響。
- **字型嵌入**：內建思源宋體／黑體，逐書子集化嵌入（保留 `vert`/`vrt2`/`vmtx` 直排字形）。**字型為 TrueType（glyf）輪廓**，Kindle 才能算繪內嵌字型（見「已知限制」）。
- **直排可選**：不勾「直排」即輸出橫排（跳過直排 CSS／方向／字型嵌入／縱中橫／英數字直立），簡轉繁仍照常。
- **記住選項**：輸出格式、規則、字型、排版各項與輸出資料夾，下次開啟自動還原。
- **輸出**：直排 EPUB（純 .NET 產生）＋ 直排 MOBI（經 kindlegen.exe）。
- **TXT 來源**：TXT 也可放進佇列，與 EPUB 混在同一批，所有選項同樣適用。
  - 自動判斷編碼：UTF-8、UTF-16（有無 BOM 皆可）、GB18030、Big5。
  - 依「第 X 章／回／節／卷／部／集」、`Chapter N`、序章、楔子、後記等標題切章。章節的上下層級依書中結構判斷（例如每卷底下有好幾章，卷就是上層），不看單位名稱，不限兩層；目錄依層級巢狀，每個上層章節有一頁扉頁。依全書的縮排、空行、寫法與編號連續性判斷，內文中的「這是開天闢地的第一回」這類句子不會被切成章；判斷不確定的行當成內文，列為「疑似標題」。找不到任何章節標題時，每約 10,000 字分一段。
  - 書名取自檔名的《》（沒有則用整個檔名），作者取自檔名或書中的「作者：」行。第一個章節標題前的文字放進「簡介」頁。
  - TXT 旁有同名的 JPEG／PNG 時當封面，沒有則產生書名頁。
  - 「預覽章節」：在佇列中選一個 TXT，開啟「章節預覽與編修」視窗。
    - 依卷（或每 100 章）分組瀏覽，可搜尋標題或章號，下方顯示內文開頭。
    - 標出內容過短（門檻可調，預設 500 字）與編號重複的章節，以及疑似標題。
    - 可改標題、刪除章節（內容併入前一章，不會遺失文字）、調整各單位的層級；每筆都可個別還原或全部還原。
    - 編修存在 TXT 旁的「<檔名>.chapters.json」，之後預覽與轉換自動套用；不想套用時在預覽中按「全部還原」。
  - 規格見 `docs/superpowers/specs/2026-12-20-txt-to-epub-design.md` 與 `2026-12-20-chapter-editing-design.md`。
- **批次處理**：可一次選取／拖入多個 EPUB 或 TXT（累加成佇列、可清除），逐檔轉換；單檔失敗不中斷其餘。同一批有兩本輸出檔名相同時（例如 `a.txt` 與 `a.epub`），後轉的那本改存為 `a (2).vertical.epub`，記錄區會說明；與上次轉換留下的舊檔同名時直接覆寫。
- **輸出目錄**：可指定統一輸出資料夾；預設為各來源檔同目錄。
- **日誌**：每次轉換寫入執行目錄 `logs\convert-<時間>.log`（含每檔進度與成敗摘要）。

## 需求

- Windows、x64
- 建置：.NET 10 SDK
- 執行（框架相依發佈或 `dotnet run`）：**.NET Desktop Runtime 10（x64）** — `windowsdesktop-runtime-10.0.x-win-x64.exe`（WPF 需 `Microsoft.WindowsDesktop.App`；非 ASP.NET Core Runtime、非 SDK）。自含發佈則免裝。
- **kindlegen.exe**：輸出 MOBI 才需要，放在 exe 同層。**本專案不隨附 kindlegen.exe（授權因素）**，請自備；Amazon 已停止單獨下載，需自行取得下述版本（例如手邊其他電子書工具附帶的同版本檔案），並以 SHA-256 確認。程式只執行它認得的版本：**Amazon kindlegen (Windows) V2.9 build 1029-0897292**，SHA-256 為 `a5dd234180344a3241503252fd2b7752b5d7697d12c1c4cbd2cb4beb6cf3aa07`（出處見 `docs/kindlegen-provenance.md`）。勾了 MOBI 卻找不到它，或檔案的 SHA-256 不符（其他版本、被改過的檔案，Kindle Previewer 3 內附的版本也可能不符）時，程式不會執行它：開啟時 MOBI 就是停用並寫明原因（滑鼠移上去看完整說明），轉換時若中途才不能用，會在記錄區提示並改為只輸出 EPUB。

## 建置與執行

```powershell
# 還原並建置
dotnet build

# 直接執行（會自動建置）
dotnet run --project src\EpubVerticalConverter.App

# 發佈（框架相依，目標機需先裝 .NET Desktop Runtime 10 x64；約 80 MB）
dotnet publish src\EpubVerticalConverter.App -c Release -r win-x64 --self-contained false -o publish
# 產物：publish\EpubVerticalConverter.App.exe（連同資產，不含 .NET 執行階段）

# 若要免安裝 .NET 的自含版（約 210 MB），改用：
# dotnet publish src\EpubVerticalConverter.App -c Release -r win-x64 --self-contained true -o publish
```

## 使用

1. 啟動 App，把一個或多個 `.epub`、`.txt` 拖入視窗或按「選擇檔案…」（可多選，簡體、繁體都可以）。
2. 勾選輸出格式（EPUB／MOBI）、規則、字型（宋／黑）、直排與「排版」各項；上次的選擇會自動還原。
3. 按「開始轉換」。預設輸出到各自來源同目錄（`<原名>.vertical.epub` 或 `.horizontal.epub`、`.mobi`；簡體檔名依所選規則轉成繁體），也可在「存到」選一個統一的資料夾。
4. 進度與成敗摘要同時寫入執行目錄 `logs\convert-<時間>.log`。

## 已知限制

- **Kindle 內嵌字型**：Kindle 不可靠支援 CFF/PostScript 輪廓字型，故本專案改用 TrueType（glyf）。即便如此，Kindle／Kindle Previewer 的字型選單須設為「**出版商字體（Publisher Font）**」，否則裝置字型會覆蓋內嵌字型。
- **kindlegen v2.9** 對超大圖片會降採樣並以 JPEG 重壓縮（MOBI）；EPUB 輸出不受影響。
- 直排的實際呈現依閱讀器而異，建議以 Thorium（EPUB）與 Kindle Previewer 3（MOBI）驗證。

## 專案結構

```
src\
  EpubVerticalConverter.Core\   類別庫：Epub 解析/打包、簡繁轉換、標點正規化、字型子集化、直排 CSS、MOBI、管線
  EpubVerticalConverter.App\    WPF UI
  EpubVerticalConverter.Tests\  xUnit 測試
assets\
  fonts\        思源宋體/黑體（TrueType，SIL OFL）
  hb-subset\    HarfBuzz hb-subset.exe 與依賴 DLL
opencc-data\    OpenCC x64 DLL、設定檔、字典
docs\superpowers\  設計與實作計畫文件
```

## 開發

```powershell
dotnet test
```

## 第三方資產與授權

- **思源宋體 / 黑體（Noto Serif/Sans CJK TC）**：SIL Open Font License 1.1。（隨附前已由 OTF 轉為 TTF。）
- **OpenCC 1.4.2**：Apache License 2.0。
- **HarfBuzz（hb-subset）**：Old MIT License；隨附之 GLib DLL 為 LGPL。
- **kindlegen.exe**：Amazon 專有，未隨附，使用者自備。只接受 V2.9 build 1029-0897292（見上方「需求」與 `docs/kindlegen-provenance.md`）。

本專案程式碼以 MIT 釋出（如另有 LICENSE 檔以其為準）。
