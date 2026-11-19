param([switch]$Live)
# The Status page with LM Studio unreachable, and how a waiting file shows there. -Live also reads the real
# LM Studio on localhost:1234 (read only: no model is loaded and nothing is sorted by it).
. "$PSScriptRoot\common.ps1"
Stop-App

$root = New-Sandbox 'status'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
$p = Start-App $root @('--Status:CheckSeconds=5', '--Ui:OpenActivityOnStart=true')
$win = Find-Window $p.Id 'ScreenSorter activity'
Check 'status window opens' ($null -ne $win)
Check 'LM Studio row, dead URL' (Wait-Until { Find-Named $win 'Not running. Screenshots that need the vision model will wait for it.' })
Check 'LM Studio fix' ($null -ne (Find-Named $win 'Open LM Studio and start its server.'))
Check 'Examples row' ($null -ne (Find-Named $win '0 examples learned.'))
Check 'watch folder ok' ($null -ne (Find-Named $win "$root\shots"))
Check 'nothing waiting' ($null -ne (Find-Named $win 'Running. Nothing is waiting.'))
Check 'update check explains a copy that was not installed' ($null -ne (Find-Named $win 'This copy was not installed, so it cannot update itself.'))
$checkUpdates = Find-Named $win 'Check for updates'
Check 'Check for updates is off in a copy that was not installed' ($checkUpdates -and -not $checkUpdates.Current.IsEnabled)
Check 'no install button without a version' ($null -eq (Find-Named $win 'Install and restart'))
Save-Shot $win 'status-dead.png'

Stop-App

# A file waiting for the vision model makes LM Studio news. It is placed while the app is off: with no focus history no
# rule applies, so it waits for the model whatever window has focus during the run.
New-Png "$root\shots\noise.png" 0 -Noise
$p = Start-App $root @('--Status:CheckSeconds=5', '--Ui:OpenActivityOnStart=true')
$win = Find-Window $p.Id 'ScreenSorter activity'
Check 'queue count shows in the LM Studio row' (Wait-Until { Find-Named $win 'Not running. 1 screenshot waits for it.' } 25)
Save-Shot $win 'status-waiting.png'
Stop-App

# Why a file waits: fullscreen app, pause and recent input, each shown while it applies and gone after. Status:CheckSeconds
# is short so the page follows quickly. The busy GPU reason (a runner has no NVIDIA driver to read) and the update
# reasons (an update needs an installed copy) are covered by the unit tests only.
Add-Type -AssemblyName System.Windows.Forms
Add-Type -Namespace Native -Name Win -MemberDefinition @'
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
'@
$root = New-Sandbox 'status-why'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
New-Png "$root\shots\noise.png" 0 -Noise
# Input and GPU never count in this run (0 minutes, 101 percent), so whoever uses the PC cannot disturb the other reasons.
$p = Start-App $root @('--Status:CheckSeconds=2', '--Idle:NoInputMinutes=0', '--Idle:MaxGpuUtilPercent=101', '--Ui:OpenActivityOnStart=true')
$win = Find-Window $p.Id 'ScreenSorter activity'
$idleText = 'Running. 1 screenshot waits for the vision model.'
$notIdle = '1 screenshot waits for the vision model. The PC is not idle: '
Check 'no reason shown while the PC is idle' (Wait-Until { Find-Named $win $idleText } 40)

# A borderless window over the whole screen, in front, counts as a fullscreen app.
$full = New-Object Windows.Forms.Form
$full.FormBorderStyle = 'None'; $full.StartPosition = 'Manual'; $full.TopMost = $true
$full.Bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds
Send-Input
$full.Show(); [void][Native.Win]::SetForegroundWindow($full.Handle)
Check 'the test window is in front' (Wait-Until { [Windows.Forms.Application]::DoEvents(); [Native.Win]::GetForegroundWindow() -eq $full.Handle } 5)
Check 'fullscreen app shows' (Wait-Until { [Windows.Forms.Application]::DoEvents(); Find-Named $win ($notIdle + 'a fullscreen app is in front.') } 40)
Save-Shot $win 'status-fullscreen.png'
$full.Close(); $full.Dispose()
Check 'fullscreen app clears' (Wait-Until { Find-Named $win $idleText } 40)

# Paused from the tray: the row says so and counts the file.
Pick $p.Id 'Pause'
Check 'paused shows' (Wait-Until { Find-Named $win 'Paused. 1 screenshot waits for the vision model.' } 15)
Check 'paused explains how to resume' ($null -ne (Find-Named $win 'Choose Resume from the tray menu.'))
Save-Shot $win 'status-paused.png'
Pick $p.Id 'Resume'
Check 'paused clears' (Wait-Until { Find-Named $win $idleText } 40)
Stop-App

# Recent input: this script is the input. The reason clears once the session has been quiet for the short limit; if
# someone else keeps using the PC it cannot clear, and that part is skipped.
Add-Type -Namespace Native -Name Idle -MemberDefinition @'
[StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
[DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
'@
function Get-QuietSeconds {
    $i = New-Object Native.Idle+LASTINPUTINFO
    $i.cbSize = [Runtime.InteropServices.Marshal]::SizeOf($i)
    [void][Native.Idle]::GetLastInputInfo([ref]$i)
    return ([Environment]::TickCount - [int]$i.dwTime) / 1000
}
$root = New-Sandbox 'status-input'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
New-Png "$root\shots\noise.png" 0 -Noise
$p = Start-App $root @('--Status:CheckSeconds=2', '--Idle:NoInputMinutes=0.1', '--Idle:MaxGpuUtilPercent=101', '--Ui:OpenActivityOnStart=true')
$win = Find-Window $p.Id 'ScreenSorter activity'
Send-Input
Check 'recent input shows' (Wait-Until { Send-Input; Find-NamedStarting $win ($notIdle + 'you used the keyboard or mouse') } 40)
if (Wait-Until { (Get-QuietSeconds) -gt 8 } 60) {
    Check 'recent input clears' (Wait-Until { Find-Named $win $idleText } 20)
} else {
    Write-Output 'skip recent input clears: the PC is in use by someone else'
}
Stop-App

if ($Live) {
    $root = New-Sandbox 'status-live'
    New-Item -ItemType File "$root\data\guide-seen" | Out-Null
    $a = (Get-SandboxArgs $root) | Where-Object { $_ -notlike '--LmStudio:*' }
    $a += '--Ui:OpenActivityOnStart=true'
    $p = Start-Process -FilePath $Exe -ArgumentList ($a | ForEach-Object { '"' + $_ + '"' }) -PassThru
    $win = Find-Window $p.Id 'ScreenSorter activity'
    Check 'LM Studio running' (Wait-Until { Find-Named $win 'Running, with the model google/gemma-4-12b-qat.' })
    Save-Shot $win 'status-live.png'
    Stop-App
}
Complete
