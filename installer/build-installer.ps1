# Builds installer\Output\larpSync Installer v<version>.exe
#   1. checks GitHub for the newest DCS-gRPC and ACRE2 releases and refreshes installer\payload if they're newer
#   2. publishes the app and the updater (Update larpSync.exe) as self-contained exes into installer\publish
#   3. compiles installer\larpSync.iss with Inno Setup
# Run from anywhere:  powershell -ExecutionPolicy Bypass -File installer\build-installer.ps1

$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$repo = Split-Path $here
$payload = Join-Path $here 'payload'
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Latest($repoName) {
    Invoke-RestMethod "https://api.github.com/repos/$repoName/releases/latest" -Headers @{ 'User-Agent' = 'larpSync-build' }
}

# extracts the zip entries whose path (after an optional top folder) starts with $prefix, keeping their paths
function Extract($zip, $dest, [scriptblock]$keep) {
    $z = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($e in $z.Entries) {
            if ($e.Name -eq '') { continue }
            $rel = & $keep $e.FullName
            if (-not $rel) { continue }
            $out = Join-Path $dest $rel
            New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null
            [IO.Compression.ZipFileExtensions]::ExtractToFile($e, $out, $true)
        }
    } finally { $z.Dispose() }
}

function Refresh($name, $repoName, $folder, [scriptblock]$keep) {
    $r = Latest $repoName
    $tag = $r.tag_name
    $dir = Join-Path $payload $folder
    $stamp = Join-Path $dir 'release.txt'
    if ((Test-Path $stamp) -and ((Get-Content $stamp -Raw).Trim() -eq $tag)) {
        Write-Host "$name $tag already in payload"
        return
    }
    $asset = $r.assets | Where-Object { $_.name -like '*.zip' } | Select-Object -First 1
    Write-Host "$name ${tag}: downloading $($asset.name) ($([math]::Round($asset.size / 1MB)) MB)"
    $zip = Join-Path $env:TEMP $asset.name
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip -Headers @{ 'User-Agent' = 'larpSync-build' }
    if (Test-Path $dir) { Remove-Item $dir -Recurse -Force }
    New-Item -ItemType Directory $dir | Out-Null
    Extract $zip $dir $keep
    Set-Content $stamp $tag
    Remove-Item $zip
}

# DCS-gRPC: Mods\tech\DCS-gRPC and Scripts\... exactly as they go into Saved Games\DCS (no debug symbols)
Refresh 'DCS-gRPC' 'DCS-gRPC/rust-server' 'dcs-grpc' {
    param($p)
    if ($p -match '^(?:[^/]+/)?((?:Mods|Scripts)/.+)$' -and $p -notlike '*.pdb') { $Matches[1] } else { $null }
}

# ACRE2: only the 64-bit TeamSpeak plugin
Refresh 'ACRE2' 'IDI-Systems/acre2' 'acre' {
    param($p)
    if ($p -like '*/plugin/acre2_win64.dll') { 'acre2_win64.dll' } else { $null }
}

# the app and the updater, each one self-contained exe
foreach ($proj in @('larpSync\larpSync\larpSync.csproj', 'larpSync\larpSync.Updater\larpSync.Updater.csproj')) {
    Write-Host "Publishing $proj..."
    dotnet publish (Join-Path $repo $proj) -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
        -p:DebugType=none -p:GenerateDocumentationFile=false -o (Join-Path $here 'publish') -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed: $proj" }
}

# the version: <Version> in larpSync.csproj, so it's only set in one place
$version = ([xml](Get-Content (Join-Path $repo 'larpSync\larpSync\larpSync.csproj'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (-not $version) { throw 'No <Version> in larpSync.csproj' }
Write-Host "Version $version"

# the installer
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe",
          "$env:ProgramFiles\Inno Setup 7\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 7 not found' }
& $iscc /Q "/DAppVersion=$version" (Join-Path $here 'larpSync.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
# larpSync Server for DCS server admins: its own zip next to the installer
Write-Host "Publishing larpSync Server..."
$serverOut = Join-Path $here 'publish-server'
Remove-Item $serverOut -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish (Join-Path $repo 'larpSync\larpSync.Server\larpSync.Server.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:GenerateDocumentationFile=false -o $serverOut -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed: larpSync Server' }
$dcsOut = Join-Path $serverOut 'DCS Saved Games'
New-Item -ItemType Directory -Force $dcsOut | Out-Null
Copy-Item (Join-Path $here 'payload\dcs-grpc\*') $dcsOut -Recurse -Exclude 'release.txt' -Force
New-Item -ItemType Directory -Force (Join-Path $dcsOut 'Scripts\Hooks') | Out-Null
Copy-Item (Join-Path $repo 'dcs\Scripts\Hooks\larpSync-hook.lua') (Join-Path $dcsOut 'Scripts\Hooks')
Copy-Item (Join-Path $repo 'dcs\Scripts\Hooks\larpSync-AutoConnect.lua') (Join-Path $dcsOut 'Scripts\Hooks')
Copy-Item (Join-Path $here 'README-server.txt') $serverOut
$zip = Join-Path $here "Output\larpSync Server v$version.zip"
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $serverOut '*') -DestinationPath $zip

# asks for the password to sign my shit
$ssl = "$env:ProgramFiles\Git\usr\bin\openssl.exe"
$keys = (Get-Content (Join-Path $here 'keypath.txt') -Raw).Trim()
$exe = Join-Path $here "Output\larpSync Installer v$version.exe"
Remove-Item "$exe.sig" -ErrorAction SilentlyContinue
Write-Host "Signing the installer..."
& $ssl dgst -sha256 -sign "$keys\larpsync-private.pem" -out "$exe.sig" $exe
if ($LASTEXITCODE -ne 0) { throw 'Signing failed, wrong password?' }
& $ssl dgst -sha256 -verify "$keys\larpsync-public.pem" -signature "$exe.sig" $exe
if ($LASTEXITCODE -ne 0) { throw 'The signature does not match larpsync-public.pem' }

Get-ChildItem (Join-Path $here 'Output') | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
