# 版面檢查：主視窗在「開啟時的大小」下，所有控制項是否都完整可見。
#
# 背景：MainWindow.xaml 的 Height 是寫死的；之後每加一列設定，下方的「開始轉換」、記錄區、
# 「開啟輸出資料夾」就會被擠出視窗。dotnet test 測不到畫面，所以改動 MainWindow.xaml / App.xaml
# 的版面後請跑這支：
#
#   dotnet build src\EpubVerticalConverter.App
#   pwsh tools\layout-check.ps1                    # 開啟時的大小：全部控制項都要在視窗內，且不需捲動
#   pwsh tools\layout-check.ps1 -Height 650        # 模擬矮螢幕：必須能捲動到下方控制項
#   pwsh tools\layout-check.ps1 -Height 1000,900   # 依序調整：較高的視窗必須有較高的記錄區，最後一個高度下版面仍須完整
#
# 這支腳本塞不了文字進唯讀的記錄區。記錄區「有很多行文字時不可把下方按鈕擠出去」要手動驗：
# 暫時在 MainWindow.xaml 的 Log 加上多行 Text（例如 Text="1&#x0a;2&#x0a;…" 四十行），重建後再跑上面三種。
#
# 結束碼 0 = 通過，1 = 版面有問題，2 = 程式沒開起來。
param(
    [string]$Exe = (Join-Path $PSScriptRoot '..\src\EpubVerticalConverter.App\bin\Debug\net10.0-windows\EpubVerticalConverter.App.exe'),
    [string]$Height = '',        # 空 = 不調整，量測開啟時的大小；"1000,900" 則依序調整
    [string]$Screenshot = '',    # 指定路徑則另存視窗截圖
    [int]$MinLogHeight = 60      # 記錄區至少要這麼高才算可用（約兩行）
)

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type -Namespace LayoutCheck -Name Native -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
'@

# MainWindow.xaml 裡由上到下的控制項（x:Name 即 UI Automation 的 AutomationId）
$ControlIds = 'BtnPreview', 'ChkEpub', 'OutputDirLabel', 'CmbRule', 'RbSerif', 'ChkVertical', 'ChkQuotes', 'BtnConvert', 'Log', 'BtnOpenFolder'
$RootScrollId = 'RootScroll'
$LogId = 'Log'

$SwpNoMoveNoZOrder = 0x0006       # SWP_NOMOVE | SWP_NOZORDER：只改大小
$PwRenderFullContent = 2          # PrintWindow 直接向視窗要畫面，不受其他視窗遮擋

$ExitPass = 0
$ExitLayoutBroken = 1
$ExitAppDidNotStart = 2

function Wait-MainWindowHandle($process) {
    $deadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $deadline -and $process.MainWindowHandle -eq 0) {
        Start-Sleep -Milliseconds 300
        $process.Refresh()
    }
    $process.MainWindowHandle
}

function Find-ById($window, $id) {
    $condition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Get-ControlHeight($window, $id) {
    $element = Find-ById $window $id
    if ($null -eq $element) { return 0 }
    $bounds = $element.Current.BoundingRectangle
    if ($bounds.IsEmpty) { 0 } else { $bounds.Height }
}

function Resize-WindowHeight($handle, $window, $newHeight) {
    $width = [int]$window.Current.BoundingRectangle.Width
    $null = [LayoutCheck.Native]::SetWindowPos($handle, [IntPtr]::Zero, 0, 0, $width, $newHeight, $SwpNoMoveNoZOrder)
    Start-Sleep -Seconds 1   # 等版面重新配置
}

# 回傳沒有完整落在視窗內的控制項 id，並逐一印出位置
function Get-CutOffControls($window) {
    $windowBounds = $window.Current.BoundingRectangle
    foreach ($id in $ControlIds) {
        $element = Find-ById $window $id
        if ($null -eq $element) {
            Write-Host ("{0,-16}: 找不到" -f $id)
            $id
            continue
        }
        $bounds = $element.Current.BoundingRectangle
        $inside = (-not $bounds.IsEmpty) -and $bounds.Height -gt 0 -and
                  $bounds.Top -ge $windowBounds.Top -and $bounds.Bottom -le $windowBounds.Bottom
        Write-Host ("{0,-16}: 上緣 {1,5}  下緣 {2,5}  高 {3,5}  {4}" -f $id, $bounds.Top, $bounds.Bottom, $bounds.Height, $(if ($inside) { '可見' } else { '<-- 被切掉' }))
        if (-not $inside) { $id }
    }
}

function Test-CanScrollVertically($window) {
    $scroller = Find-ById $window $RootScrollId
    if ($null -eq $scroller) { return $false }
    $pattern = $null
    $scroller.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$pattern) -and $pattern.Current.VerticallyScrollable
}

