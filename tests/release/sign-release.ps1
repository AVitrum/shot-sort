# Offline test of installer/sign-release.ps1, with and without -Publish. Never calls the real GitHub CLI: a fake `gh` is
# put first on PATH, serves the "release" from a temp folder and logs every call. Signing uses a throwaway key made here
# (SCREENSORTER_KEY_PASSPHRASE), passed with -PublicKey, so appsettings.json and ~/.screensorter are never read.
# No app, GPU, LM Studio or network. Each case prints ok or FAIL; the exit code is the number of failures.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tests/release/sign-release.ps1      # about 1 min (dotnet run, per call)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script = Join-Path $repo 'installer\sign-release.ps1'
$tool = Join-Path $repo 'installer\release-key.cs'
$root = Join-Path ([IO.Path]::GetTempPath()) "screensorter-sign-test-$PID"
$failures = 0
function Check($name, $ok) {
    if ($ok) { Write-Output "ok   $name" } else { Write-Output "FAIL $name"; $script:failures++ }
}

New-Item -ItemType Directory -Force "$root\bin", "$root\keys" | Out-Null
$savedPath = $env:PATH
try {
    # The fake gh: `release download|upload|edit` against $env:FAKE_GH_STORE, every call appended to $env:FAKE_GH_LOG.
    $fake = @'
$log = $env:FAKE_GH_LOG
Add-Content $log ($args -join ' ')
$store = $env:FAKE_GH_STORE
if ($args[0] -ne 'release') { exit 9 }
switch ($args[1]) {
    'download' {
        $patterns = @(); $dir = $null
        for ($i = 3; $i -lt $args.Count; $i++) {
            if ($args[$i] -eq '--pattern') { $patterns += $args[++$i] } elseif ($args[$i] -eq '--dir') { $dir = $args[++$i] }
        }
        foreach ($p in $patterns) {
            if (-not (Test-Path "$store\$p")) { Write-Error "no asset $p"; exit 1 }
            Copy-Item "$store\$p" (Join-Path $dir $p) -Force
        }
    }
    'upload' {
        $file = $args[3]
        $target = Join-Path $store (Split-Path $file -Leaf)
        Copy-Item $file $target -Force
        if ($file -like '*.sig') {
            if ($env:FAKE_GH_TAMPER -eq 'corrupt') {
                $b = [IO.File]::ReadAllBytes($target); $b[4] = $b[4] -bxor 1; [IO.File]::WriteAllBytes($target, $b)
            } elseif ($env:FAKE_GH_TAMPER -eq 'other-key') {
                Copy-Item $env:FAKE_GH_OTHER_SIG $target -Force
            }
        }
    }
    'edit' { }
    default { exit 9 }
}
exit 0
'@
    Set-Content "$root\bin\gh-fake.ps1" $fake -Encoding UTF8
    Set-Content "$root\bin\gh.cmd" '@powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0gh-fake.ps1" %*' -Encoding ASCII
    $env:PATH = "$root\bin;$savedPath"
    $env:FAKE_GH_LOG = "$root\gh.log"
    $env:SCREENSORTER_KEY_PASSPHRASE = 'throwaway-sign-test'

    $publicKey = (& dotnet run $tool -- new --key "$root\keys\test.pem" | Select-Object -Last 1).ToString().Trim()
    $otherKey = (& dotnet run $tool -- new --key "$root\keys\other.pem" | Select-Object -Last 1).ToString().Trim()
    Check 'throwaway keys made' ($publicKey -and $otherKey -and $publicKey -ne $otherKey)

    $setup = 'ScreenSorter-9.9.9-setup.exe'
    $hash = 'a' * 64

    # A fresh fake release holding the draft's .sha256 (naming $named).
    function New-Release($named) {
        $store = "$root\store-$([guid]::NewGuid().ToString('N'))"
        New-Item -ItemType Directory $store | Out-Null
        [IO.File]::WriteAllText("$store\$setup.sha256", "$hash  $named`n")
        Remove-Item $env:FAKE_GH_LOG -ErrorAction SilentlyContinue
        $env:FAKE_GH_STORE = $store
        return $store
    }
    function Invoke-Sign([string[]]$extra) {
        # The script's errors arrive on stderr; they must not stop this test.
        $ErrorActionPreference = 'Continue'
        & powershell -NoProfile -ExecutionPolicy Bypass -File $script -Tag v9.9.9 -KeyPath "$root\keys\test.pem" -PublicKey $publicKey @extra 2>&1 | Out-File "$root\out.txt"
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        return $code
    }
    function Get-Calls { if (Test-Path $env:FAKE_GH_LOG) { @(Get-Content $env:FAKE_GH_LOG) } else { @() } }
    function Get-EditCalls { @(Get-Calls | Where-Object { $_ -like 'release edit*' }) }

    # (a) good signature
    $env:FAKE_GH_TAMPER = ''
    New-Release $setup | Out-Null
    $code = Invoke-Sign '-Publish'
    $edits = @(Get-EditCalls)
    Check '(a) good signature: exit 0' ($code -eq 0)
    Check '(a) good signature: release edit --draft=false called once' ($edits.Count -eq 1 -and $edits[0] -eq 'release edit v9.9.9 --draft=false')

    # (b) the uploaded .sig is corrupted, then one from another key
    $env:FAKE_GH_TAMPER = 'corrupt'
    New-Release $setup | Out-Null
    $code = Invoke-Sign '-Publish'
    Check '(b1) corrupted signature: non-zero exit' ($code -ne 0)
    Check '(b1) corrupted signature: not published' ((Get-EditCalls).Count -eq 0)
    Check '(b1) corrupted signature: reason printed' ((Get-Content "$root\out.txt" -Raw) -match 'not published')

    $store = New-Release $setup
    $otherSig = "$root\other.sig"
    $env:SCREENSORTER_KEY_PASSPHRASE = 'throwaway-sign-test'
    & dotnet run $tool -- sign "$store\$setup.sha256" --public-key $otherKey --key "$root\keys\other.pem" | Out-Null
    Move-Item "$store\$setup.sha256.sig" $otherSig -Force
    $env:FAKE_GH_TAMPER = 'other-key'
    $env:FAKE_GH_OTHER_SIG = $otherSig
    $code = Invoke-Sign '-Publish'
    Check '(b2) signature from another key: non-zero exit' ($code -ne 0)
    Check '(b2) signature from another key: not published' ((Get-EditCalls).Count -eq 0)

    # (c) the .sha256 names a different setup file
    $env:FAKE_GH_TAMPER = ''
    New-Release 'ScreenSorter-9.9.8-setup.exe' | Out-Null
    $code = Invoke-Sign '-Publish'
    Check '(c) wrong file name: non-zero exit' ($code -ne 0)
    Check '(c) wrong file name: not published' ((Get-EditCalls).Count -eq 0)
    Check '(c) wrong file name: reason printed' ((Get-Content "$root\out.txt" -Raw) -match '9\.9\.8')

    # (d) without -Publish
    New-Release $setup | Out-Null
    $code = Invoke-Sign @()
    Check '(d) no -Publish: exit 0' ($code -eq 0)
    Check '(d) no -Publish: signature uploaded' (Test-Path "$($env:FAKE_GH_STORE)\$setup.sha256.sig")
    Check '(d) no -Publish: never publishes' ((Get-EditCalls).Count -eq 0)
}
finally {
    $env:PATH = $savedPath
    Remove-Item Env:\SCREENSORTER_KEY_PASSPHRASE, Env:\FAKE_GH_LOG, Env:\FAKE_GH_STORE, Env:\FAKE_GH_TAMPER, Env:\FAKE_GH_OTHER_SIG -ErrorAction SilentlyContinue
    Remove-Item -Recurse -Force $root -ErrorAction SilentlyContinue
}
Write-Output "failures: $failures"
exit $failures

