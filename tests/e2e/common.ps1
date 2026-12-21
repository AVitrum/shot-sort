# Shared helpers for the end-to-end scripts. Dot-source it first: . "$PSScriptRoot\common.ps1"
#
# Each script runs the app as a real process on throwaway folders and drives its windows through UI Automation. The
# app runs with --App:InstanceName=e2e, so it starts beside an installed ScreenSorter, and every path points under
# $E2ERoot, so the real Screenshots folder, data and settings are never touched.
#
# Environment:
#   SCREENSORTER_E2E_ROOT  work folder (default %TEMP%\ScreenSorterE2E); wiped per scenario
#   SCREENSORTER_E2E_EXE   app to run (default: the Debug build in this repo)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, PresentationCore, WindowsBase

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:E2ERoot = if ($env:SCREENSORTER_E2E_ROOT) { $env:SCREENSORTER_E2E_ROOT } else { Join-Path $env:TEMP 'ScreenSorterE2E' }
$script:Exe = if ($env:SCREENSORTER_E2E_EXE) { $env:SCREENSORTER_E2E_EXE } else { Join-Path $RepoRoot 'src\ScreenSorter.App\bin\Debug\net10.0-windows\ScreenSorter.App.exe' }
$script:UiShots = Join-Path $E2ERoot 'ui'
$script:Failures = 0
# Unreachable on purpose: these scripts test the app without LM Studio or a model download.
$script:DeadUrl = 'http://127.0.0.1:9'
New-Item -ItemType Directory -Force $E2ERoot, $UiShots | Out-Null
if (-not (Test-Path $Exe)) { throw "No app at $Exe. Build first: dotnet build ScreenSorter.slnx" }

function Check($name, $ok) {
    if ($ok) { Write-Output "ok   $name" } else { Write-Output "FAIL $name"; $script:Failures++ }
}

# Prints the result and ends the script with the failure count as exit code.
function Complete {
    Write-Output "failures: $script:Failures"
    exit $script:Failures
}

function New-Png($path, [byte]$gray, [switch]$Noise, [int]$seed = 1) {
    $w = 64; $h = 48; $p = New-Object byte[] ($w * $h)
    if ($Noise) { (New-Object Random($seed)).NextBytes($p) } else { for ($i = 0; $i -lt $p.Length; $i++) { $p[$i] = $gray } }
    $bmp = [System.Windows.Media.Imaging.BitmapSource]::Create($w, $h, 96, 96, [System.Windows.Media.PixelFormats]::Gray8, $null, $p, $w)
    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $fs = [IO.File]::Create($path); $enc.Save($fs); $fs.Close()
}

# A checkerboard with a little per-seed noise: two seeds look alike to CLIP but hash differently.
function New-PatternPng($path, $seed, $noise) {
    $w = 320; $h = 240; $p = New-Object byte[] ($w * $h); $r = New-Object Random $seed
    for ($y = 0; $y -lt $h; $y++) { for ($x = 0; $x -lt $w; $x++) {
        $p[$y * $w + $x] = [byte](((($x / 16) -band 1) * 120 + (($y / 16) -band 1) * 80 + $r.Next(0, $noise)) % 256) } }
    $b = [Windows.Media.Imaging.BitmapSource]::Create($w, $h, 96, 96, [Windows.Media.PixelFormats]::Gray8, $null, $p, $w)
    $e = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $e.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($b))
    New-Item -ItemType Directory -Force (Split-Path $path) | Out-Null
    $f = [IO.File]::Create($path); $e.Save($f); $f.Close()
}

# Value names in the user's Run key (start with Windows), or '' when the key does not exist, as on a fresh CI account.
function Get-RunKeyNames {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    if (-not (Test-Path $key)) { return '' }
    return (Get-ItemProperty $key).PSObject.Properties.Name -join ','
}

function New-Sandbox($name) {
    $sandbox = Join-Path $E2ERoot "run\$name"
    if (Test-Path $sandbox) { Remove-Item -Recurse -Force $sandbox -Confirm:$false }
    New-Item -ItemType Directory -Force "$sandbox\shots", "$sandbox\data" | Out-Null
    return $sandbox
}