function Save-WindowScreenshot($handle, $window, $path) {
    $bounds = $window.Current.BoundingRectangle
    $bitmap = New-Object System.Drawing.Bitmap([int]$bounds.Width, [int]$bounds.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $deviceContext = $graphics.GetHdc()
        $null = [LayoutCheck.Native]::PrintWindow($handle, $deviceContext, $PwRenderFullContent)
        $graphics.ReleaseHdc($deviceContext)
        $bitmap.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $graphics.Dispose()
        $bitmap.Dispose()
    }
}

# 記錄區的高度要跟著視窗走：調整過的高度中，最高的視窗必須有比最矮的視窗更高的記錄區
function Test-LogFollowsWindow($logHeightAt) {
    if ($logHeightAt.Count -lt 2) { return $true }
    $tallest = ($logHeightAt.Keys | Measure-Object -Maximum).Maximum
    $shortest = ($logHeightAt.Keys | Measure-Object -Minimum).Minimum
    $tallest -eq $shortest -or $logHeightAt[[int]$tallest] -gt $logHeightAt[[int]$shortest]
}

# 判定規則。$forcedShort：視窗是被迫變矮的（手動縮小，或被螢幕高度限制），此時只要求捲得到
function Get-Verdict($cutOff, $canScroll, $forcedShort, $logHeight, $logFollowsWindow) {
    $names = $cutOff -join '、'
    if ($cutOff.Count -gt 0 -and -not $canScroll) { return $ExitLayoutBroken, "$names 被切掉，而且無法捲動到達" }
    if ($cutOff.Count -gt 0 -and $forcedShort) { return $ExitPass, "視窗較矮，$names 在可視範圍外，但可捲動到達" }
    if ($cutOff.Count -gt 0) { return $ExitLayoutBroken, "視窗高度足夠卻仍有 $names 被擠出可視範圍（要捲動才看得到）" }
    if ($logHeight -lt $MinLogHeight) { return $ExitLayoutBroken, "記錄區只有 $logHeight 高（需 >= $MinLogHeight）" }
    if ($canScroll -and -not $forcedShort) { return $ExitLayoutBroken, '全部控制項可見，但內容仍超出視窗（出現捲軸）' }
    if (-not $logFollowsWindow) { return $ExitLayoutBroken, '視窗拉高後記錄區沒有跟著變高' }
    return $ExitPass, "全部控制項都在視窗內，記錄區高 $logHeight"
}

if (-not (Test-Path $Exe)) { "找不到執行檔（先 dotnet build）：$Exe"; exit $ExitAppDidNotStart }

# 關閉視窗時程式會寫設定檔：導到暫存資料夾，不動到使用者真正的 settings.json
$settingsDir = Join-Path ([System.IO.Path]::GetTempPath()) "epubvc-layout-check-$([guid]::NewGuid())"
$env:EPUBVC_SETTINGS_PATH = Join-Path $settingsDir 'settings.json'
$process = Start-Process -FilePath $Exe -PassThru
try {
    $handle = Wait-MainWindowHandle $process
    if ($handle -eq 0) { '主視窗沒有出現'; exit $ExitAppDidNotStart }
    Start-Sleep -Seconds 2   # 等第一次版面配置完成

    $window = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
    $openedHeight = $window.Current.BoundingRectangle.Height
    $workAreaHeight = [System.Windows.Forms.Screen]::FromHandle($handle).WorkingArea.Height

    $logHeightAt = @{}   # 每次調整後的記錄區高度，用來確認記錄區跟著視窗長高、縮回
    foreach ($requested in @($Height -split '[,\s]+' | Where-Object { $_ } | ForEach-Object { [int]$_ })) {
        Resize-WindowHeight $handle $window $requested
        $logHeightAt[$requested] = Get-ControlHeight $window $LogId
        "調整為 {0,5}     : 記錄區高 {1}" -f $requested, $logHeightAt[$requested]
    }

    $currentHeight = $window.Current.BoundingRectangle.Height
    $cappedToScreen = $openedHeight -ge $workAreaHeight
    $forcedShort = $cappedToScreen -or $currentHeight -lt $openedHeight
    "視窗            : 高 {0}（開啟時 {1}；螢幕工作區高 {2}）" -f $currentHeight, $openedHeight, $workAreaHeight

    $cutOff = @(Get-CutOffControls $window)
    $canScroll = Test-CanScrollVertically $window
    "整頁捲動        : {0}" -f $(if ($canScroll) { '可垂直捲動' } else { '不需捲動（或沒有捲動容器）' })

    if ($Screenshot) {
        Save-WindowScreenshot $handle $window $Screenshot
        "截圖            : $Screenshot"
    }

    $exitCode, $message = Get-Verdict $cutOff $canScroll $forcedShort (Get-ControlHeight $window $LogId) (Test-LogFollowsWindow $logHeightAt)
    "判定            : {0} - {1}" -f $(if ($exitCode -eq $ExitPass) { '通過' } else { '失敗' }), $message
    exit $exitCode
}
finally {
    if (-not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(5000)) { $process.Kill() }
    }
    Remove-Item $settingsDir -Recurse -Force -ErrorAction SilentlyContinue
}
