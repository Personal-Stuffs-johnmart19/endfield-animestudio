[CmdletBinding()]
param(
    # Where the DLLs are built. Must not exist yet.
    [Parameter(Mandatory)][string]$OutputDirectory,
    # Copy the verified DLLs into AnimeStudio.Libraries and rewrite NATIVE-MANIFEST.json.
    [switch]$Install,
    # MSVC compiler version (folder under VC\Tools\MSVC). Defaults to the toolset's default version.
    [string]$VCToolsVersion,
    # Autodesk FBX SDK root for AnimeStudio.FBXNative. Defaults to FBX_SDK_DIR, then the 2020.3.11
    # install path. When the SDK is absent FBXNative is skipped and stays as committed.
    [string]$FbxSdkDir
)

# Builds the native libraries the managed build and the portable package consume:
# HLSLDecompiler, Ooz, every AnimeStudio.ACL.* variant and, when the Autodesk FBX SDK is installed,
# FBXNative (statically linked against the SDK's -mt libraries). FMOD is a vendor binary and stays
# as committed.

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$sourceCommit = git -C $repo rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $sourceCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot identify the source commit.' }
$nativeSources = @('AnimeStudio.HLSLDecompiler', 'AnimeStudio.Ooz', 'AnimeStudio.ACL', 'AnimeStudio.FBXNative')
git -C $repo diff --quiet HEAD -- @nativeSources
if ($LASTEXITCODE -ne 0) { throw 'Native sources differ from HEAD; commit them first so the manifest names their commit.' }

$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path -LiteralPath $vswhere)) { throw 'vswhere.exe not found; install Visual Studio Build Tools with the C++ workload.' }
# -all also lists instances the installer is still modifying; take the newest that has MSBuild.
# Only VS 2026 Build Tools (version 18) provide the v145 toolset the projects target.
$instance = & $vswhere -all -products * -version '[18.0,19.0)' -sort -format json | ConvertFrom-Json |
    Where-Object { Test-Path -LiteralPath (Join-Path $_.installationPath 'MSBuild\Current\Bin\amd64\MSBuild.exe') } | Select-Object -First 1
$vs = $instance.installationPath
if (-not $vs) { throw 'No Visual Studio 2026 (18.x) installation with MSBuild found; install VS 2026 Build Tools with the C++ workload.' }
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\amd64\MSBuild.exe'
$msvcRoot = Join-Path $vs 'VC\Tools\MSVC'
$installedTools = Get-ChildItem -LiteralPath $msvcRoot -Directory | ForEach-Object { $_.Name } | Sort-Object { [version]$_ } -Descending
# The projects target the v145 toolset (VS 2026 Build Tools). Its default compiler is recorded in
# Microsoft.VCToolsVersion.v145.default.txt; -VCToolsVersion pins another installed compiler.
$platformToolset = 'v145'
if (-not $VCToolsVersion) {
    $defaultFile = Join-Path $vs 'VC\Auxiliary\Build\Microsoft.VCToolsVersion.v145.default.txt'
    if (-not (Test-Path -LiteralPath $defaultFile)) { throw 'The v145 C++ toolset is not installed; install VS 2026 Build Tools with the C++ workload.' }
    $VCToolsVersion = (Get-Content -LiteralPath $defaultFile -Raw).Trim()
}
if ($installedTools -notcontains $VCToolsVersion) { throw "MSVC $VCToolsVersion is not installed under $msvcRoot. Installed: $($installedTools -join ', ')" }
$sdk = (Get-ChildItem -LiteralPath (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\Include') -Directory |
    Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1).Name

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Choose a new output directory. Already exists: $output" }
$out = Join-Path $output 'bin\'
$obj = Join-Path $output 'obj'
New-Item -ItemType Directory -Path $out -Force | Out-Null

$projects = @(
    (Join-Path $repo 'AnimeStudio.HLSLDecompiler/AnimeStudio.HLSLDecompiler.vcxproj'),
    (Join-Path $repo 'AnimeStudio.Ooz/AnimeStudio.Ooz.vcxproj')
) + @(Get-ChildItem (Join-Path $repo 'AnimeStudio.ACL/*/*.vcxproj') | Sort-Object Name | ForEach-Object { $_.FullName })
if (-not $FbxSdkDir) { $FbxSdkDir = $env:FBX_SDK_DIR }
if (-not $FbxSdkDir) { $FbxSdkDir = 'C:\Program Files\Autodesk\FBX\FBX SDK\2020.3.11' }
$fbxSdkVersion = $null
if (Test-Path -LiteralPath (Join-Path $FbxSdkDir 'lib\x64\release\libfbxsdk-mt.lib')) {
    $fbxSdkVersion = Split-Path -Leaf $FbxSdkDir
    $projects += Join-Path $repo 'AnimeStudio.FBXNative/AnimeStudio.FBXNative.vcxproj'
} else {
    Write-Warning "FBX SDK not found at $FbxSdkDir; AnimeStudio.FBXNative.dll stays as committed."
}
foreach ($project in $projects) {
    $name = [IO.Path]::GetFileNameWithoutExtension($project)
    & $msbuild $project /p:Configuration=Release /p:Platform=x64 "/p:OutDir=$out" "/p:IntDir=$obj\$name\" `
        "/p:VCToolsVersion=$VCToolsVersion" "/p:FbxSdkDir=$FbxSdkDir" /warnaserror /m /nologo /v:m
    if ($LASTEXITCODE -ne 0) { throw "$name build failed ($LASTEXITCODE)." }
}

$dlls = Get-ChildItem -LiteralPath $out -Filter 'AnimeStudio.*.dll' | Sort-Object Name
$expected = @($projects | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) + '.dll' }) | Sort-Object
if ((@($dlls.Name) -join '|') -cne ($expected -join '|')) { throw "Unexpected build outputs: $($dlls.Name -join ', ')" }

