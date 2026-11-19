<#
.SYNOPSIS
    Signs a draft release's checksum and attaches the signature; with -Publish, checks what users would get and publishes.
.DESCRIPTION
    Run on the machine that holds the release key, once the draft has been read over: signing says this draft is approved.
    Needs the GitHub CLI, signed in.

    Without -Publish the release stays a draft and the script ends after uploading the signature; publish by hand with
    gh release edit <tag> --draft=false.

    With -Publish, the script then downloads the .sha256 and the .sig back from the release, the files users will
    actually get, and publishes only if the signature is valid for the public key in appsettings.json and the file
    name inside the .sha256 is the tag's setup name (the same two checks the app makes before it installs an update).
    If either fails, or anything else goes wrong, the release stays a draft, the reason is printed and the exit code is not 0.
.PARAMETER Tag
    The release tag, such as v1.2.3.
.PARAMETER KeyPath
    The private key, if it is not in the default place.
.PARAMETER Publish
    Check the uploaded signature and the checksum's file name, then publish the release (gh release edit --draft=false).
.PARAMETER PublicKey
    The public key to sign and verify against, base64. Defaults to Updates.PublicKey in src/ScreenSorter.App/appsettings.json.
    For the offline test with a throwaway key, and for key rotation before the new key is in appsettings.json.
.EXAMPLE
    ./installer/sign-release.ps1 -Tag v1.2.3
    Signs the draft and uploads the signature; publishing is left to you.
.EXAMPLE
    ./installer/sign-release.ps1 -Tag v1.2.3 -Publish
    Signs, re-downloads the published files, verifies them and publishes the release in one step.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Tag,
    [string]$KeyPath,
    [switch]$Publish,
    [string]$PublicKey
)

$ErrorActionPreference = 'Stop'

if ($Tag -notmatch '^v\d+\.\d+\.\d+$') {
    throw "Tag must look like v1.2.3, not '$Tag'."
}
$repo = Split-Path $PSScriptRoot -Parent
$tool = Join-Path $PSScriptRoot 'release-key.cs'
$publicKey = if ($PublicKey) { $PublicKey } else {
    (Get-Content (Join-Path $repo 'src\ScreenSorter.App\appsettings.json') -Raw -Encoding UTF8 | ConvertFrom-Json).Updates.PublicKey
}
$setupName = "ScreenSorter-$($Tag.TrimStart('v'))-setup.exe"
$name = "$setupName.sha256"
$work = Join-Path ([IO.Path]::GetTempPath()) "screensorter-sign-$PID"
New-Item -ItemType Directory -Force $work | Out-Null
try {
    gh release download $Tag --pattern $name --dir $work --clobber
    if ($LASTEXITCODE -ne 0) { throw "Could not download $name from release $Tag." }

    $arguments = @('run', $tool, '--', 'sign', (Join-Path $work $name), '--public-key', $publicKey)
    if ($KeyPath) { $arguments += '--key', $KeyPath }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw 'Signing failed; nothing was uploaded.' }

    gh release upload $Tag (Join-Path $work "$name.sig") --clobber
    if ($LASTEXITCODE -ne 0) { throw 'Could not upload the signature.' }

    if ($Publish) {
        # What users will get, not the local copies: a damaged or mismatched upload must stop the release here.
        $check = Join-Path $work 'published'
        New-Item -ItemType Directory -Force $check | Out-Null
        gh release download $Tag --pattern $name --pattern "$name.sig" --dir $check --clobber
        if ($LASTEXITCODE -ne 0) { throw "Could not download $name and its signature back from release $Tag; not published." }

        & dotnet run $tool -- verify (Join-Path $check $name) --public-key $publicKey
        if ($LASTEXITCODE -ne 0) { throw 'The uploaded signature does not verify against the public key; not published.' }

        # Same reading as the app: a hash and a file name, nothing else.
        $parts = (Get-Content (Join-Path $check $name) -Raw -Encoding ASCII) -split '\s+' | Where-Object { $_ }
        if (@($parts).Count -ne 2 -or $parts[0] -notmatch '^[0-9a-fA-F]{64}$') {
            throw "$name could not be read as 'hash  file name'; not published."
        }
        if ($parts[1] -cne $setupName) {
            throw "$name is for '$($parts[1])', not '$setupName'; not published."
        }

        gh release edit $Tag --draft=false
        if ($LASTEXITCODE -ne 0) { throw "Could not publish release $Tag." }
    }
}
finally {
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
if ($Publish) { "Signed, verified and published $Tag." }
else { "Signed. Publish when ready: gh release edit $Tag --draft=false" }
