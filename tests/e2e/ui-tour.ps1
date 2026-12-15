# Hands-on UI tour: real app process, generated sample images, a fake LM Studio on loopback. Sorts two samples, then
# opens the Activity window (History, Status, Accuracy), Settings and the Guide, and saves a picture of each under
# %TEMP%\ScreenSorterE2E\ui (tour-*.png). Needs an interactive desktop; do not touch mouse or keyboard while it runs.
. "$PSScriptRoot\common.ps1"
Stop-App
$root = New-Sandbox 'tour'
$fake = Start-FakeLmStudio -Category 'Game' -GameTitle 'Sample Game'
try {
    # Guide first: with no guide-seen file it opens by itself and holds sorting until closed.
    New-PatternPng "$root\shots\one.png" 1 30
    New-PatternPng "$root\shots\two.png" 2 200
    $p = Start-App $root (@('--Ui:OpenActivityOnStart=true', '--Idle:NoInputMinutes=0', '--Idle:MaxGpuUtilPercent=100', '--Idle:SkipWhenFullscreen=false', '--Idle:CheckIntervalSeconds=1') + $fake.Args)
    $guide = Find-Window $p.Id 'How ScreenSorter works'
    Check 'guide opens' ($null -ne $guide)
    if ($guide) {
        Save-Shot $guide 'tour-guide-1.png'
        Invoke-Named $guide 'Next'; Start-Sleep -Milliseconds 300
        Save-Shot $guide 'tour-guide-2.png'
        1..2 | ForEach-Object { Invoke-Named $guide 'Next'; Start-Sleep -Milliseconds 200 }
        Save-Shot $guide 'tour-guide-last.png'
        Invoke-Named $guide 'Open settings'
        $settings = Find-Window $p.Id 'ScreenSorter settings'
        Check 'settings open from the guide' ($null -ne $settings)
        if ($settings) { Start-Sleep -Milliseconds 500; Save-Shot $settings 'tour-settings.png'; Invoke-Named $settings 'Cancel' }
    }
    $sorted = Wait-Until { (Get-ChildItem "$root\shots" -Recurse -File -Filter *.png | Where-Object { $_.DirectoryName -ne "$root\shots" }).Count -eq 2 } 30
    Check 'both samples sorted into folders' $sorted
    $win = Find-Window $p.Id 'ScreenSorter activity'
    Check 'activity window opens' ($null -ne $win)
    if ($win) {
        Select-Named $win 'History'; Start-Sleep -Milliseconds 1000
        $grid = Find-Named $win 'Screenshots'
        $rows = $grid.FindAll([Windows.Automation.TreeScope]::Children, (New-Object Windows.Automation.PropertyCondition([Windows.Automation.AutomationElement]::ControlTypeProperty, [Windows.Automation.ControlType]::DataItem)))
        Check 'history lists both sorted files' ($rows.Count -eq 2)
        # The fake model has no window title or focus rule to back its game answer, so the app files both under _Review.
        if ($rows.Count -gt 0) { $rows[0].GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep -Milliseconds 500 }
        Save-Shot $win 'tour-history.png'
        Select-Named $win 'Accuracy'; Start-Sleep -Milliseconds 800; Save-Shot $win 'tour-accuracy.png'
        try { Select-Named $win 'Status'; Start-Sleep -Milliseconds 800; Save-Shot $win 'tour-status.png' } catch { Check 'status page reachable' $false }
    }
    Get-ChildItem "$root\shots" -Recurse -File | ForEach-Object { Write-Output "sorted: $($_.FullName.Substring($root.Length))" }
    Write-Output "pictures: $UiShots\tour-*.png"
} finally {
    Stop-App
    Stop-FakeLmStudio $fake
}
Complete
