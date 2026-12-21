## Agent skills

### Issue tracker

Issue 放在 GitHub Issues（`cobainatwork/epub-convert`），一律用 `gh` CLI 操作。See `docs/agents/issue-tracker.md`.

### Triage labels

沿用五個預設標籤：`needs-triage`、`needs-info`、`ready-for-agent`、`ready-for-human`、`wontfix`。See `docs/agents/triage-labels.md`.

### Domain docs

single-context：repo 根目錄一份 `GLOSSARY.md`，決策紀錄放 `docs/adr/`。See `docs/agents/domain.md`.

## 畫面版面檢查

`dotnet test` 測不到 WPF 畫面。改動 `MainWindow.xaml` 或 `App.xaml` 的版面（加一列設定、改高度或間距）後，先 `dotnet build src\EpubVerticalConverter.App`，再執行：

- `pwsh tools\layout-check.ps1`：開啟時的大小下，所有控制項都要完整可見，且不需捲動。
- `pwsh tools\layout-check.ps1 -Height 650`：模擬矮螢幕，下方控制項必須能捲動到達。
- `pwsh tools\layout-check.ps1 -Height 1000,900`：較高的視窗必須有較高的記錄區，縮回後版面仍須完整。

記錄區塞滿文字時不可把下方按鈕擠出視窗：腳本塞不了文字進記錄區，這項由 agent 自己驗（暫時改 XAML 後重跑上面三種），做法寫在腳本開頭的註解。使用者不寫程式，不交給他。

要親眼看畫面（文字、按鈕、停用狀態），用 `pwsh tools\screenshot.ps1 -Out <png>` 截主視窗，用法寫在腳本開頭。兩支腳本都把設定檔導到暫存位置，不會寫到使用者真正的 settings.json。
