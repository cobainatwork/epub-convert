# kindlegen.exe 的出處與完整性驗證

本專案不隨附 `kindlegen.exe`（Amazon 專有軟體），由使用者自備並放在程式同一個資料夾。
它是已停止維護的第三方執行檔，所以程式在執行前會先計算它的 SHA-256，只執行與下表完全相同的檔案；
不符時不執行，改為只輸出 EPUB 並在記錄區提示（`MobiExporter.UnavailableReason`）。

## 程式認得的版本

| 項目 | 值 |
|---|---|
| 版本字串 | Amazon kindlegen(Windows) V2.9 build 1029-0897292 |
| 檔案大小 | 7,908,160 bytes |
| SHA-256 | `a5dd234180344a3241503252fd2b7752b5d7697d12c1c4cbd2cb4beb6cf3aa07` |
| 數位簽章 | Authenticode 有效，簽署者 Amazon Services LLC（VeriSign Class 3 Code Signing 2010 CA） |

程式中的對應常數：`MobiExporter.KnownKindleGenSha256`。

## 這個雜湊怎麼來的（2026-12-20 查證）

- 取自維護者本機用來開發與測試的 `kindlegen.exe`；版本字串是執行該檔案印出的第一行。這個檔案最早於 2026-06-15 出現在本專案（commit `3c38827`）；更早的取得日期與下載來源沒有留下紀錄。
- Windows 驗證該檔的 Authenticode 簽章為有效，簽署者是 Amazon Services LLC。
- 與本專案 git 歷史中最初納入的那一份（commit `3c38827`）、以及 v1.0.0 至 v1.0.2 發佈壓縮包內的那一份，SHA-256 相同。
- 與公開 npm 套件 `@hakuneko/kindlegen-binaries` 2.9.0 的 `bin/win32/x64/kindlegen.exe` 大小與 SHA-256 相同（由 jsDelivr 的檔案清單比對）。
- 沒有對照到 Amazon 官方來源：官方下載點 `kindlegen.s3.amazonaws.com/kindlegen_win32_v2_9.zip` 於查證當日回應 403。

## 已知限制

- 只認得上表這一個版本。其他版本的 kindlegen（例如 Kindle Previewer 3 內附的）雜湊不同，會被拒絕；本專案沒有取得那些版本來查證。
  要接受新的版本，須先查證其出處，再更新 `MobiExporter.KnownKindleGenSha256` 與本文件。
- 雜湊驗證只保證執行的是這個已知的檔案，不代表 kindlegen 本身沒有弱點：它已停止維護，且會自行解析 EPUB 的內容。
- 驗證與執行之間有極短的時間差；能在這段時間內替換檔案的人，本來就能以同一個使用者身分執行任何程式。
