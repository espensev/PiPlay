#requires -Version 7
<#
.SYNOPSIS
  Manual end-to-end UI smoke for PiPlay: launches the built exe, asserts key UI elements via
  UI Automation, and captures a screenshot for the final deployed smoke.
.DESCRIPTION
  Final deployed-window smoke (spec 22.2). NOT part of `dotnet test` — it needs an
  interactive desktop, the WebView2 runtime, and network. It checks the five named Source controls
  and captures the rendered window from an isolated data root; real playback/audio acceptance
  remains an end-user check. The capture is per-monitor-DPI aware, foregrounds the actual PiPlay
  HWND, and rejects blank/uniform frames instead of reporting a false pass.

  Then it pops a video out, switches to Focused and back, and brings the video back. If that fails
  while YouTube itself does not answer, it reports NOT TESTED instead of a failure. The video is
  muted, except in an elevated shell: WebView2 ignores that switch there, so a few seconds can be heard.
.EXAMPLE
  pwsh -File scripts/Test-UiSmoke.ps1
.EXAMPLE
  pwsh -File scripts/Test-UiSmoke.ps1 -ExePath bin\publish\latest\PiPlay.exe
#>
param(
    [string]$ExePath = "$PSScriptRoot\..\bin\publish\latest\PiPlay.exe",
    [string]$EvidenceDir = "$PSScriptRoot\..\docs\evidence",
    [string]$DataRoot,
    [string]$VideoUrl = 'https://www.youtube.com/watch?v=aqz-KE-bpKQ',
    [int]$ReadyTimeoutSec = 30
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path $ExePath)) {
    throw "PiPlay.exe not found at '$ExePath'. Build a publish first: .\Build-PiPlay.ps1 -Stage Publish -NoVersionBump -NoBuildNumberBump"
}
New-Item -ItemType Directory -Force -Path $EvidenceDir | Out-Null

$ownsDataRoot = [string]::IsNullOrWhiteSpace($DataRoot)
if ($ownsDataRoot) {
    $DataRoot = Join-Path ([IO.Path]::GetTempPath()) ("PiPlayUiSmokeData-" + [Guid]::NewGuid().ToString("N"))
}
New-Item -ItemType Directory -Force -Path $DataRoot | Out-Null
if ($ownsDataRoot) {
    # An idle Popout hides its top bar, and UI Automation does not see what is hidden.
    Set-Content -LiteralPath (Join-Path $DataRoot 'settings.json') '{ "schemaVersion": 5, "theme": { "stripAutoHide": false } }'
}

Add-Type @'
using System;
using System.Runtime.InteropServices;

public static class PiPlayUiSmokeNative
{
    [DllImport("user32.dll")]
    public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);
}
'@

