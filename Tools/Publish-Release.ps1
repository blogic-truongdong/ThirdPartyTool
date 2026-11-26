<#
.SYNOPSIS
    Builds ThirdPartyTool (Release), packs it and publishes it as a GitHub release that the
    installed tools pick up on their next start.

.DESCRIPTION
    The version comes from ThirdPartyTool\Properties\AssemblyInfo.cs (AssemblyVersion) - raise it first.
    Output in publish\<version>\ :
        ThirdPartyTool-<version>.zip   everything in bin\Release except Logs, *.pdb, *.vshost*
        version.json                   version, zip name, SHA-256, mandatory flag, release notes
    With a token (-Token or $env:GITHUB_TOKEN, needs "contents: write" on the repo) the script creates
    release v<version> on the current commit and uploads both files. Without a token it prints the manual steps.

    The tools read releases/latest/download/version.json, so a draft or pre-release is NOT offered to them.

    Run it from a PowerShell prompt (& .\Tools\Publish-Release.ps1 ...): with "powershell -File" the
    -Notes list arrives as one string.

.EXAMPLE
    .\Tools\Publish-Release.ps1 -Notes "Auto update from GitHub", "Refund by quantity"
.EXAMPLE
    .\Tools\Publish-Release.ps1 -Notes "Fix settle batch" -Mandatory -Draft
#>
param(
    [string[]] $Notes = @(),
    [switch] $Mandatory,
    [switch] $Draft,
    [switch] $SkipBuild,
    [string] $Token = $env:GITHUB_TOKEN,
    [string] $Repo = 'blogic-truongdong/ThirdPartyTool'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'ThirdPartyTool\ThirdPartyTool.csproj'
$binDir = Join-Path $root 'ThirdPartyTool\bin\Release'
$exe = Join-Path $binDir 'ThirdPartyTool.exe'

if (-not $SkipBuild) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'MSBuild not found (Visual Studio with MSBuild is required).' }
    & $msbuild $project /t:Rebuild /p:Configuration=Release /p:Platform=AnyCPU /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed (exit code $LASTEXITCODE)." }
}

if (-not (Test-Path $exe)) { throw "$exe not found. Build Release first." }
$version = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString()
$tag = "v$version"
$outDir = Join-Path $root "publish\$version"
$stage = Join-Path $outDir 'stage'
$zipName = "ThirdPartyTool-$version.zip"
$zipPath = Join-Path $outDir $zipName
$manifestPath = Join-Path $outDir 'version.json'

if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

# Copy the release output, leaving out logs, debug symbols and files left by an earlier update.
$binFull = (Resolve-Path $binDir).Path.TrimEnd('\') + '\'
Get-ChildItem $binDir -Recurse -File | Where-Object {
    $rel = $_.FullName.Substring($binFull.Length)
    -not ($rel -like 'Logs\*' -or $_.Extension -eq '.pdb' -or $_.Name -like '*.vshost*' -or $_.Name -like '*.update-old')
} | ForEach-Object {
    $rel = $_.FullName.Substring($binFull.Length)
    $target = Join-Path $stage $rel
    New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
    Copy-Item $_.FullName $target
}

# Entry names with '/' (ZipFile.CreateFromDirectory under Windows PowerShell 5.1 writes '\').
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$stageFull = (Resolve-Path $stage).Path.TrimEnd('\') + '\'
$zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    Get-ChildItem $stage -Recurse -File | ForEach-Object {
        $entryName = $_.FullName.Substring($stageFull.Length).Replace('\', '/')
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $_.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
} finally { $zip.Dispose() }
Remove-Item $stage -Recurse -Force

$sha256 = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest = [ordered]@{
    version   = $version
    date      = (Get-Date -Format 'MM/dd/yyyy')
    package   = $zipName
    sha256    = $sha256
    mandatory = [bool]$Mandatory
    notes     = @($Notes)
}
# UTF-8 without BOM.
[IO.File]::WriteAllText($manifestPath, ($manifest | ConvertTo-Json -Depth 3), (New-Object Text.UTF8Encoding $false))

Write-Host "Packed $version -> $outDir" -ForegroundColor Green
Write-Host "  $zipName  ($([math]::Round((Get-Item $zipPath).Length / 1MB, 1)) MB, sha256 $sha256)"
Write-Host "  version.json"

if (-not $Token) {
    Write-Host ''
    Write-Host 'No GitHub token, so nothing was published. To publish by hand:' -ForegroundColor Yellow
    Write-Host "  1. https://github.com/$Repo/releases/new  ->  tag $tag"
    Write-Host "  2. Attach $zipName and version.json from $outDir"
    Write-Host '  3. Publish release (not draft / pre-release), so it becomes "Latest".'
    return
}

$commit = (git -C $root rev-parse HEAD).Trim()
if (-not (git -C $root branch -r --contains $commit)) {
    throw "Commit $commit is not pushed to GitHub yet. Push it first, then run again with -SkipBuild."
}

[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$headers = @{
    Authorization          = "Bearer $Token"
    Accept                 = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
    'User-Agent'           = 'ThirdPartyTool-Publish'
}

$existing = $null
try { $existing = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$Repo/releases/tags/$tag" } catch { }
if ($existing) { throw "Release $tag already exists: $($existing.html_url). Raise AssemblyVersion first." }

$body = @{
    tag_name         = $tag
    target_commitish = $commit
    name             = "ThirdPartyTool $version"
    body             = (($Notes | ForEach-Object { "- $_" }) -join "`n")
    draft            = [bool]$Draft
    prerelease       = $false
} | ConvertTo-Json
$release = Invoke-RestMethod -Method Post -Headers $headers -ContentType 'application/json; charset=utf-8' `
    -Uri "https://api.github.com/repos/$Repo/releases" -Body ([Text.Encoding]::UTF8.GetBytes($body))

$uploadBase = $release.upload_url -replace '\{.*\}$', ''
foreach ($file in @($zipPath, $manifestPath)) {
    $name = Split-Path $file -Leaf
    $type = if ($name -like '*.zip') { 'application/zip' } else { 'application/json' }
    Invoke-RestMethod -Method Post -Headers $headers -ContentType $type -InFile $file `
        -Uri "$($uploadBase)?name=$([Uri]::EscapeDataString($name))" | Out-Null
    Write-Host "  uploaded $name"
}

Write-Host ''
if ($Draft) {
    Write-Host "Draft created: $($release.html_url) - publish it on GitHub to offer it to the tools." -ForegroundColor Yellow
} else {
    Write-Host "Published: $($release.html_url)" -ForegroundColor Green
}