# Arguments that keep the app inside a sandbox, with LM Studio and the CLIP download unreachable.
function Get-SandboxArgs($sandbox, [switch]$KeepClip) {
    $a = @("--App:InstanceName=e2e",
           "--Paths:WatchFolders:0=$sandbox\shots", "--Paths:SortedRoot=$sandbox\shots", "--Paths:DatabasePath=$sandbox\data\test.db",
           "--Paths:LogFolder=$sandbox\data\logs", "--Paths:UserSettingsPath=$sandbox\data\settings.json",
           "--LmStudio:BaseUrl=$DeadUrl/v1", "--LmStudio:ManagementUrl=$DeadUrl/api/v1", "--LmStudio:AutoStartServer=false",
           "--Updates:Enabled=false", "--Intake:StabilityPollMilliseconds=50")
    if (-not $KeepClip) { $a += @("--Clip:ModelPath=$sandbox\data\none.onnx", "--Clip:ModelUrl=$DeadUrl/none") }
    return $a
}

# Starts a loopback-only stand-in for LM Studio in a background job. Every chat completion answers with the given
# category, game title and app name. Returns the job and the arguments that point the app at it (they override the
# dead URL because later arguments win).
function Start-FakeLmStudio([string]$Category = 'Game', [string]$GameTitle = 'Sample Game', [string]$AppName = '') {
    $probe = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
    $probe.Start(); $port = $probe.LocalEndpoint.Port; $probe.Stop()
    $answer = @{ category = $Category; game_title = $GameTitle; app_name = $AppName; confidence = 0.95 } | ConvertTo-Json -Compress
    $job = Start-Job -ArgumentList $port, $answer -ScriptBlock {
        param($port, $answer)
        $l = New-Object Net.HttpListener
        $l.Prefixes.Add("http://127.0.0.1:$port/")
        $l.Start()
        while ($true) {
            $c = $l.GetContext()
            $path = $c.Request.Url.AbsolutePath
            if ($path -like '*/chat/completions') {
                $body = @{ choices = @(@{ message = @{ role = 'assistant'; content = $answer }; finish_reason = 'stop' }) } | ConvertTo-Json -Depth 6 -Compress
            } elseif ($path -like '*/models') { $body = '{"models":[]}' } else { $body = '{}' }
            $bytes = [Text.Encoding]::UTF8.GetBytes($body)
            $c.Response.ContentType = 'application/json'
            $c.Response.OutputStream.Write($bytes, 0, $bytes.Length)
            $c.Response.Close()
        }
    }
    Start-Sleep -Milliseconds 800
    return [pscustomobject]@{ Job = $job; Args = @("--LmStudio:BaseUrl=http://127.0.0.1:$port/v1", "--LmStudio:ManagementUrl=http://127.0.0.1:$port/api/v1") }
}

function Stop-FakeLmStudio($fake) {
    if ($fake) { Stop-Job $fake.Job; Remove-Job $fake.Job -Force }
}

function Start-App($sandbox, [string[]]$extra = @(), [switch]$KeepClip) {
    $a = (Get-SandboxArgs $sandbox -KeepClip:$KeepClip) + $extra
    $quoted = $a | ForEach-Object { '"' + $_ + '"' }
    return Start-Process -FilePath $Exe -ArgumentList $quoted -PassThru
}

# Stops every copy started from $Exe; an installed ScreenSorter runs from elsewhere and is left alone.
function Stop-App {
    Get-Process ScreenSorter.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $Exe } | Stop-Process -Force -Confirm:$false
    Start-Sleep -Milliseconds 500
}

function Get-LogText($sandbox) {
    (Get-ChildItem "$sandbox\data\logs" -Filter *.log -ErrorAction SilentlyContinue | ForEach-Object { Get-Content $_.FullName -Raw }) -join "`n"
}

function Find-Window($procId, $title, $timeoutSec = 20) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    $cond = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $title)))
    while ((Get-Date) -lt $deadline) {
        $w = [Windows.Automation.AutomationElement]::RootElement.FindFirst([Windows.Automation.TreeScope]::Children, $cond)
        if ($w) { return $w }
        Start-Sleep -Milliseconds 200
    }
    return $null
}

function Find-Named($parent, $name) {
    $cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $name)
    return $parent.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
}

