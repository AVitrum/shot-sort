# The tray icon: every menu item, double-click, pause, Sort now and Exit, through the real NotifyIcon handlers.
. "$PSScriptRoot\common.ps1"
Stop-App
$root = New-Sandbox 'tray'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
$p = Start-App $root
Start-Sleep -Seconds 3
$id = $p.Id
Check 'NotifyIcon window found' ((Send-TrayMouse $id 0x200) -gt 0)

# Right-click opens the menu with every item.
Check 'right-click opens the menu' (Open-Menu $id)
foreach ($n in 'Pause', 'Sort now', 'Open review folder', 'Open screenshots folder', 'History', 'Status', 'Check for updates', 'How it works', 'Settings...', 'Exit') {
    Check "menu has $n" ($null -ne (Find-MenuItem $id $n))
}
Add-Type -AssemblyName System.Windows.Forms
$cond = New-Object Windows.Automation.AndCondition(
    (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ProcessIdProperty, $id)),
    (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::Menu)))
$menu = [Windows.Automation.AutomationElement]::RootElement.FindFirst([Windows.Automation.TreeScope]::Descendants, $cond)
if ($menu) {
    $r = $menu.Current.BoundingRectangle
    $bmp = New-Object System.Drawing.Bitmap([int]$r.Width, [int]$r.Height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen([int]$r.X, [int]$r.Y, 0, 0, $bmp.Size); $g.Dispose()
    $bmp.Save((Join-Path $UiShots 'tray-menu.png')); $bmp.Dispose()
}
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
Check 'Esc closes the menu' (Wait-Until { -not (Find-MenuItem $id 'Exit') } 5)

# Each item does what it says.
Pick $id 'History'
$win = Find-Window $id 'ScreenSorter activity'
Check 'History opens the window' ($null -ne $win)
Check 'on the history page' (Wait-Until { Find-Named $win 'Screenshots' } 5)
Pick $id 'Status'
Check 'Status switches to the status page' (Wait-Until { Find-Named $win 'Check now' } 5)
$win.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()

# A copy run from the build folder was not installed, so it says so instead of asking GitHub.
Pick $id 'Check for updates'
$win = Find-Window $id 'ScreenSorter activity'
Check 'Check for updates opens the status page' ($null -ne $win)
Check 'Check for updates explains a copy that was not installed' (Wait-Until { Find-Named $win 'This copy was not installed, so it cannot update itself.' } 5)
$win.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()

Pick $id 'How it works'
$guide = Find-Window $id 'How ScreenSorter works'
Check 'How it works opens the guide' ($null -ne $guide)
Check 'guide no longer says nothing moves' ($null -eq (Find-Named $guide 'Nothing moves until you close this guide'))
$guide.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()

Pick $id 'Settings...'
$settings = Find-Window $id 'ScreenSorter settings'
Check 'Settings opens the window' ($null -ne $settings)
$settings.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()
Check 'settings closed' (Wait-Until { $null -eq (Find-Window $id 'ScreenSorter settings' 0) } 5)

# Double-click opens the settings.
[void](Send-TrayMouse $id 0x203)
$settings = Find-Window $id 'ScreenSorter settings'
Check 'double-click opens the settings' ($null -ne $settings)
$settings.GetCurrentPattern([Windows.Automation.WindowPattern]::Pattern).Close()

# Pause stops sorting and the item turns into Resume.
Pick $id 'Pause'
Start-Sleep -Milliseconds 400
Check 'item now says Resume' (Open-Menu $id)
Check 'Resume is listed' ($null -ne (Find-MenuItem $id 'Resume'))
[System.Windows.Forms.SendKeys]::SendWait('{ESC}')
Start-Sleep -Milliseconds 300
New-Png "$root\shots\blank.png" 0
Start-Sleep -Seconds 3
Check 'paused: file stays' (Test-Path "$root\shots\blank.png")
Pick $id 'Resume'
Check 'resumed: file sorted' (Wait-Until { (Get-ChildItem "$root\shots\_Review" -File -ErrorAction SilentlyContinue).Count -eq 1 })

# Sort now clears a pause too.
Pick $id 'Pause'
Start-Sleep -Milliseconds 300
New-Png "$root\shots\blank2.png" 30
Start-Sleep -Seconds 2
Pick $id 'Sort now'
Check 'Sort now resumes and sorts' (Wait-Until { (Get-ChildItem "$root\shots\_Review" -File).Count -eq 2 })

# Exit ends the process.
Pick $id 'Exit'
Check 'Exit ends the app' ($p.WaitForExit(15000))
Stop-App
Complete
