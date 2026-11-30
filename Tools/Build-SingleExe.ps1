<#
.SYNOPSIS
    Builds ThirdPartyTool (Release) and packs it into ONE exe: publish\single\ThirdPartyTool.exe.

.DESCRIPTION
    The Release folder (same files as Publish-Release.ps1 puts in the update zip, without *.pdb and
    the XML docs of the DLLs) is embedded in a small launcher (Tools\SingleExeLauncher.cs). On the first
    start the launcher unpacks it to %LOCALAPPDATA%\BLogic\ThirdPartyTool\<version>_<build id>\ and then
    always runs ThirdPartyTool.exe from there (UAC prompt as usual), so config, logs and the GitHub
    self-update work as in the normal install. A new build unpacks into a new folder.

.EXAMPLE
    .\Tools\Build-SingleExe.ps1
.EXAMPLE
    .\Tools\Build-SingleExe.ps1 -SkipBuild
#>
param(
    [switch] $SkipBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'ThirdPartyTool\ThirdPartyTool.csproj'
$binDir = Join-Path $root 'ThirdPartyTool\bin\Release'
$exe = Join-Path $binDir 'ThirdPartyTool.exe'
$icon = Join-Path $root 'ThirdPartyTool\Icon_Tool.ico'
$launcherSource = Join-Path $PSScriptRoot 'SingleExeLauncher.cs'
$outDir = Join-Path $root 'publish\single'
$outExe = Join-Path $outDir 'ThirdPartyTool.exe'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }

if (-not $SkipBuild) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'MSBuild not found (Visual Studio with MSBuild is required).' }
    & $msbuild $project /t:Rebuild /p:Configuration=Release /p:Platform=AnyCPU /v:minimal /nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed (exit code $LASTEXITCODE)." }
}
if (-not (Test-Path $exe)) { throw "$exe not found. Build Release first." }
$version = [Reflection.AssemblyName]::GetAssemblyName($exe).Version.ToString()

$work = Join-Path ([IO.Path]::GetTempPath()) ("ThirdPartyTool_single_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force $work | Out-Null
try {
    # ---- payload.zip: the Release folder ----
    $binFull = (Resolve-Path $binDir).Path.TrimEnd('\') + '\'
    $files = Get-ChildItem $binDir -Recurse -File | Where-Object {
        $rel = $_.FullName.Substring($binFull.Length)
        $isDllDoc = $_.Extension -eq '.xml' -and (Test-Path ([IO.Path]::ChangeExtension($_.FullName, '.dll')))
        -not ($rel -like 'Logs\*' -or $_.Extension -eq '.pdb' -or $_.Name -like '*.vshost*' -or $_.Name -like '*.update-old' -or $isDllDoc)
    }
    $payload = Join-Path $work 'payload.zip'
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open($payload, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in $files) {
            $entryName = $f.FullName.Substring($binFull.Length).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose() }

    # ---- launcher ----
    $source = Join-Path $work 'SingleExeLauncher.cs'
    [IO.File]::WriteAllText($source, ([IO.File]::ReadAllText($launcherSource)).Replace('__VERSION__', $version), (New-Object Text.UTF8Encoding $false))
    New-Item -ItemType Directory -Force $outDir | Out-Null
    $cscArgs = @('/nologo', '/target:winexe', '/optimize+', '/platform:anycpu', "/out:$outExe", "/win32icon:$icon",
        "/resource:$payload,payload.zip", '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
        '/r:System.Windows.Forms.dll', $source)
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "Launcher compile failed (exit code $LASTEXITCODE)." }
}
finally {
    Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}

$item = Get-Item $outExe
Write-Host "Single exe $version -> $outExe" -ForegroundColor Green
Write-Host ("  {0} files packed, {1} MB, sha256 {2}" -f $files.Count, [math]::Round($item.Length / 1MB, 1), (Get-FileHash $outExe -Algorithm SHA256).Hash.ToLowerInvariant())