function Invoke-Named($parent, $name) {
    $e = Find-Named $parent $name
    if (-not $e) { throw "No element named '$name'" }
    $e.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Select-Named($parent, $name) {
    $e = Find-Named $parent $name
    if (-not $e) { throw "No element named '$name'" }
    $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Wait-Until([scriptblock]$cond, $timeoutSec = 15) {
    $deadline = (Get-Date).AddSeconds($timeoutSec)
    while ((Get-Date) -lt $deadline) {
        if (& $cond) { return $true }
        Start-Sleep -Milliseconds 200
    }
    return $false
}

# Saves a picture of a window under $UiShots, for a person to look over; never checked by the scripts.
function Save-Shot($element, $name) {
    Add-Type -AssemblyName System.Drawing
    if (-not ('Native.Print' -as [type])) {
        Add-Type -Namespace Native -Name Print -MemberDefinition '[DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);'
    }
    $r = $element.Current.BoundingRectangle
    if ($r.Width -le 0 -or $r.Height -le 0) { return }
    $bmp = New-Object System.Drawing.Bitmap([int]$r.Width, [int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $dc = $g.GetHdc()
    [Native.Print]::PrintWindow([IntPtr]$element.Current.NativeWindowHandle, $dc, 2) | Out-Null
    $g.ReleaseHdc($dc); $g.Dispose()
    $bmp.Save((Join-Path $UiShots $name)); $bmp.Dispose()
}

# Selects the list item with this name. An open drop-down can expose a second item of the same name that refuses
# selection, so each match is tried until one works.
function Select-ListItem($parent, $name) {
    $cond = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $name)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)))
    foreach ($e in $parent.FindAll([Windows.Automation.TreeScope]::Descendants, $cond)) {
        try { $e.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); return $true } catch { }
    }
    return $false
}

# Tray menu helpers (used by tray.ps1 and status.ps1).
Add-Type -Namespace Native -Name Fg -MemberDefinition @"
[DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
[DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
"@
# A real tray click gives the app the right to take the foreground. F24 does nothing, but makes this script the last
# input source, which lets it hand that right over, as the shell does.
function Grant-Foreground($procId) {
    [Native.Fg]::keybd_event(0x87, 0, 0, [UIntPtr]::Zero)
    [Native.Fg]::keybd_event(0x87, 0, 2, [UIntPtr]::Zero)
    Start-Sleep -Milliseconds 50
    [void][Native.Fg]::AllowSetForegroundWindow($procId)
}
Add-Type -Namespace Native -Name Tray -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
public delegate bool EnumProc(IntPtr h, IntPtr p);
[DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc f, IntPtr p);
[DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
[DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
'@

# NotifyIcon's hidden window gets the shell's mouse messages; posting them runs the real handlers without moving the mouse.
$TrayMessage = 0x400 + 1024
function Send-TrayMouse($procId, $message) {
    $handles = New-Object System.Collections.ArrayList
    $cb = [Native.Tray+EnumProc]{ param($h, $p)
        $owner = [uint32]0; [void][Native.Tray]::GetWindowThreadProcessId($h, [ref]$owner)
        if ($owner -eq $procId) {
            $sb = New-Object Text.StringBuilder 256
            [void][Native.Tray]::GetClassName($h, $sb, 256)
            if ($sb.ToString() -like 'WindowsForms*') { [void]$handles.Add($h) }
        }
        return $true }
    [void][Native.Tray]::EnumWindows($cb, [IntPtr]::Zero)
    foreach ($h in $handles) { [void][Native.Tray]::PostMessage($h, $TrayMessage, [IntPtr]::Zero, [IntPtr]$message) }
    return $handles.Count
}
function Find-MenuItem($procId, $name) {
    $cond = New-Object Windows.Automation.AndCondition(
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, $name)),
        (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::MenuItem)))
    return [Windows.Automation.AutomationElement]::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
}
function Open-Menu($procId) {
    Grant-Foreground $procId
    [void](Send-TrayMouse $procId 0x205)
    return Wait-Until { Find-MenuItem $procId 'Exit' } 5
}
function Pick($procId, $name) {
    if (-not (Open-Menu $procId)) { throw 'menu did not open' }
    (Find-MenuItem $procId $name).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
}


# First element whose name starts with $prefix, for texts that carry a number, such as "input 0.1 min ago".
function Find-NamedStarting($parent, $prefix) {
    $all = $parent.FindAll([Windows.Automation.TreeScope]::Descendants, [Windows.Automation.Condition]::TrueCondition)
    foreach ($e in $all) { if ($e.Current.Name.StartsWith($prefix, [StringComparison]::Ordinal)) { return $e } }
    return $null
}

# A real input event that nothing reacts to (F24), so the session counts as used just now.
function Send-Input {
    [Native.Fg]::keybd_event(0x87, 0, 0, [UIntPtr]::Zero)
    [Native.Fg]::keybd_event(0x87, 0, 2, [UIntPtr]::Zero)
}
