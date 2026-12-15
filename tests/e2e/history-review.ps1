. "$PSScriptRoot\common.ps1"
# History page: the "In review" filter lists only files waiting in _Review, and a row's "Move to" sends one to a game folder.
Stop-App
$root = New-Sandbox 'history-review'
New-Item -ItemType File "$root\data\guide-seen" | Out-Null
# Blank files go to _Review at once. A file in a game folder is not waiting for review.
New-Png "$root\shots\blank1.png" 0
New-Png "$root\shots\blank2.png" 20
New-Item -ItemType Directory -Force "$root\shots\Doom" | Out-Null
$p = Start-App $root @('--Ui:OpenActivityOnStart=true', '--Corrections:SettleSeconds=1')
$win = Find-Window $p.Id 'ScreenSorter activity'
Check 'window opens' ($null -ne $win)
Check 'two files in review' (Wait-Until { (Get-ChildItem "$root\shots\_Review" -File -ErrorAction SilentlyContinue).Count -eq 2 })

function Get-Rows {
    $grid = Find-Named $win 'Screenshots'
    $cond = New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)
    return $grid.FindAll([Windows.Automation.TreeScope]::Children, $cond)
}

Select-Named $win 'History'
Start-Sleep -Milliseconds 800
$combo = Find-Named $win 'Show'
$combo.GetCurrentPattern([Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
Start-Sleep -Milliseconds 300
$itemCond = New-Object Windows.Automation.AndCondition(
    (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::NameProperty, 'In review')),
    (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::ListItem)))
$choices = [Windows.Automation.AutomationElement]::RootElement.FindAll([Windows.Automation.TreeScope]::Descendants, $itemCond)
$choice = $choices | Where-Object { $_.Current.ProcessId -eq $p.Id -and $_.GetSupportedPatterns().Count -gt 0 -and ($_.GetSupportedPatterns() -contains [Windows.Automation.SelectionItemPattern]::Pattern) } | Select-Object -First 1
Check 'filter offers In review' ($null -ne $choice)
$choice.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
Start-Sleep -Milliseconds 500
Check 'count shown' ($null -ne (Find-Named $win '2 screenshots are waiting for a folder.'))
Check 'two rows listed' ((Get-Rows).Count -eq 2)
Check 'row has a Move to button' ($null -ne (Find-Named $win 'Move to'))
Save-Shot $win 'history-review.png'

# One click on the row button opens the folder list; pick Doom.
Invoke-Named $win 'Move to'
Check 'folder list offers Doom' (Wait-Until { Find-MenuItem $p.Id 'Doom' } 5)
(Find-MenuItem $p.Id 'Doom').GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
Check 'file arrives in Doom' (Wait-Until { (Get-ChildItem "$root\shots\Doom" -File -ErrorAction SilentlyContinue).Count -eq 1 })
Check 'file leaves the filtered list' (Wait-Until { (Get-Rows).Count -eq 1 })
Check 'count drops to one' (Wait-Until { Find-Named $win '1 screenshot is waiting for a folder.' } 5)
Check 'other file still in review' ((Get-ChildItem "$root\shots\_Review" -File).Count -eq 1)
Save-Shot $win 'history-review-after.png'
Stop-App
Complete
