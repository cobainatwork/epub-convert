# 主視窗截圖：開啟主視窗、截下整個視窗、強制結束。用來親眼確認版面或文字改動。
#
#   dotnet build src\EpubVerticalConverter.App
#   pwsh tools\screenshot.ps1 -Out <png 路徑>
#   pwsh tools\screenshot.ps1 -Out <png 路徑> -Settings <json 路徑>   # 用指定的設定開啟，例如測「上次只勾 MOBI」
#   pwsh tools\screenshot.ps1 -Out <png 路徑> -Exe <另一份 exe>        # 例如拿掉 kindlegen.exe 的副本，看 MOBI 停用的樣子
#
# 設定檔一律導到暫存位置（環境變數 EPUBVC_SETTINGS_PATH），不會讀寫使用者真正的 settings.json。
# 只截得到主視窗；章節預覽等對話框要先選 TXT 才開得起來，這支腳本做不到。
param(
  [Parameter(Mandatory)][string]$Out,
  [string]$Exe = (Join-Path $PSScriptRoot '..\src\EpubVerticalConverter.App\bin\Debug\net10.0-windows\EpubVerticalConverter.App.exe'),
  [string]$Settings = (Join-Path ([IO.Path]::GetTempPath()) "epubvc-shot-$PID\settings.json")
)
Add-Type -AssemblyName System.Drawing
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class ShotWin {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint f);
  public struct RECT { public int L, T, R, B; }
}
"@
if (-not (Test-Path $Exe)) { Write-Error "找不到 $Exe，先 dotnet build"; exit 2 }
$env:EPUBVC_SETTINGS_PATH = $Settings
$p = Start-Process $Exe -PassThru
for ($i = 0; $i -lt 40 -and $p.MainWindowHandle -eq 0; $i++) { Start-Sleep -Milliseconds 250; $p.Refresh() }
if ($p.MainWindowHandle -eq 0) { Stop-Process -Id $p.Id -Force; Write-Error '主視窗沒有開起來'; exit 2 }
Start-Sleep -Seconds 2   # 等版面與字型算繪完成
$h = $p.MainWindowHandle
$r = New-Object ShotWin+RECT; [ShotWin]::GetWindowRect($h, [ref]$r) | Out-Null
$bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc(); [ShotWin]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc)
$bmp.Save($Out); $g.Dispose(); $bmp.Dispose()
Stop-Process -Id $p.Id -Force   # 強制結束：不觸發關閉時的存檔
"已截圖：$Out（$($r.R - $r.L)x$($r.B - $r.T)）"
