# Endfield extraction

This fork maintains the Endfield asset exporter based on [Variante's Endfield branch](https://github.com/Variante/AnimeStudio/tree/endfield) for `endfield_research_kit`. Use `main` for exporter updates in the private fork. The [Endfield decompiled corpus pipeline](https://github.com/Personal-Stuffs-johnmart19/endfield-decompiled/blob/main/docs/PIPELINE.md) owns release-specific extraction inputs, corpus outputs, and verification receipts.

## Build the CLI

Run from the repository root with the .NET 10 SDK.

```powershell
dotnet build AnimeStudio.CLI/AnimeStudio.CLI.csproj -c Release -f net8.0-windows
```

The CLI and GUI target .NET 8, 9, and 10. Use the matching Windows x64 runtime. The patcher targets .NET 10. See the [general build instructions](../README.md#building) for native x64 libraries and release packaging.

The `endfield_research_kit` build helper targets `net9.0-windows` when it uses this checkout as `tools/AnimeStudio`. The Endfield corpus pipeline uses `AnimeStudio.CLI\bin\Release\net8.0-windows\AnimeStudio.CLI.exe`.

The [Windows build workflow](../.github/workflows/build.yml) compiles the .NET 8 CLI on pushes to `main`. It also packages the existing .NET 9 and .NET 10 builds.

## Portable Windows release

Download `AnimeStudio-Endfield-<tag>-win-x64.zip` and its `.zip.sha256` from the private repository's [Releases page](https://github.com/Personal-Stuffs-johnmart19/endfield-animestudio/releases). Check the SHA-256 and extract the complete ZIP to a new folder. Run `GUI/AnimeStudio.GUI.exe` for the desktop app or `CLI/AnimeStudio.CLI.exe --help` from a terminal. Each app folder includes its own .NET 10 runtime and x64 Windows libraries.

The release is opt-in. In **Actions → Build → Run workflow**, select `main` and enter a new `vX.Y.Z` release tag, such as `v1.1.0`. A blank tag runs ordinary CI. The portable job runs after the existing CI build. It extracts the ZIP into a fresh directory, verifies the x64 app hosts and bundled files, and runs CLI help commands without opening the GUI. It then creates the tag at the tested commit and attaches the ZIP and checksum. If a publication fails after creating a tag or draft, inspect that state before choosing another tag.

To build and verify the same package from a checkout with a .NET 10 SDK, use a fresh output directory. The archive contains `release-build.json` with the source commit, SDK, bundled runtime versions and native library hashes. To reproduce a published package, check out its commit and select the recorded SDK explicitly with `-SdkVersion`.

```powershell
./build-portable.ps1 -Tag v1.1.0 -OutputDirectory ./dist/portable-v1.1.0
```

## Index and dump resources

The corpus pipeline passes `Endfield_Data\Persistent` as the primary source and `Endfield_Data\StreamingAssets` as the fallback. Set the game path and choose a fresh staging directory for the output.

```powershell
$cli = '.\AnimeStudio.CLI\bin\Release\net8.0-windows\AnimeStudio.CLI.exe'
$gameData = 'D:\Games\Endfield\Endfield_Data'
$persistent = Join-Path $gameData 'Persistent'
$streaming = Join-Path $gameData 'StreamingAssets'
$work = Join-Path $env:TEMP ('endfield-export-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

& $cli vfs-index -s $persistent --fallback-assets $streaming -b table -b json-data -b lua -o (Join-Path $work 'resources-vfs-index.json')
& $cli dump -s $persistent --fallback-assets $streaming -b table -b json-data -b lua -o (Join-Path $work 'resources-dump')
& $cli vfs-index -s $persistent --fallback-assets $streaming -b bundle -b initial-bundle --jsonl -o (Join-Path $work 'story-current-vfs-index.jsonl')
```

Use `--verify-md5` when checking raw chunks and decrypted file payloads. For a complete corpus refresh, use the corpus pipeline to bind the exported resources and story TextAssets to their release and record verification results.

The exporter supports VFS v5 tags, bounded failure diagnostics, deterministic object indexes, and signed SparkBuffer `Long` map values. Plain UTF-8 documents in Lua blocks retain their original filenames and bytes. The JSON exporter preserves the base64 `m_Script` for the `factory_data` TextAsset and emits `m_ScriptText` with `m_ScriptTextEncoding` set to `gbk` when the decoded text round-trips to the original bytes.

## Verified 1.7.2 inputs

The [v1.1.0 portable CLI](https://github.com/Personal-Stuffs-johnmart19/endfield-animestudio/releases/tag/v1.1.0) extracted 52 selected tables with `--verify-md5` from the local VFS 29026241 install. All 11 Wiki tables and five other catalog inputs matched the research database's source hashes byte for byte.

For VFS 29026241, logical resource release `12026241-3`, the corpus pipeline records resource extraction at AnimeStudio commit `7dc9d96c0ca5669106871475f465ce23f300b9e4`. The subsequent story and `factory_data` export used commit `9ff7a69a9ea797589741788edd4e9175b6ebb6e6` and managed `AnimeStudio.CLI.dll` SHA-256 `630f735c868452c6ac244c7fb1ca3d5618cb84a4e4e12e6577f35b5707380764`. See the [verified extraction record](https://github.com/Personal-Stuffs-johnmart19/endfield-decompiled/blob/main/docs/PIPELINE.md#verified-172-extraction).
