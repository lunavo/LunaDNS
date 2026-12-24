<#
Publish draft release vX.Y.Z and point the update index at it. Run on the maintainer's machine, never on CI,
and only after sign-release.ps1 has attached update-manifest.json to the draft.
  ./build/publish-release.ps1 -Version 0.17.0
Needs the fixed release "update-index" to exist (one time: gh release create update-index --prerelease ...; see docs/dev/releasing.md).
Before anything becomes public it shows what it will do and asks you to type the version. It refuses to point the index
at a version older than the one the index names now; pass -AllowRollback for a deliberate rollback of a bad release.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Repo = 'lunavo/LunaDNS',
    [switch]$AllowRollback
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not X.Y.Z." }
$indexUrl = "https://github.com/$Repo/releases/download/update-index/update-manifest.json"

# The version the public index names now, or $null when the index has no manifest yet. Read only to guard against a
# rollback by mistake; the app verifies the signature, so nothing here is trusted beyond that comparison.
function Get-IndexVersion([string]$file) {
    $code = curl.exe -s -L -o $file -w '%{http_code}' $indexUrl
    if ($code -eq '404') { return $null }
    if ($code -ne '200') { throw "Could not read the current index (HTTP $code). Nothing was published." }
    $envelope = Get-Content -Raw $file | ConvertFrom-Json
    $payload = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($envelope.payload)) | ConvertFrom-Json
    if ("$($payload.version)" -notmatch '^\d+\.\d+\.\d+$') { throw "The current index names no X.Y.Z version. Nothing was published." }
    return [version]$payload.version
}
$signer = Join-Path $PSScriptRoot '../tools/DomainListSigner'
$dir = Join-Path ([IO.Path]::GetTempPath()) ("lunadns-publish-$Version-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $dir | Out-Null
try {
    gh release view update-index -R $Repo --json tagName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Release 'update-index' does not exist. Create it once (docs/dev/releasing.md), then rerun." }

    # 1. The manifest on the draft must verify for exactly this version before anything becomes public.
    gh release download "v$Version" -R $Repo --dir $dir --pattern 'update-manifest.json'
    if ($LASTEXITCODE -ne 0) { throw "No update-manifest.json on v$Version. Run sign-release.ps1 first." }
    $manifest = Join-Path $dir 'update-manifest.json'
    dotnet run --project $signer -c Release -- verify-release $manifest --version $Version
    if ($LASTEXITCODE -ne 0) { throw "verify-release failed ($LASTEXITCODE). Nothing was published." }

    # Guard: never roll every user's index back by mistake. The same version is allowed, to rerun after step 4 or 5 failed.
    $current = Get-IndexVersion (Join-Path $dir 'index-before.json')
    $target = [version]$Version
    $rollback = $null -ne $current -and $current -gt $target
    if ($rollback -and -not $AllowRollback) {
        throw "The index names $current, newer than $Version. Nothing was published. For a deliberate rollback of a bad release, rerun with -AllowRollback."
    }

    # Confirm: everything below is public.
    Write-Host ''
    Write-Host "Repository:    $Repo"
    Write-Host "Release:       v$Version (draft now; becomes public, Pre-release flag unchanged)"
    Write-Host "Update index:  $(if ($null -eq $current) { 'no manifest yet' } else { $current }) -> $Version$(if ($rollback) { '   ROLLBACK: users not yet on a newer version are no longer offered it' })"
    Write-Host 'Steps:         publish the draft, wait for the installer, upload the manifest to update-index, read it back.'
    $answer = Read-Host "Type $Version to publish, anything else to stop"
    if ($answer -cne $Version) { throw "Not confirmed. Nothing was published." }

    # 2. Publish. The Pre-release flag is left as it is.
    gh release edit "v$Version" -R $Repo --draft=false
    if ($LASTEXITCODE -ne 0) { throw "gh release edit failed ($LASTEXITCODE)." }

    # 3. Wait until an installer is really downloadable, so no client sees the index before the files.
    $asset = "https://github.com/$Repo/releases/download/v$Version/LunaDNS-Setup-$Version.exe"
    $ready = $false
    foreach ($i in 1..30) {
        $code = curl.exe -s -L -o NUL -r 0-0 -w '%{http_code}' $asset
        if ($code -in '200', '206') { $ready = $true; break }
        Start-Sleep -Seconds 10
    }
    if (-not $ready) { throw "v$Version is published but $asset is not downloadable yet. The index was NOT updated; rerun this script." }

    # 4. Point the index at the new version.
    gh release upload update-index $manifest -R $Repo --clobber
    if ($LASTEXITCODE -ne 0) { throw "Index upload failed ($LASTEXITCODE). v$Version is published; rerun this script to update the index." }

    # 5. Read the index back the way the app does and verify it.
    $check = Join-Path $dir 'index-check.json'
    curl.exe -s -L -f -o $check "https://github.com/$Repo/releases/download/update-index/update-manifest.json"
    if ($LASTEXITCODE -ne 0) { throw "Could not download the index back ($LASTEXITCODE)." }
    if ((Get-FileHash $check).Hash -ne (Get-FileHash $manifest).Hash) { throw "The public index differs from the manifest just uploaded (CDN cache?). Check again in a minute." }
    dotnet run --project $signer -c Release -- verify-release $check --version $Version
    if ($LASTEXITCODE -ne 0) { throw "The public index does not verify ($LASTEXITCODE)." }
    Write-Host "v$Version is published and the update index points at it."
}
finally {
    Remove-Item -Recurse -Force $dir
}
