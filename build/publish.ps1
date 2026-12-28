# Builds the Windows release of DiskScope (self-contained, one .exe).
#
#   pwsh build/publish.ps1
#
# Output: publish/DiskScope-<version>-win-x64.zip
#
# The version comes from DISKSCOPE_VERSION when it is set (a leading "v" is dropped, so a tag such as v1.2.0
# can be passed as it is), otherwise from <Version> in Directory.Build.props. CI sets it from the release tag.
#
# Code signing (optional): with SIGN_PFX_BASE64 (the certificate as a Base64 .pfx) and SIGN_PFX_PASSWORD set,
# DiskScope.exe is signed with signtool from the Windows SDK and checked before it is zipped.
# SIGN_TIMESTAMP_URL overrides the time stamp server. Without them the build is unsigned.
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish'
$rid = 'win-x64'
$stage = Join-Path $out "$rid/DiskScope"
$project = Join-Path $root 'src/DiskScope/DiskScope.csproj'
$version = "$env:DISKSCOPE_VERSION" -replace '^v', ''
if (-not $version) {
    [xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
    $version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
}
if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw "'$version' is not a version such as 1.2.0" }
Write-Host "Version $version"

if (Test-Path (Join-Path $out $rid)) { Remove-Item -Recurse -Force (Join-Path $out $rid) }
dotnet publish $project -c Release -r $rid --self-contained true `
    -p:Version=$version `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=embedded `
    -p:EnableCompressionInSingleFile=true `
    -o $stage
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
# Native libraries ship their own debug symbols; users do not need them.
Get-ChildItem $stage -Filter *.pdb | Remove-Item
Copy-Item (Join-Path $root 'README.md') $stage
if (Test-Path (Join-Path $root 'LICENSE')) { Copy-Item (Join-Path $root 'LICENSE') (Join-Path $stage 'LICENSE.txt') }

$exe = Join-Path $stage 'DiskScope.exe'
$pfx = $null
try {
    if ($env:SIGN_PFX_BASE64) {
        $pfx = Join-Path ([IO.Path]::GetTempPath()) ("diskscope-sign-" + [Guid]::NewGuid().ToString('N') + ".pfx")
        [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:SIGN_PFX_BASE64))
        $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue |
            Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
        if (-not $signtool) { throw "signtool.exe not found; install the Windows SDK" }
        $timestamp = if ($env:SIGN_TIMESTAMP_URL) { $env:SIGN_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }
        & $signtool sign /fd SHA256 /td SHA256 /tr $timestamp /f $pfx /p $env:SIGN_PFX_PASSWORD $exe
        if ($LASTEXITCODE -ne 0) { throw "signing failed" }
        & $signtool verify /pa $exe
        if ($LASTEXITCODE -ne 0) { throw "the signature does not verify" }
        Write-Host "Signed: $exe"
    }
    else {
        Write-Host "Not signed (SIGN_PFX_BASE64 is not set). Windows SmartScreen will warn on first start."
    }

    $zip = Join-Path $out "DiskScope-$version-$rid.zip"
    if (Test-Path $zip) { Remove-Item $zip }
    Compress-Archive -Path $stage -DestinationPath $zip
    Write-Host "-> $zip"
}
finally {
    if ($pfx) { Remove-Item $pfx -ErrorAction SilentlyContinue }
}
