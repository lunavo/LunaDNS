<#
Ký update-manifest.json cho Release nháp vX.Y.Z (spec 0.15.0). Chạy trên máy PO, KHÔNG chạy trên CI.
  ./build/sign-release.ps1 -Version 0.15.0
Tải asset bằng gh, DomainListSigner sign-release tự băm lại và hỏi mật khẩu khoá, rồi đính manifest vào Release. Không Publish.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [string]$Key = (Join-Path $HOME '.lunadns/release-2026a.pem'),
    [string]$KeyId = 'release-2026a'
)
$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Phiên bản '$Version' không phải X.Y.Z." }
$dir = Join-Path ([IO.Path]::GetTempPath()) ("lunadns-sign-$Version-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $dir | Out-Null
try {
    gh release download "v$Version" --dir $dir --pattern 'SHA256SUMS*.txt' --pattern '*.exe' --pattern '*.zip' --pattern '*.dmg'
    if ($LASTEXITCODE -ne 0) { throw "gh release download lỗi ($LASTEXITCODE)." }
    $out = Join-Path $dir 'update-manifest.json'
    dotnet run --project (Join-Path $PSScriptRoot '../tools/DomainListSigner') -c Release -- sign-release --key $Key --key-id $KeyId --dir $dir --version $Version --out $out
    if ($LASTEXITCODE -ne 0) { throw "sign-release lỗi ($LASTEXITCODE)." }
    gh release upload "v$Version" $out --clobber
    if ($LASTEXITCODE -ne 0) { throw "gh release upload lỗi ($LASTEXITCODE)." }
    Write-Host "Đã đính update-manifest.json vào v$Version. Kiểm lại rồi bấm Publish trên GitHub."
}
finally {
    Remove-Item -Recurse -Force $dir
}
