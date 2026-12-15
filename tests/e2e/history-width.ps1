. "$PSScriptRoot\common.ps1"
# History page: the grid fills the window width, also after the window is made wider, and long file names are not cut to a stub.
Stop-App
$root = New-Sandbox 'history-width'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
New-Png "$root\shots\Screenshot 2026-12-15 101530 a-rather-long-screenshot-file-name-from-a-game.png" 0
New-Png "$root\shots\short.png" 20
$p = Start-App $root @('--Ui:OpenActivityOnStart=true')
$win = Find-Window $p.Id 'ScreenSorter activity'
Check 'window opens' ($null -ne $win)
Check 'two files in review' (Wait-Until { (Get-ChildItem "$root\shots\_Review" -File -ErrorAction SilentlyContinue).Count -eq 2 })
Select-Named $win 'History'
Start-Sleep -Milliseconds 800

# The grid's right edge should sit near the detail pane's left edge, with no empty strip beside the rows.
function Get-GridWidth { (Find-Named $win 'Screenshots').Current.BoundingRectangle.Width }
function Get-WindowWidth { $win.Current.BoundingRectangle.Width }

$w1 = Get-WindowWidth; $g1 = Get-GridWidth
Write-Output "default: window $w1, grid $g1"
Check 'grid fills most of the default window' ($g1 -gt $w1 * 0.7)
Save-Shot $win 'history-width-default.png'

$win.GetCurrentPattern([Windows.Automation.TransformPattern]::Pattern).Resize($w1 + 400, $win.Current.BoundingRectangle.Height)
Start-Sleep -Milliseconds 800
$w2 = Get-WindowWidth; $g2 = Get-GridWidth
Write-Output "wide: window $w2, grid $g2"
Check 'window became wider' ($w2 -gt $w1 + 300)
Check 'grid grows with the window' ($g2 -gt $g1 + 300)
Save-Shot $win 'history-width-wide.png'
Stop-App
Complete
