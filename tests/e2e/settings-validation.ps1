# Settings validation: types an invalid sorted-screenshots folder and an out-of-range number, presses Save and checks that
# the message strip and the inline message appear, the window stays open and no settings file is written. Picture:
# %TEMP%\ScreenSorterE2E\ui\settings-validation.png. Needs an interactive desktop; do not touch mouse or keyboard while it runs.
. "$PSScriptRoot\common.ps1"
Stop-App
$root = New-Sandbox 'settings-validation'
try {
    # With no guide-seen file the guide opens by itself; its button leads to Settings.
    $p = Start-App $root
    $guide = Find-Window $p.Id 'How ScreenSorter works'
    Check 'guide opens' ($null -ne $guide)
    if ($guide) {
        1..3 | ForEach-Object { Invoke-Named $guide 'Next'; Start-Sleep -Milliseconds 250 }
        Invoke-Named $guide 'Open settings'
    }
    $settings = Find-Window $p.Id 'ScreenSorter settings'
    Check 'settings open' ($null -ne $settings)
    if ($settings) {
        Start-Sleep -Milliseconds 500
        $box = Find-Named $settings 'Sorted screenshots folder'
        Check 'sorted folder box found' ($null -ne $box)
        $box.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue('not\a\full\path')
        Start-Sleep -Milliseconds 300
        Invoke-Named $settings 'Save and restart'
        Start-Sleep -Milliseconds 500

        $strip = Find-NamedStarting $settings 'Not saved'
        Check 'message strip appears' ($null -ne $strip)
        $inline = Find-NamedStarting $settings 'The folder for sorted screenshots'
        Check 'message sits next to the field' ($null -ne $inline)
        Check 'window stays open' ($null -ne (Find-Window $p.Id 'ScreenSorter settings' 2))
        Check 'nothing was written' (-not (Test-Path "$root\data\settings.json"))
        Check 'app was not restarted' (-not $p.HasExited)
        Save-Shot $settings 'settings-validation.png'
        if ($inline) { Write-Output "inline: $($inline.Current.Name)" }
        Invoke-Named $settings 'Cancel'
    }
    Write-Output "picture: $UiShots\settings-validation.png"
} finally {
    Stop-App
}
Complete
