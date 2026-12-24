<#
Publish draft release vX.Y.Z and point the update index at it. Run on the maintainer's machine, never on CI,
and only after sign-release.ps1 has attached update-manifest.json to the draft.
  ./build/publish-release.ps1 -Version 0.17.0
Needs the fixed release "update-index" to exist (one time: gh release create update-index --prerelease ...; see docs/dev/releasing.md).
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Repo = 'lunavo/LunaDNS'
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not X.Y.Z." }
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