# Every DLL must load as an x64 module.
foreach ($dll in $dlls) {
    $handle = [IntPtr]::Zero
    if (-not [System.Runtime.InteropServices.NativeLibrary]::TryLoad($dll.FullName, [ref]$handle)) { throw "$($dll.Name) does not load." }
    [System.Runtime.InteropServices.NativeLibrary]::Free($handle)
}

$entries = [ordered]@{}
foreach ($dll in $dlls) { $entries[$dll.Name] = (Get-FileHash -LiteralPath $dll.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
$manifest = [ordered]@{
    format = 'animestudio-native-manifest'
    schemaVersion = 1
    sourceCommit = $sourceCommit
    builtBy = 'build-native.ps1'
    visualStudio = '{0} {1}' -f $instance.displayName, $instance.catalog.productDisplayVersion
    toolchain = 'VS Build Tools {0} / {1}' -f $instance.catalog.productDisplayVersion, $platformToolset
    msbuildToolset = $platformToolset
    msvcToolsVersion = $VCToolsVersion
    windowsSdk = $sdk
    configuration = 'Release|x64'
    libraries = $entries
    fbxSdk = $fbxSdkVersion
    notBuiltHere = [ordered]@{ 'AnimeStudio.FMOD.dll' = 'FMOD Engine vendor binary; kept as committed' }
}
$manifestJson = ($manifest | ConvertTo-Json -Depth 4) -replace "`r`n", "`n"
[IO.File]::WriteAllText((Join-Path $output 'NATIVE-MANIFEST.json'), $manifestJson + "`n", [Text.UTF8Encoding]::new($false))
$entries.GetEnumerator() | ForEach-Object { '{0}  {1}' -f $_.Value, $_.Key }
"MSVC $VCToolsVersion via $platformToolset, Windows SDK $sdk, source $sourceCommit"

if ($Install) {
    $libraries = Join-Path $repo 'AnimeStudio.Libraries'
    foreach ($dll in $dlls) { Copy-Item -LiteralPath $dll.FullName -Destination (Join-Path $libraries $dll.Name) -Force }
    Copy-Item -LiteralPath (Join-Path $output 'NATIVE-MANIFEST.json') -Destination (Join-Path $libraries 'NATIVE-MANIFEST.json') -Force
    "Installed into $libraries; run the test programs before committing."
}