# UI Automation reports physical pixels. CopyFromScreen must run in the same per-monitor-v2
# coordinate space or a window on a scaled secondary monitor can capture an unrelated/black region.
$previousDpiContext = [PiPlayUiSmokeNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

# On the isolated data root, whatever this shell has set. The video is muted if the shell is not elevated.
function Start-PiPlay([string[]]$Arguments) {
    $wanted = @{ PIPLAY_DATA_ROOT = $DataRoot; WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS = '--mute-audio' }
    $previous = @{}
    foreach ($name in $wanted.Keys) {
        $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
        [Environment]::SetEnvironmentVariable($name, $wanted[$name], 'Process')
    }
    try {
        if ($Arguments) { Start-Process -FilePath $ExePath -ArgumentList $Arguments -PassThru }
        else { Start-Process -FilePath $ExePath -PassThru }
    }
    finally {
        foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process') }
    }
}

# The log lines about a page that refused PiPlay's script. PiPlay renames a full log to piplay.log.1 while it
# runs. The current one is read first, so a line that moves in between is still found in the other.
function Get-RefusalLine {
    foreach ($name in 'piplay.log', 'piplay.log.1') {
        $log = Join-Path $DataRoot "logs\$name"
        if (Test-Path -LiteralPath $log) {
            Select-String -LiteralPath $log -SimpleMatch 'could not authorize the current document' | ForEach-Object Line
        }
    }
}

# A data root that is used again still holds what earlier runs logged. Only a new line is about this run.
function Assert-NoNewRefusal([string[]]$Earlier) {
    if (-not (Test-Path -LiteralPath (Join-Path $DataRoot 'logs\piplay.log'))) {
        throw 'PiPlay wrote no log, so a page that refused its script would go unnoticed.'
    }
    $new = @(Get-RefusalLine | Where-Object { $_ -notin $Earlier })
    if ($new) { throw "YouTube's page refused PiPlay's script: $($new[0])" }
}

$proc = $null
try {
    $earlierRefusals = @(Get-RefusalLine)
    $proc = Start-PiPlay

    $deadline = (Get-Date).AddSeconds($ReadyTimeoutSec)
    $root = $null
    while ((Get-Date) -lt $deadline -and -not $root) {
        Start-Sleep -Milliseconds 400
        $root = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst(
            [System.Windows.Automation.TreeScope]::Children,
            (New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)))
    }
    if (-not $root) { throw "PiPlay main window did not appear within $ReadyTimeoutSec s." }

    function Assert-Element([string]$automationId, [string]$label) {
        $cond = New-Object System.Windows.Automation.PropertyCondition(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
        $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
        if (-not $el) { throw "MISSING UI element: $label (AutomationId=$automationId)" }
        Write-Host "OK  $label" -ForegroundColor Green
    }

    # WPF maps x:Name -> AutomationId, so these match the named controls in MainWindow.xaml.
    Assert-Element 'PopOutButton'  'Pop out video button'
    Assert-Element 'UrlBox'        'URL / address box'
    Assert-Element 'CloseButton'   'Close caption button'
    Assert-Element 'ProfilesButton' 'Profiles button'
    Assert-Element 'SettingsButton' 'Settings gear button'

    $windowHandle = [IntPtr]$root.Current.NativeWindowHandle
    if ($windowHandle -eq [IntPtr]::Zero) { throw 'PiPlay main window has no native HWND.' }
    [void][PiPlayUiSmokeNative]::ShowWindow($windowHandle, 9) # SW_RESTORE
    [void][PiPlayUiSmokeNative]::SetForegroundWindow($windowHandle)
    $root.SetFocus()
    Start-Sleep -Milliseconds 750
    $foregroundProcessId = [uint32]0
    [void][PiPlayUiSmokeNative]::GetWindowThreadProcessId(
        [PiPlayUiSmokeNative]::GetForegroundWindow(), [ref]$foregroundProcessId)
    if ($foregroundProcessId -ne [uint32]$proc.Id) {
        throw 'PiPlay main window could not be foregrounded for a trustworthy rendered capture.'
    }

    # Screenshot the window region for the chrome-acceptance review (section 22.2).
    $rect = $root.Current.BoundingRectangle
    if ($rect.Width -lt 1 -or $rect.Height -lt 1) { throw 'PiPlay main window has an empty capture rectangle.' }
    $bmp = New-Object System.Drawing.Bitmap([int]$rect.Width, [int]$rect.Height)
    try {
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.CopyFromScreen([int]$rect.X, [int]$rect.Y, 0, 0, $bmp.Size)
        }
        finally {
            $g.Dispose()
        }

        $colors = [System.Collections.Generic.HashSet[int]]::new()
        $stepX = [Math]::Max(1, [int]($bmp.Width / 24))
        $stepY = [Math]::Max(1, [int]($bmp.Height / 16))
        for ($y = 0; $y -lt $bmp.Height; $y += $stepY) {
            for ($x = 0; $x -lt $bmp.Width; $x += $stepX) {
                [void]$colors.Add($bmp.GetPixel($x, $y).ToArgb() -band 0x00FFFFFF)
            }
        }
        if ($colors.Count -lt 4) {
            throw "Rendered capture is blank or uniform ($($colors.Count) sampled color(s)); refusing a false smoke pass."
        }

        $shot = Join-Path $EvidenceDir ("ui-smoke-{0}.png" -f (Get-Date -Format 'yyyyMMdd-HHmmss'))
        $bmp.Save($shot, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $bmp.Dispose()
    }
    Write-Host "Saved screenshot: $shot" -ForegroundColor Cyan

    $automation = [System.Windows.Automation.AutomationElement]
    $inPiPlay = New-Object System.Windows.Automation.PropertyCondition($automation::ProcessIdProperty, $proc.Id)
    # The page's own elements belong to the browser's processes.
    $inPage = New-Object System.Windows.Automation.NotCondition($inPiPlay)

    function Find-Element([System.Windows.Automation.Condition]$where, [string]$name, [string]$id, [int]$timeoutSec) {
        $what = if ($id) { New-Object System.Windows.Automation.PropertyCondition($automation::AutomationIdProperty, $id) }
        else { New-Object System.Windows.Automation.PropertyCondition($automation::NameProperty, $name) }
        $condition = New-Object System.Windows.Automation.AndCondition($where, $what)
        $until = (Get-Date).AddSeconds($timeoutSec)
        do {
            foreach ($window in $automation::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $inPiPlay)) {
                $element = $window.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $condition)
                if ($element) { return $element }
            }
            if ($proc.HasExited) { throw 'PiPlay is no longer running.' }
            Start-Sleep -Milliseconds 300
        } while ((Get-Date) -lt $until)
    }

    function Invoke-Element($element) {
        $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }

    # Its name says what a press does next: 'Pop out video', or 'Bring video back' while a Popout is open.
    # It is always in sight. The Popout's own top bar is not: idle, it hides.
    function Get-PopOutButton {
        $button = Find-Element $inPiPlay -id 'PopOutButton' -timeoutSec 5
        if (-not $button) { throw 'The main window lost its Pop out button.' }
        $button
    }

    function Test-Popout {
        $handOver = Start-PiPlay $VideoUrl
        try {
            if (-not $handOver.WaitForExit(20000) -or $handOver.ExitCode -ne 0) { throw 'A second launch could not hand its link over.' }
        }
        finally {
            # A launch that cannot hand over stays open behind its message box.
            if (-not $handOver.HasExited) { $handOver.Kill($true); [void]$handOver.WaitForExit(5000) }
        }

        $until = (Get-Date).AddSeconds(60)
        while (($button = Get-PopOutButton).Current.Name -eq 'Pop out video') {
            if ((Get-Date) -ge $until) { throw 'Pop out video did not open a Popout.' }
            # The button is on as soon as the address names a video. Before the page has it, a press gives a message.
            $message = Find-Element $inPiPlay -name 'OK' -timeoutSec 0
            if ($message) { Invoke-Element $message }
            elseif ($button.Current.IsEnabled) { Invoke-Element $button }
            Start-Sleep -Milliseconds 300
        }

        # A Popout that opens in the Focused view has no top bar once the page shows its own buttons.
        $viewSwitch = Find-Element $inPiPlay -id 'PresentationToggle' -timeoutSec 3
        if ($viewSwitch) {
            try {
                $view = $viewSwitch.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
                if ($view.Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $view.Toggle() }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] { $viewSwitch = $null }
        }
        Write-Host 'OK  Pop out video opens the Popout' -ForegroundColor Green

        $back = Find-Element $inPage -name 'Switch to Standard view' -timeoutSec 30
        Assert-NoNewRefusal $earlierRefusals
        if (-not $back -and -not $viewSwitch) { throw 'The Popout hid its top bar before its view could be switched. Run this without -DataRoot.' }
        if (-not $back) { throw 'The Focused view did not show its buttons.' }
        Write-Host 'OK  Focused view shows its buttons' -ForegroundColor Green

        Invoke-Element $back
        if (-not (Find-Element $inPiPlay -name 'Switch to Focused view' -timeoutSec 10)) { throw 'The Standard view did not come back.' }
        Write-Host 'OK  Standard view comes back' -ForegroundColor Green

        Invoke-Element (Get-PopOutButton)
        $until = (Get-Date).AddSeconds(15)
        while ((Get-PopOutButton).Current.Name -ne 'Pop out video') {
            if ((Get-Date) -ge $until) { throw 'Bring video back did not close the Popout.' }
            Start-Sleep -Milliseconds 300
        }
        Write-Host 'OK  Bring video back closes the Popout' -ForegroundColor Green
    }

    function Test-YouTubeAnswers {
        $address = "https://www.youtube.com/oembed?format=json&url=$([uri]::EscapeDataString($VideoUrl))"
        try { return [bool](Invoke-RestMethod -Uri $address -TimeoutSec 15).title } catch { return $false }
    }

    $answers = Test-YouTubeAnswers
    if ($answers) {
        try { Test-Popout }
        catch {
            $answers = Test-YouTubeAnswers
            if ($answers -or $proc.HasExited) { throw }
        }
    }
    if ($answers) { Write-Host "SMOKE PASS" -ForegroundColor Green }
    else {
        Write-Warning "NOT TESTED: the Popout. YouTube does not answer for $VideoUrl."
        Write-Host 'SMOKE PASS, without the Popout' -ForegroundColor Yellow
    }
}
finally {
    if ($null -ne $proc -and -not $proc.HasExited) {
        $proc.CloseMainWindow() | Out-Null
        if (-not $proc.WaitForExit(1000)) {
            try { $proc.Kill($true) } catch { try { $proc.Kill() } catch { } }
            try { [void]$proc.WaitForExit(5000) } catch { }
        }
    }
    if ($previousDpiContext -ne [IntPtr]::Zero) {
        [void][PiPlayUiSmokeNative]::SetThreadDpiAwarenessContext($previousDpiContext)
    }
    if ($ownsDataRoot -and (Test-Path -LiteralPath $DataRoot)) {
        for ($attempt = 1; $attempt -le 5; $attempt++) {
            try {
                Remove-Item -LiteralPath $DataRoot -Recurse -Force -ErrorAction Stop
                break
            }
            catch {
                if ($attempt -eq 5) {
                    Write-Warning "Could not remove isolated UI-smoke data at '$DataRoot': $($_.Exception.Message)"
                }
                else {
                    Start-Sleep -Milliseconds 400
                }
            }
        }
    }
}
