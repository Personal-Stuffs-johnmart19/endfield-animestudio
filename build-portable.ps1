[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^v[0-9]+\.[0-9]+\.[0-9]+$')][string]$Tag,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidatePattern('^10\.0\.[0-9]+$')][string]$SdkVersion
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$sourceCommit = git -C $repo rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $sourceCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot identify the source commit.' }
$sourceDate = git -C $repo show -s --format=%cI $sourceCommit
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the source commit timestamp.' }

if (-not $SdkVersion) {
    $installed = dotnet --list-sdks
    if ($LASTEXITCODE -ne 0) { throw 'Cannot list installed .NET SDKs.' }
    $versions = foreach ($line in $installed) {
        if ($line -match '^(10\.0\.[0-9]+) ') { [version]$Matches[1] }
    }
    $SdkVersion = [string]($versions | Sort-Object -Descending | Select-Object -First 1)
    if (-not $SdkVersion) { throw 'Install a stable .NET 10 SDK to build the portable release.' }
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $output) { throw "Choose a new output directory. Already exists: $output" }
$work = Join-Path $output '.work'
$package = Join-Path $work 'package'
New-Item -ItemType Directory -Path $package -Force | Out-Null
@{ sdk = @{ version = $SdkVersion; rollForward = 'disable' } } | ConvertTo-Json |
    Set-Content -LiteralPath (Join-Path $work 'global.json') -Encoding utf8

Push-Location -LiteralPath $work
try {
    foreach ($app in 'CLI', 'GUI') {
        $project = Join-Path $repo "AnimeStudio.$app/AnimeStudio.$app.csproj"
        $published = Join-Path $package $app
        dotnet publish $project -c Release -f net10.0-windows -r win-x64 --self-contained true `
            --artifacts-path (Join-Path $work 'build') --output $published --disable-build-servers -m:1 `
            -p:ContinuousIntegrationBuild=true
        if ($LASTEXITCODE -ne 0) { throw "Portable $app publish failed ($LASTEXITCODE)." }

    }
} finally {
    Pop-Location
}

$nativeFiles = git -C $repo ls-files -- 'AnimeStudio.Libraries/*.dll'
if ($LASTEXITCODE -ne 0 -or -not $nativeFiles) { throw 'Cannot enumerate the tracked native libraries.' }
$nativeHashes = [ordered]@{}
foreach ($file in $nativeFiles) {
    $nativeHashes[[IO.Path]::GetFileName($file)] = (Get-FileHash -LiteralPath (Join-Path $repo $file)).Hash.ToLowerInvariant()
}

$frameworks = [ordered]@{}
foreach ($app in 'CLI', 'GUI') {
    $configPath = Join-Path $package "$app/AnimeStudio.$app.runtimeconfig.json"
    $config = (Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json).runtimeOptions
    $bundled = $config.includedFrameworks
    if ($config.tfm -cne 'net10.0' -or $config.framework -or $config.frameworks -or
        'Microsoft.NETCore.App' -notin $bundled.name -or
        ($app -eq 'GUI' -and 'Microsoft.WindowsDesktop.App' -notin $bundled.name)) {
        throw "$app does not include its required .NET frameworks."
    }
    $frameworks[$app] = $bundled
}
[ordered]@{
    release_tag = $Tag
    source_commit = $sourceCommit
    sdk = $SdkVersion
    target = 'win-x64'
    frameworks = $frameworks
    native_sha256 = $nativeHashes
    third_party = [ordered]@{ cpp2il = (Get-Content -LiteralPath (Join-Path $PSScriptRoot 'ThirdParty/Cpp2IL/UPSTREAM.json') -Raw | ConvertFrom-Json) }
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $package 'release-build.json') -Encoding utf8

$zipPath = Join-Path $output "AnimeStudio-Endfield-$Tag-win-x64.zip"
$archive = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
try {
    $timestamp = [DateTimeOffset]::Parse($sourceDate, [Globalization.CultureInfo]::InvariantCulture)
    $files = [string[]](Get-ChildItem -LiteralPath $package -File -Recurse | Select-Object -ExpandProperty FullName)
    [array]::Sort($files, [StringComparer]::Ordinal)
    foreach ($file in $files) {
        $relative = [IO.Path]::GetRelativePath($package, $file).Replace('\', '/')
        $entry = $archive.CreateEntry($relative, 'Optimal')
        $entry.LastWriteTime = $timestamp
        $stream = $entry.Open()
        try {
            $inputStream = [IO.File]::OpenRead($file)
            try { $inputStream.CopyTo($stream) } finally { $inputStream.Dispose() }
        } finally {
            $stream.Dispose()
        }
    }
} finally {
    $archive.Dispose()
}

$unpacked = Join-Path $work 'smoke-test'
[IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $unpacked)
foreach ($app in 'CLI', 'GUI') {
    $appDirectory = Join-Path $unpacked $app
    $appName = "AnimeStudio.$app"
    $required = 'LICENSE', "$appName.exe", "$appName.dll", "$appName.deps.json",
        "$appName.runtimeconfig.json", 'hostfxr.dll', 'hostpolicy.dll', 'coreclr.dll'
    if ($app -eq 'GUI') { $required += 'System.Windows.Forms.dll' }
    foreach ($name in $required) {
        if (-not (Test-Path -LiteralPath (Join-Path $appDirectory $name) -PathType Leaf)) {
            throw "Archive is missing $app/$name."
        }
    }
    $appHost = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes((Join-Path $appDirectory "$appName.exe")))
    if (-not $appHost.Contains("$appName.dll" + [char]0)) { throw "$appName host does not name its managed executable." }

    $appNatives = @($nativeHashes.Keys | Where-Object { $app -eq 'GUI' -or $_ -cne 'AnimeStudio.FMOD.dll' })
    foreach ($name in @("$appName.exe", 'hostfxr.dll') + $appNatives) {
        $path = Join-Path $appDirectory $name
        $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($path))
        try {
            if ($reader.ReadUInt16() -ne 0x5a4d) { throw "$name is not a Windows PE file." }
            $reader.BaseStream.Position = 0x3c
            $reader.BaseStream.Position = $reader.ReadUInt32()
            if ($reader.ReadUInt32() -ne 0x00004550 -or $reader.ReadUInt16() -ne 0x8664) { throw "$name is not Windows x64." }
        } finally {
            $reader.Dispose()
        }
        if ($nativeHashes.Contains($name) -and
            (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant() -cne $nativeHashes[$name]) {
            throw "Archive native library differs from the tracked build: $name"
        }
    }
}

$cli = Join-Path $unpacked 'CLI/AnimeStudio.CLI.exe'
$originalDotnetRoot = $env:DOTNET_ROOT
$originalDotnetRootX64 = $env:DOTNET_ROOT_X64
$env:DOTNET_ROOT = Join-Path $work 'absent-dotnet'
$env:DOTNET_ROOT_X64 = $env:DOTNET_ROOT
Push-Location -LiteralPath (Join-Path $unpacked 'CLI')
try {
    & $cli --help
    if ($LASTEXITCODE -ne 0) { throw 'Unpacked CLI --help failed.' }
    foreach ($command in 'vfs-index', 'dump') {
        $helpText = & $cli $command --help
        if ($LASTEXITCODE -ne 0 -or ($helpText -join "`n") -notmatch '--fallback-assets') {
            throw "Unpacked CLI $command --help failed."
        }
    }
} finally {
    Pop-Location
    $env:DOTNET_ROOT = $originalDotnetRoot
    $env:DOTNET_ROOT_X64 = $originalDotnetRootX64
}

$zipHash = (Get-FileHash -LiteralPath $zipPath).Hash.ToLowerInvariant()
"$zipHash  $([IO.Path]::GetFileName($zipPath))" | Set-Content -LiteralPath "$zipPath.sha256" -Encoding ascii
Write-Host "Verified portable release: $zipPath"
