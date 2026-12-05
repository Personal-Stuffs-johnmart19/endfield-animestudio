# Endfield extraction

Maintainers: the [handbook](HANDBOOK.md) explains the design, rules, known issues and improvement backlog.

This fork maintains the Endfield asset exporter based on [Variante's Endfield branch](https://github.com/Variante/AnimeStudio/tree/endfield) for `endfield_research_kit`. Use `main` for exporter updates in the private fork. The [Endfield decompiled corpus pipeline](https://github.com/Personal-Stuffs-johnmart19/endfield-decompiled/blob/main/docs/PIPELINE.md) owns release-specific extraction inputs, corpus outputs, and verification receipts.

## Build the CLI

Run from the repository root with the .NET 10 SDK.

```powershell
dotnet build AnimeStudio.CLI/AnimeStudio.CLI.csproj -c Release -f net8.0-windows
```

The CLI and GUI target .NET 8, 9, and 10. Use the matching Windows x64 runtime. The patcher targets .NET 10. See the [general build instructions](../README.md#building) for native x64 libraries and release packaging.

The `endfield_research_kit` build helper targets `net9.0-windows` when it uses this checkout as `tools/AnimeStudio`. The Endfield corpus pipeline uses `AnimeStudio.CLI\bin\Release\net8.0-windows\AnimeStudio.CLI.exe`.

Use the local build above for development. The [Windows build workflow](../.github/workflows/build.yml) runs on manual dispatch, compiles the .NET 8 CLI, and packages the .NET 9 and .NET 10 builds.

## Portable Windows release

Download `AnimeStudio-Endfield-<tag>-win-x64.zip` and its `.zip.sha256` from the private repository's [Releases page](https://github.com/Personal-Stuffs-johnmart19/endfield-animestudio/releases). Check the SHA-256 and extract the complete ZIP to a new folder. Run `GUI/AnimeStudio.GUI.exe` for the desktop app or `CLI/AnimeStudio.CLI.exe --help` from a terminal. Each app folder includes its own .NET 10 runtime and x64 Windows libraries.

The release is opt-in. In **Actions → Build → Run workflow**, select `main` and enter a new `vX.Y.Z` release tag, such as `v1.1.0`. A blank tag runs ordinary CI. The portable job runs after the existing CI build. It extracts the ZIP into a fresh directory, verifies the x64 app hosts and bundled files, and runs CLI help commands without opening the GUI. It then creates the tag at the tested commit and attaches the ZIP and checksum. If a publication fails after creating a tag or draft, inspect that state before choosing another tag.

To build and verify the same package from a checkout with a .NET 10 SDK, use a fresh output directory. The archive contains `release-build.json` with the source commit, SDK, bundled runtime versions and native library hashes. To reproduce a published package, check out its commit and select the recorded SDK explicitly with `-SdkVersion`.

```powershell
./build-portable.ps1 -Tag v1.1.0 -OutputDirectory ./dist/portable-v1.1.0
```

## Index and dump resources

The corpus pipeline passes `Endfield_Data\Persistent` as the primary source and `Endfield_Data\StreamingAssets` as the fallback. Set the game path and choose a fresh staging directory for the output.

`<GameDir>` below is the game folder, the one that contains `Endfield_Data` and `GameAssembly.dll`. The GRYPHLINK launcher installs the game under its own `games` folder by default (`C:\Program Files\GRYPHLINK\games\Arknights Endfield` unless the launcher was installed elsewhere), and the game can be moved. The GUI asks for the folder, remembers the last one, and suggests installs it finds through the launchers' uninstall records; it accepts any folder with the right contents.

```powershell
$cli = '.\AnimeStudio.CLI\bin\Release\net8.0-windows\AnimeStudio.CLI.exe'
$gameData = Join-Path '<GameDir>' 'Endfield_Data'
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

### Extract the whole VFS

`vfs-extract` writes every logical file of every block directory on disk in one run. It reads the block list from the directories themselves, so a block type that AnimeStudio does not know is still extracted byte for byte under `Unknown_<id>_<hash>` and counted as unknown.

```powershell
& $cli vfs-extract -s $persistent --fallback-assets $streaming --verify-md5 -o (Join-Path $work 'vfs')
```

| Block types | Output |
| --- | --- |
| Table | SparkBuffer JSON under `Table/Table/<name>.json` |
| Lua | Decrypted Lua source; plain UTF-8 documents keep their bytes |
| Video, AuditVideo | MP4 through ffmpeg; without ffmpeg, the demuxed video (`.ivf`, `.m2v` or `.h264`) and audio (`.hca`, `.adx`) streams |
| Audio blocks (Init, main, Audit, Hotfix and the four voice languages) | `<pck>.unpacked/` with decrypted `.bnk` banks and `.wem`/`.plug` media named by Wwise ID |
| ExtendData, InitialExtendData | `CompressData.bin.records/<index>.json`; other files byte for byte |
| BundleManifest | JSON with Unity asset paths, bundle names and dependencies |
| Every other block, including Bundle, JsonData, Streaming, IV, Terrain, IFixPatchOut and JsonLip | Byte-exact payload at its VFS path |

ffmpeg is optional and is not bundled. AnimeStudio looks for it in `ANIMESTUDIO_FFMPEG`, next to the CLI, on `PATH`, and in the per-user WinGet folders (`winget install Gyan.FFmpeg.Essentials`). Without ffmpeg it logs one warning and writes the elementary streams instead.

A file whose decoder rejects it is still written byte for byte, and the error goes to the failure list. Add `--keep-containers` to keep the original `.pck`, table or CompressData file next to the decoded output. Add `--block-hash` to limit a run to specific block directories.

To select bundles by their Unity asset paths, repeat `--asset-path-regex` with the paths you want. The command resolves those paths through the same installation's bundle manifest. The GUI exposes the option under **Command-line tools > Extract VFS blocks**. Use **Export Unity assets** with **Convert** and the **MonoBehaviour** type to read guide definitions from the extracted bundles.

```powershell
& $cli vfs-extract -s $persistent --fallback-assets $streaming --verify-md5 -o (Join-Path $work 'guide-bundles') --asset-path-regex '^assets/beyond/dynamicassets/gameplay/guide/.*\.asset$'
```

The run state lives in `<output>/_extract/`. `ledger.jsonl` records each finished file and its output sizes. A rerun reuses entries whose files still exist at those sizes. The journal is bound to the VFS metadata, tool build, ffmpeg selection, and extraction options. Use a fresh output directory for a legacy journal or changed inputs. `failures.jsonl` lists unresolved read, missing-file, and decoder failures from the selected blocks. `summary.json` reports the decoder and coverage per block, with resumed results included in the decoded and raw totals. Exit code 2 means some content was missing, unreadable, or retained raw because its decoder failed.

The Windows 1.7.2 JsonData block contains 39,195 MemoryPack files, 3,932 text JSON files, and 80 StringPool files. `vfs-extract` preserves their bytes. `memorypack-decode` converts the binary records using the client's IL2CPP metadata and leaves the text JSON in the VFS output.

## Managed code (IL2CPP) and MemoryPack data

`il2cpp-dump` runs the vendored Cpp2IL over the game folder `<GameDir>` (the folder that contains `Endfield_Data` and `GameAssembly.dll`), or over a `GameAssembly.dll` or `libil2cpp.so` with `--metadata` when the metadata is elsewhere. It needs no .NET 9 runtime of its own: Cpp2IL is built into the CLI and GUI.

```powershell
& $cli il2cpp-dump '<GameDir>' -o (Join-Path $work 'il2cpp')
& $cli memorypack-decode (Join-Path $work 'vfs\JsonData\Data\Json') --schema (Join-Path $work 'il2cpp\memorypack-schema.json') -o (Join-Path $work 'json-decoded')
```

| Output | Content |
| --- | --- |
| `DummyDll/` | Stub assemblies with types, fields and attributes. Use them as the Assembly Folder for MonoBehaviour fields. |
| `il2cpp-map.json` | Every type definition with its assembly, sizes, fields (offsets) and methods (token, RVA, VA, signature). |
| `memorypack-schema.json` | MemoryPack mirrors with members and parents, union tag tables, enum underlying types, struct layouts. |
| `cs/`, `isil/` | With `--outputs all` (or `cs`, `isil`): diffable C# and per-type ISIL. ISIL takes much longer. |
| `dump-manifest.json` | Input hashes, Cpp2IL commit, counts, CodeRegistration/MetadataRegistration, timings. |

Endfield 1.7.2 uses a reordered 92-byte v29 type definition record; Cpp2IL detects it from the image table. The Android build wraps `global-metadata.dat` (header words 2..67 XOR `0x66666666`, bytes 4096..20479 of every 64 KiB block XOR `0x66`); `il2cpp-dump` unwraps it in memory. On the 1.7.2 Android capture the metadata loads and Cpp2IL locates both registration tables. Native initialization then fails when Cpp2IL reads the generic adjustor-thunk array using indices from its interpretation of the generic method records. Some of those indices exceed the entire remaining ELF file. Use the Windows build for the managed dump until the ARM64 records are understood.

On the 1.7.2 install (GameAssembly SHA-256 `c4bc24d4…`), the default dump takes about 50 s and 3 GB of memory. It reads 62,019 types, 482,012 methods and 333,657 fields from 168 assemblies, finds CodeRegistration `0x18c6a0b90` and MetadataRegistration `0x18c6a0f20`, and matches the corpus: all 451,271 method addresses the corpus resolves, plus 30,741 shared generic bodies the corpus leaves at 0; all field offsets except 21 static `<PrivateImplementationDetails>` data fields. The schema has 5,134 mirrors and 855 unions with 7,522 tags, identical to `databases/memorypack.sqlite` (one tag inferred by elimination, as in the corpus). `memorypack-decode` decodes all 39,195 binary JsonData files exactly, and every output equals the corpus `DataDecoded` JSON. The JsonLip blocks are MemoryPack too (`LipSyncRawDataCriware`); pass the JsonData StringPool with `--string-pool`. All 22,782 English lip-sync files decode exactly.

### In the GUI

The **Endfield** menu holds the same tools. Each asks for the game folder once per session, starting at the folder used last time or at an install found in the launchers' uninstall records.

- **Packages and downloads** lists, diffs and downloads everything the public launcher and resource servers offer (see [Packages and downloads](#packages-and-downloads)). Finished AnimeStudio downloads open in the VFS browser.
- **Browse game data (VFS)** lists every block and logical file. Selecting a file previews it decoded: tables and CompressData as JSON, Lua as source, JsonData and lip sync as MemoryPack JSON (with a managed dump open), other files as text or hex. *Open chunk in asset list* loads a bundle chunk into the main window; *Export selected* writes decoded files (videos as MP4 with ffmpeg).
- **Dump managed code (Cpp2IL)** runs `il2cpp-dump` in the background with progress, and opens the result. *Open managed dump* reopens an earlier one; the last one is reopened at start.
- **Code browser** lists assemblies, namespaces and types with field offsets, method RVAs and addresses, and the C# and ISIL of a dump made with those outputs. Search by type, member name or address.
- MonoBehaviour previews name the script class and assembly and say whether the fields came from the bundle's type tree or the dump's dummy assemblies.
- **Decompile game** opens the Windows extraction workflow. Choose an installation or extracted package, an output folder and the content to process. **C# declarations** and **ISIL method bodies** add the corresponding Cpp2IL outputs. Gameplay and lip-sync JSON includes its managed-code and VFS prerequisites. **Scene and streaming data** decodes the DynamicStreaming and Streaming FlatBuffers and **Terrain maps** converts the terrain tiles to PNG (see [Scene, streaming and terrain data](#scene-streaming-and-terrain-data)). **Metadata file** accepts a separate, matching IL2CPP metadata file when the package does not contain usable metadata. **Stop** leaves the output available to resume. The progress bars show the overall workflow and current stage. The final counters report checksum-verified, decoded, raw, missing, unreadable and decryption-failure results. **Require full decoding** reports failure unless the default workflow completes with verified VFS checksums and no remaining raw VFS formats. Use **Browse game data (VFS)** to pick individual files. With a **Repository** folder and **Resources repository** checked, the same run also writes the text and data repository tree (see below); **Version** labels it. **Game build** at the top picks the server (global or cn), platform (pc or android) and version being extracted. The version is proposed from the game folder, and **Versions online** lists the versions the package browser knows plus the one the launcher serves now. **Check missing files** (also run by **Start**) shows `Missing files: N available online (X MB) — Download`. **Download** first asks with the file count and size; on yes, the files are downloaded and verified into the missing-file cache (see [Missing files](#missing-files-from-the-official-cdn)). **Unity project** writes a project to open in the game's Unity release, and **Open in Unity** opens it (see [Unity project](#unity-project)).
- **Open existing extraction** recognizes saved decompile output and generated resources repositories. Select an extraction, search the local output paths and preview an actual file. The version display distinguishes recorded VFS versions from version labels taken from folder names.
- **Export videos with soundtrack** opens an extracted version's video list. Choose the videos, voice languages and container before exporting. The soundtrack uses the Timelines from the same version's bundle export.
- **Export audio** reads an installation, extracted Windows package or VFS folder. Choose the audio blocks, voice languages and FLAC, WAV or original WEM. Voice from each selected language goes in its own folder.

### Decompile the whole game from the CLI

```powershell
& $cli decompile-game '<GameDir>' -o (Join-Path $work 'decompiled') --il2cpp-outputs all --require-fully-decoded
```

The GUI and CLI use this same command. MD5 verification is enabled by default. The command runs `il2cpp-dump`, extracts non-bundle VFS files, decodes JsonData and JsonLip, decodes the scene and streaming FlatBuffers, converts terrain tiles, builds CAB maps, and exports bundle chunks to `assets/<block>/<block-hash>/<chunk>/`. Bundle exports use the CAB maps and the managed dummy assemblies when present. Each successful chunk has `_export-manifest.jsonl`, which maps exported files to source Unity objects. `decompile-report.json` distinguishes completed selections, verified VFS checksums, and remaining format gaps. Unresolved failures, including omitted model parts, appear in `failures.jsonl` and cause exit code 2. Strict mode also returns 2 for verified raw formats or incomplete coverage.

`--il2cpp-outputs cs,isil` adds C# declarations and ISIL listings. Cpp2IL reports methods it skips in the extraction log. For a package with a metadata placeholder, supply a matching file with `--metadata <FILE>`. A failed managed stage is reported separately and does not stop the selected VFS stage.

The `index` stage writes `index/vfs-index.jsonl`, every logical file of every block with Persistent over StreamingAssets. Its summary counts verified files separately from listed files. A valid MD5 establishes that the extracted bytes match the VFS metadata. A decoder is still needed to interpret a raw file.

```powershell
& $cli inspect-extraction '<ResourcesRepository>' --find 'FacBoneTRS' --limit 10
```

### Gameplay hot patches (iFix)

The game ships InjectFix patches (`IFixPatchOut/*.patch.bytes`) whose VM methods replace managed gameplay methods at
run time. The `ifix` step of `decompile-game` (also "Gameplay hot patches" in the GUI's Decompile game window) decodes
them against the same build's IL2CPP code into `ifix/`: every table as JSON, one listing per VM method with callees,
fields, strings and branch targets resolved, and `target-manifest.json` with each patched method, its native RVA and
the VM methods and external calls it reaches. On its own:

```
AnimeStudio.CLI.exe ifix-decode <GAME_FOLDER> --patch <OUTPUT>\vfs\IFixPatchOut -o <OUTPUT>\ifix
```
### Scene, streaming and terrain data

The DynamicStreaming, Streaming and Terrain blocks hold the open world. Their files are plain or LZ4Inv-compressed: a little-endian uint32 uncompressed size, then the same LZ4 variant the VFS chunks use.

- **FlatBuffers with managed schemas.** `Gameplay.Beyond.dll` contains the generated C# accessors of 8 root tables and 71 structs. The `flatbuffers` step reads them from `il2cpp-map.json` and writes `flatbuffers/flatbuffers-schema.json`. Table fields are the getters in declaration order; struct fields are laid out with the FlatBuffers alignment rules. Each file is decoded to `flatbuffers/<block>/<path>.json` with the real field names. Every offset, vtable, string and vector is bounds-checked, and a file that does not match a schema exactly is not decoded. On 1.7.2 this covers the `fb_main_*` scene chunks (`FBDynamicSceneChunkData`: models with GUID, transform, LOD grid chain and path hash, effects, ECS entities and their components), `fb_version.bytes` and `FBStreamArea.bytes`: 898 DynamicStreaming files.
- **FlatBuffers with native schemas.** `fb_init_*`, `fb_streaming_*` (DynamicStreaming) and `InitChunkData_*`, `StreamingChunkData_*` (Streaming) are handed to the engine (`StreamingGameplayManager.AllocateRuntimeChunk`), whose schemas are compiled into native code and are not in the managed dump. They are written decompressed as `<path>.fb`, a standard FlatBuffer. `flatbuffers-decode <schema> <file>` shows one as an inferred structure: exact vtables and offsets, strings and nested tables where the targets are valid, and labelled guesses for the scalar types. `--infer-structure` (in `decompile-game`: `--flatbuffers-structure`) writes that for a whole folder, at several times the data size.
- **Tree placements and scene controls.** Select this in Decompile Game or run the `placements` step. The output folder receives `placements/trees.jsonl`, `placements/interactive-state.jsonl`, `placements/mission-control.jsonl`, and `placements/summary.json`. Search interactive states by decimal `watched_id` and mission controls by `conditions[].id`. The records include their authored comparison values, source hashes and the scene roots that reference them. The summary lists the inspected version 100 main chunks and their record counts, including chunks with zero records.
- **Terrain.** Every Terrain file is a `TRET` texture: magic, version 1, uint16 width, height and mip count, a Unity GraphicsFormat and the pixel data. The `terrain` step writes each tile as `terrain/<path>.png` with its header in `<path>.tret.json`. Height tiles (`_H`, R8G8 holding one uint16 height) become 16-bit grayscale heightmaps; colour and normal tiles are DXT5, control tiles R8G8, `S` tiles RGBA8, and the `Layers` textures BC7 or R8 with 11 mips (the PNG is the first mip). On 1.7.2 all 63,692 Terrain files are converted.

```powershell
& $cli flatbuffers-decode (Join-Path $work 'il2cpp\il2cpp-map.json') (Join-Path $work 'vfs\DynamicStreaming') -o (Join-Path $work 'flatbuffers\DynamicStreaming')
& $cli terrain-decode (Join-Path $work 'vfs\Terrain') -o (Join-Path $work 'terrain')
```

For an existing resources export, pass its `il2cpp` folder or `il2cpp-map.header.json` to `flatbuffers-decode`. The CLI reads the shards listed in the header under `types` and checks the recorded type counts. In the GUI, Decompile Game → Scene and streaming data uses the IL2CPP dump produced by the task.

On 1.7.2 the native-schema buffers are 2,156 DynamicStreaming and all 61,481 Streaming files. `decompile-report.json` counts them under `undecodedVfsBlocks` (`nativeSchemaFlatBuffers`): their bytes are exact, but their field names are unknown.

### Game version

```powershell
& $cli game-version '<GameDir>' '<DecompileOutput>'
```

AnimeStudio recognises the game version locally, without network access. For an install, an extracted package or a `*_Data` folder it reads the player's bundle version (the game's `Application.version`, for example `1.7.2`) from `*_Data/globalgamemanagers`. For a decompile output it uses, in order: the `gameVersion` recorded in `decompile-report.json`; the source game folder, but only while its `GameAssembly.dll` still has the SHA-256 recorded in `il2cpp/dump-manifest.json`, so an updated install is never mistaken for the dumped build; the saved repository label; and finally a version in the output folder name. The GUI proposes the detected version for the repository label and the output folder name, and the extraction browser shows it with its source.

### Missing files from the official CDN

```powershell
& $cli missing-files '<GameDir>' --server global --platform pc --game-version 1.7.2
& $cli missing-files '<GameDir>' --server global --platform pc --game-version 1.7.2 --download
& $cli missing-files '<UpdateFolder>' --fallback-assets '<ApkVfsFolder>' --platform android --game-version 1.7.2
& $cli decompile-game '<GameDir>' -o (Join-Path $work 'decompiled') --server global --platform pc --download-missing
& $cli vfs-extract -s '<GameDir>\Endfield_Data\Persistent' --fallback-assets '<GameDir>\Endfield_Data\StreamingAssets' -o '<OUTPUT>' --check-missing
& $cli missing-files '<GameDir>' --check-release
& $cli missing-files '<GameDir>' --adopt-release changed --download
& $cli decompile-game '<UpdateFolder>' --fallback-assets '<ApkVfsFolder>' -o '<OUTPUT>' --platform android --game-version 1.7.2 --download-missing
```

A partial install, a copied VFS folder or an Android payload can have block metadata (`.blc`) that lists chunks the folder lacks. `vfs-extract`, the `index` step and the bundle (`assets`) step then report them as missing. `missing-files` lists these chunks. For the selected build it then checks whether the official public CDN serves them, using the same unauthenticated endpoints as the package browser (see [ENDFIELD-ENDPOINTS.md](ENDFIELD-ENDPOINTS.md)):

- **Build.** `--server` is any public launcher channel: `global`, `global-epic`, `global-gpg`, `cn` or `cn-bilibili`. Their package and resource endpoints are public and unauthenticated; CN files come from `beyond.hycdn.cn`. `--platform` is `pc` or `android`, and `--game-version` defaults to the version detected in the game folder (see [Game version](#game-version)). The version must be the launcher's current one or a version in the package browser's version index (`packages versions --refresh`).
- **Lookup.** Chunks listed by the Persistent layer are looked up in the resource lists (`get_latest_resources` for that version and platform). Chunks listed by StreamingAssets are looked up in the install file list (`game_files`, pc only). A chunk counts as available only when the CDN lists the same `VFS/<block>/<chunk>.chk` path with the length the local metadata records. Anything else is reported with the reason, for example a chunk that belongs to a different resource release.
- **Download.** `--download` (in `decompile-game` and `vfs-extract`: `--download-missing`) downloads the available files into `<packages root>\missing-files\<server>\<platform>\<version>\VFS\`, or the `--online-cache` root. Each file is checked against the published size and MD5, and a file that fails is deleted. `missing-files.json` in that folder records the path, size, MD5, URL and verification time of every kept file. The cache is never inside the game folder or the input folders; nothing is written into the install. Keep it out of any repository.
- **Extraction.** With any of these options, `decompile-game` and `vfs-extract` read the cache after the local folders: a local chunk always wins. Block metadata comes from the install, except for blocks whose metadata the resolution below placed in the cache. The extractor still verifies each chunk against the metadata in use (`--verify-md5`, on by default in `decompile-game`). Without the options, they only count the missing chunks and name the options. A saved task keeps the build and cache, so `decompile-game --resume` uses them again.

The resource lists are those of the newest resource release of a game version. A folder from an older hot update (for example the 1.7.2 install's Persistent folder, resources `12026241-3`, while the CDN serves `12286495-6`) is complete by its own metadata: `missing-files` finds nothing missing, and the newer release's extra chunks are not requested. On 1.7.2, a partial copy of the PC Persistent folder had 43 missing chunks (79 MiB), all served and verified; afterwards `vfs-extract` and `decompile-game --steps vfs,index` read every file with 0 missing. The Android device-files folder had 82 missing chunks (6.86 GiB), all available.

**Chunks replaced by a resource release are resolved automatically.** A base layer read without its hot update can name chunks that a later resource release replaced; for example, an APK's VFS (`assets/VFS`) read on its own. Neither the APK nor the CDN has those chunks. The check notices when the build's resource release updates the same block. It then fetches that release's metadata of the block (`VFS/<block>/<block>.blc`, MD5 checked) into `.staging` in the cache and finds the missing chunks again with it, as the game's hot update would. It repeats this until no block is left with replaced chunks. The download then includes that metadata and the chunks it names; the GUI prompt says how many metadata files it contains. Once the metadata is in the cache, the extractor uses it in place of the local metadata of that block (the cache is that block's update layer), so those blocks are read as the selected build's release. Blocks the release does not update keep the local metadata. If the release lists no metadata for the block, the chunk stays *Replaced*; then read the folder under its update folder (`--fallback-assets`). On the 1.7.2 Android payload, `bundled-vfs` read alone named 3 replaced DynamicStreaming chunks (block `23D53F5D`). `missing-files bundled-vfs --platform android --game-version 1.7.2 --download` fetched the release's metadata of the block and the 3 chunks it names (17.6 MiB), after which `vfs-extract` of bundled-vfs alone extracted all 3,012 files of the block with 0 missing, the same result as with device-files as the update folder.

**Missing block metadata and IL2CPP inputs.** A block folder without its metadata file (`VFS/<block>/<block>.blc`) is reported and resolved the same way: the release's metadata is staged, and the chunks it names are found and offered with it. When the game folder lacks `GameAssembly.dll` or `global-metadata.dat`, `decompile-game` with the build options fetches them from the build's PC package into `{cache}\package\` (laid out like the install, together with `UnityPlayer.dll` and `globalgamemanagers`) and runs the managed dump from there. The launcher distributes only the PC build; Android IL2CPP files come from the APK.

**Comparing with the release.** `--check-release` (GUI: **Compare with release…**) stages the release's metadata of every block in `{cache}\.release\` and reports:

- **The local hot update.** The local `index_main.json` is compared with the newest release the CDN serves for the version. The CDN serves only that newest release, so an older hot update cannot be downloaded again. The report says so and offers the newest release instead. For example, the 1.7.2 Android device files are `12190603-5` while the CDN serves `12286495-6`. The 1.7.2 PC Persistent index records no version, but matches 1,223 of its 1,273 files.
- **Blocks.** Each block is reported as the same as the release, changed (other chunks), only on the CDN, or not updated by the release. Changed and CDN-only blocks show what fetching them costs.
- **Unread files.** Chunk files that extraction does not read: no metadata in use names them, or another copy is read. Local files are only reported; the game folder is never changed. Cached ones can be deleted.

`--adopt-release changed|release-only|all|<hashes>` makes those blocks read the release: their metadata goes into the cache with the chunks it names (after `--download` / `--download-missing`, or the GUI prompt). This is how a missing block such as the CN APK's voice, video and table blocks, or a whole hot update the CDN no longer serves, is brought to the served release. It is refused when the selected version differs from the local one. `--restore-local-metadata all|<hashes>` returns adopted blocks to the local metadata. `--prune-cache` deletes cached chunks this folder does not read. Every folder of the build shares the cache, so a pruned file another folder needs is fetched again later. Nothing is deleted without one of these options or, in the GUI, a confirmation. In the GUI, checking a block adopts it and unchecking an adopted block restores it.

On the 1.7.2 PC install, `--adopt-release changed --download` brought the four changed blocks (BundleManifest, Table, Bundle, JsonData) to `12286495-6`: 4 metadata files and 24 chunks, 495.7 MiB. Extracting the Table block then decoded 799 of 799 tables. `--restore-local-metadata all --prune-cache` returned the blocks and deleted the 24 chunks (457.5 MiB) from the cache. `decompile-game <device-files> --fallback-assets <bundled-vfs>` on the 1.7.2 Android payload extracted 265,831 VFS files with 0 missing, using the cached chunks.

**Android player built-in resources.** Renderers in the bundles can use the player's built-in meshes (`unity default resources`, `unity_builtin_extra`). On Android these stay inside the APK, so without them the bundle export omits those model parts. `decompile-game --apk <base.apk>` copies just those two members (CRC checked) into `_decompile/apk-player-data/` and passes them to the bundle export.

### Resources repository

```powershell
& $cli decompile-game '<GameDir>' -o (Join-Path $work 'decompiled') --resources-repo '<RepositoryDir>' --resources-label 1.7.2
& $cli export-resources (Join-Path $work 'decompiled') -o '<RepositoryDir>' --platform pc --label 1.7.2
```

The first form runs the decompile and then exports; the second exports an existing decompile output. Without `--resources-label` or `--label`, the version detected locally is used (see below). `<RepositoryDir>/<platform>/` is rebuilt on every run and is byte-identical for the same inputs and tool build. It holds the committed text outputs (Lua, tables, decoded MemoryPack JSON in place of the raw binaries), the VFS index split per block, a status row per logical file (`decoded`, `raw`, `undecoded` or `failed`, with every output's location), the IL2CPP type map split per assembly, the MemoryPack schema, bundle chunk asset counts and `export-manifest.json` with the tool build and decompile input identity. Media, binary content and files over 45 MiB stay in the decompile output and are listed with their reason in `coverage/local-only`. The command also writes the repository `README.md` and a `.gitattributes` that stores files byte for byte. A platform folder it did not write is never replaced.

For selected stages, pass `--steps` with a comma-separated list. For example, `--steps cabmaps,assets` exports Unity bundles and their dependencies. Each run writes a report. `[progress]` lines give the stage, processed units, and total units.

The server profile includes the targeted `server-configs` stage. Select **Server Unity configurations** in the GUI or run `decompile-game <GameDir> -o <Output> --steps server-configs` to extract only those objects. AnimeStudio locates `CommonSkillConfig` by its authored Unity path, verifies the VFS file, and writes its exact serialized dictionary and source identity to `server-configs/CommonSkillConfig.json`. The resources export carries this source into the platform folder, and `export-server-assets` takes the server's Character skills from that dictionary.

The `loose` stage retains the original Unity serialized files, their resource streams, and the startup data in `loose/`. The report counts those copies as raw. They can be inspected independently with AnimeStudio's standard file loader.

**Game updates and hotfixes.** Each finished step records a fingerprint of the files it read (block chunks, managed binaries, player files), and each extracted VFS file records its data MD5. After an update a resume rebuilds only the steps whose inputs changed and extracts only the files whose data changed; everything else is kept, with no `--adopt-existing`. (An output written before these fingerprints needs `--adopt-existing` once.) For example, the PC 1.7.2 resource hotfix moved every block to VFS 29286495 and changed 61 of 538,488 files (22 bundles, the bundle manifest, 16 tables and 22 JSON data files); the version stays 1.7.2 because the player binaries did not change.

**Memory.** The assets step loads each dependency bundle only when an asset first references it (`--load_dependencies_on_demand`), instead of the whole transitive dependency closure, which for Endfield is most of the game. A bundle chunk that reached 60 GB now converts at about 2 GB; the output is the same.

Resume state in `_decompile/` is tied to the game binaries, VFS metadata, ffmpeg binary and MD5 policy. An AnimeStudio update keeps finished work: each step records the build that completed it, a run lists the steps a different build finished, and `--redo <steps>` rebuilds them. An output from an older resume format, or one whose inputs changed, is refused; `--adopt-existing` continues it anyway (the GUI asks before doing so). `--steps` selects stages and `--max-chunks N` limits the number of bundle chunks attempted per run. Inspect `assets.chunksExported` and `assets.chunksTotal` in the report before treating a sampled run as complete. `--verify-assets` converts every bundle object exactly as the assets step does but keeps only each chunk's `_export-manifest.jsonl` (per-asset results) and deletes the converted files, so whole-game asset coverage can be checked without the full output; the report then counts asset types from the manifests, and a later run without the flag converts those chunks again. Keep staging outside the game installation. Full export can take many hours and converted assets can be much larger than the source blocks. [Endfield coverage audit](ENDFIELD-AUDIT.md)

**Extraction options** in the GUI controls the number of parallel converters, verification-only bundle processing, raw intermediates, inferred FlatBuffer structures, and the optional launcher metadata query. The report lists how many bundle chunks were verified without retaining the converted files.

**Pause** stops the current extraction and keeps completed work. After a restart, choose **Resume saved task** and select the same output folder. The task receipt in `_decompile/task.json` restores the original input, stages, extraction options, and optional repository export. Resume reuses completed outputs whose recorded size and modification time still match and rebuilds an incomplete checksum index. Use the same AnimeStudio build so the stage state and cache still match.

```powershell
& $cli decompile-game --resume '<OUTPUT_FOLDER>'
```

### Model viewer

**Endfield > Model viewer** (or **Open in model viewer** on a selected asset) opens a standalone 2D/3D viewer over the loaded assets.

- The list shows models, meshes, textures and sprites. A model is recognised as a character, building, prop, effect, weapon or environment piece from its container path and name (for example `chr_`, `P_wpn_`, `P_prop_`, `fx`), and a rigged Animator (with an Avatar) counts as a character. The Kind filter narrows the list to one type.
- 3D: the model is drawn with its hierarchy transforms, so multi-part buildings and characters assemble as in the game, with their diffuse textures (`_MainTex`, `_BaseMap`, `_BaseColorMap` ...), two-sided lighting and alpha cutout. Drag with the left button to rotate, with the right button to pan, use the wheel to zoom and press F to fit. Wireframe, textures, lighting and the ground grid can be switched off, and **Save image** writes the view as PNG.
- Characters: **Animation** lists the clips the character's animator controller uses (and an override controller's base controller), plus loaded clips named after the character (`chr_0028_wulfa_postmodel` collects the `wulfa` clips). Choosing one converts it and plays it on the skinned meshes; the timeline scrubs it. Load the bundles that hold the clips together with the model's bundle. Characters that dialog Timelines bind to are placeholders without meshes; the viewer says so.
- 2D: textures, sprites and image files with wheel zoom around the cursor, pan, fit or 1:1, R/G/B/A channel toggles (one channel shows as grayscale) over a checkerboard, and the pixel value under the cursor. **Open file** also opens decoded terrain tiles and OBJ meshes from disk.
- Particle systems in effect prefabs are listed but not simulated; their meshes and textures are drawn.
- Skinning runs on the GPU (bone palette in a texture buffer) and models and clips load in the background. Humanoid clips are posed through the Avatar (Endfield adds three entries after each leg's muscles). Endfield NPR eyes are composited (iris over the eye white, tinted), and mask textures are not drawn as colour.
- **Loading from the game folder:** File > Load file / Load folder (or drag and drop) inside an Endfield install builds that install's CAB maps once (cached under `%LOCALAPPDATA%\AnimeStudio\endfield-maps`, rebuilt after a game update) and loads them with dependency resolution, so bundles open with their dependencies with no separate CAB map step. A CAB map chosen under Misc is used instead.
### Unity project

```powershell
& $cli decompile-game '<GameDir>' -o (Join-Path $work 'decompiled') --steps il2cpp,cabmaps,unity --max-chunks 5
& $cli '<chunk.chk>' '<ProjectDir>' --game ArknightsEndfield --unity_project --dummy_dlls '<decompiled>/il2cpp/DummyDll' `
    --map_op CABMap,Load --map_name endfield-bundle --cab_map_dir '<decompiled>/cabmaps'
```

The `unity` stage (the **Unity project** box in **Decompile game**) writes `unity-project/`, a project for the game's Unity release (2021.3.34; the game reports `2021.3.34f5`, and the public `2021.3.34f1` editor opens it). **Open in Unity** starts the installed editor of that release, found in the Unity Hub folder or the folders listed in `UNITY_EDITORS`. The second command writes single chunks or bundles into a project the same way.

- Native objects are written as Unity YAML through each object's serialized type tree, with its serialized versions: materials (`.mat`), animator controllers, ScriptableObjects and other `.asset` files. GameObject hierarchies become prefabs and scene files become `.unity` scenes.
- Textures are written as PNG with importer settings taken from the texture (colour space, filtering, wrapping, mipmaps). Meshes are rebuilt as standard Mesh assets from AnimeStudio's decoded vertices, because Endfield's packed normals and collision fields are not readable by a stock editor. Animation clips use AnimeStudio's `.anim` converter. Audio clips, fonts, text assets and videos are written in importable formats.
- A shader is written as a compilable preview stand-in. It keeps the original name and Properties block, so materials show every property and the main texture. The decompiled programs are saved next to it in a `.decompiled.txt` file.
- The game's managed assemblies (the IL2CPP dummy DLLs) go in `Assets/Plugins/Endfield`, so MonoBehaviours and ScriptableObjects resolve their scripts and show their fields in the Inspector. Engine modules the editor already ships are left out. HyperGryph's own modules (`UnityEngine.HG*Module`) are included.
- Every asset has a `.meta` with a GUID derived from its CAB name and path ID. Chunks written in separate runs therefore reference each other's assets, and references stay missing only until the chunk that holds the target is written. References to the player's built-in resources use Unity's built-in GUIDs.

Checked with Unity 2021.3.34f1 in batch mode on Bundle and InitialBundle chunks:
- Prefabs, scenes and ScriptableObjects load, with no missing scripts.
- Materials resolve their shaders across chunks, and meshes have their vertices and submeshes.

Known limits:
- HyperGryph's `MultiCollider` is converted: each of its mesh, convex, box, capsule and sphere colliders becomes a child GameObject with the stock collider, at the sub-collider's position, rotation and scale. Other HyperGryph native component classes are not stock Unity classes, so the editor drops them when it loads a prefab.
- Four engine-manager classes derive from types that HyperGryph added to `UnityEngine.CoreModule`, which the editor cannot load.
- A few MonoBehaviours whose serialized data the type tree does not fully describe (managed reference registries) keep only the fields before that point. The CLI log lists them.
- ScriptableObjects from the obfuscated `Rewired_Core` input plugin do not load.

### Exporting one chunk at a time

A Bundle chunk often references meshes and other objects in bundles that live in other chunks, the InitBundle block or the Persistent overlay. Without those, model export logs "Model part omitted". Build a CABMap for each root once, then load them while exporting:

```powershell
$maps = Join-Path $work 'maps'
& $cli "$streaming\VFS\7064D8E2" $work --game ArknightsEndfield --map_op CABMap --map_name endfield-bundle --cab_map_dir $maps
& $cli "$streaming\VFS\0CE8FA57" $work --game ArknightsEndfield --map_op CABMap --map_name endfield-init --cab_map_dir $maps
& $cli "$persistent\VFS\7064D8E2" $work --game ArknightsEndfield --map_op CABMap --map_name endfield-persistent --cab_map_dir $maps
& $cli <chunk.chk> <out> --game ArknightsEndfield --export_type Convert --map_op CABMap,Load --map_name endfield-bundle `
    --fallback_cab_map (Join-Path $maps 'endfield-init.bin') (Join-Path $maps 'endfield-persistent.bin') --cab_map_dir $maps
```

Conversion is single-threaded within one process, because objects of a file share one reader. `decompile-game` therefore runs several converter processes at once, sized from the machine:

- **How many, and how big.** The system keeps an eighth of RAM (at least 2 GB). Each converter gets 3–8 GB of the rest, and there is at most one per hardware thread. A 16 GB PC runs 2 converters of about 3.5 GB; a 128 GB, 16-thread PC runs 16 of about 5 GB. `--jobs` overrides the count. Converters run at below-normal priority.
- **Splitting a chunk.** An Endfield chunk holds about 100,000 bundles. Loading all of them takes about a minute and 10 GB, whatever is exported. `--export_slice i/n` with `--block_offsets <file>` (every bundle offset, from the VFS metadata) makes a converter load only the `i`-th of `n` contiguous ranges of bundles. Bundles outside the range still load on demand when referenced. Bundles no CAB map lists are loaded by every range, as dependencies only. A chunk is split into one range per 128 MB, and into more when there are fewer chunks than converters.
- **Memory cap.** With `--memory_cap_mb`, a converter that holds more than its cap (or 1.5x its size after loading) stops after the current asset. It records `resumeAt` in its manifest summary, and the scheduler queues the rest of the range for a fresh process (`--export_from`). On-demand dependencies accumulate as models are converted, so recycling the process keeps memory bounded.
- **Merging.** The last range of a chunk to finish merges the range folders and manifests into the chunk's output. A texture two ranges both wrote is kept once.
- **Balance.** Ranges are balanced by bundle bytes (a bundle runs to the next offset), not by bundle count.
- **Verify runs.** With `--verify-assets`, converters run with `--discard_outputs`: every asset is converted and recorded in the manifest, but no file is written (FBX writing is skipped; the model conversion before it still runs).
- **Other steps.** The `cabmaps` step builds its maps side by side, and the `videos` Timeline passes run in parallel; both are sized from free memory and threads.

On 1.7.2 chunk `EFC022A17644998F93606243228FF88E.chk` (94,561 bundles), 16 converters took 282 s at about 5 GB each, against roughly 45 minutes in one process. Its only failure is an existing one: the renderers of CAB-93bd77b0… and CAB-ecfb7570… use meshes in CAB-2d38d33f93593d128c29fe478186998a, which no PC or Android map lists.

On the 1.7.2 chunk `2161B6058FA915AD1065B205CEF1C03F.chk`, Animator export omitted 982 model parts without maps, 7 with the Bundle map and 0 with the InitBundle fallback added.

A chunk can still contain bundles that a Persistent update replaced, and the Persistent folder can hold staged chunks the block metadata does not list. Their CAB names shadow the live bundles, so a map built from the whole folder points renderers at stale meshes. `decompile-game` therefore builds each map with `--filter_data` set to the `{Source, Offset}` bundle slots the current metadata lists in that root, and only opens chunks that hold a listed slot. It also passes `Resources\unity default resources` and `unity_builtin_extra` with `--dependency_files`, because renderers can use the player's built-in meshes. On the 1.7.2 Persistent chunk `73179F507C164EA6325853B8A2645E8A.chk` this took the omitted model parts from 840 to 0.

### Animation clips

Live skeletal AnimationClips keep their curves in `m_AclCompressedBuffer`. That buffer holds stock ACL 2.1 tracks (format version 10): one transform track per bone and one float track per Animator or other float binding. AnimeStudio decodes these tracks with `AnimeStudio.ACL.DB`, maps them back to the clip bindings and exports them through the normal AnimationClip (`.anim`) and FBX paths. This format is not the HoYo-patched ACL that ZZZ uses, so the ZZZ decoders do not apply.

Some 1.7.2 intro clips list constant bindings with an empty `m_ConstantValues` array. For those bindings AnimeStudio uses the serialized `m_ValueArrayDelta` values after checking that each curve has matching, finite start and stop values.

### Android APK and installed resources

The Android 1.7.2 capture stores downloaded files under `device-files/VFS` and APK resources under `bundled-vfs/VFS`. Pass their parent folders to the CLI. Use the installed folder as primary and the APK folder as fallback so AnimeStudio can use bundled metadata or chunks wherever the phone has no local copy. For example, the installed `7064D8E2` directory contains chunks and the APK supplies its Bundle `.blc` metadata.

From the AnimeStudio checkout next to `Downloads`, run these commands after building the CLI. The first indexes APK metadata on its own. The second checks the combined capture with the default missing-chunk policy.

```powershell
$cli = '.\AnimeStudio.CLI\bin\Release\net8.0-windows\AnimeStudio.CLI.exe'
$android = Join-Path (Resolve-Path ..\Downloads) 'payload/android-1.7.2-v71'
$bundled = Join-Path $android 'bundled-vfs'
$installed = Join-Path $android 'device-files'

& $cli vfs-index -s $bundled --allow-missing-chunks --jsonl -o (Join-Path $env:TEMP 'endfield-android-bundled-index.jsonl')
& $cli vfs-index -s $installed --fallback-assets $bundled --jsonl -o (Join-Path $env:TEMP 'endfield-android-installed-index.jsonl')
```

Add `--allow-missing-chunks` to the combined index for a partial device capture. The option publishes metadata for absent payloads in JSON or JSONL. Look for chunk rows with `exists: false` and `source: "missing"`. The summary records `missingChunkCount` for all referenced chunks and `missingPayloadFileCount` and `missingPayloadBytes` for selected logical files in those chunks. `--verify-md5` still checks present selected payloads. The root `index_initial.json` and `index_main.json` files are retained as capture evidence. AnimeStudio obtains the logical records in these commands from the `.blc` metadata.

The 1.7.2 APK-only index reported 299 chunk references with 230 absent. The combined capture passed the default index check with 25 parsed blocks and 535,872 logical file references across 1,287 chunks. The 15 absent chunks belong to deferred Chinese, Japanese, and Korean voice and lip-sync blocks. The default policy reports those absences in the index summary.

### Older packages

`decompile-game`, the data browser and the asset list also open an extracted older package or a prepared resource version (see `packages download --animestudio`). The format differences are detected from the data, not from a version string:

- Block metadata of the earliest catalogue builds ends with the VFS protocol word before the ten-byte trailer (fourteen bytes). Their chunk `ContentMd5` covers the chunk with its encrypted file ranges decrypted, while the package manifest checks the stored bytes. `--verify-md5` verifies that digest for those blocks only; blocks with the current trailer must match the stored bytes.
- Some early packages ship an eight-byte `global-metadata.dat` placeholder instead of IL2CPP metadata. The managed dump and MemoryPack decoding stop with that reason; VFS extraction, CAB maps and bundle export still run.

## Videos with their soundtrack

The USM videos carry no audio: VP9 video only (cutscenes are 2340x1080 at 60 fps, about 8 Mbit/s), and `vfs` copies that stream into MP4 without re-encoding. A cutscene's sound is played next to it by the game: `I18NSingleFMVSubtitleConfig` (`gamedata/subtitle/fmv/singleconfigs/<video>.asset`) names one Timeline per voice language (`AudioLang` Chinese 0, English 1, Japanese 2, Korean 3), and its audio tracks hold `AudioEventPlayable`, `AudioDlgEventPlayable` and `AudioMusicPlayable` clips (a Wwise event name, start, duration) and `DialogVoiceAudioPlayableAsset` clips (an `AudioDialog` voice line).

```powershell
& $cli export-videos (Join-Path $work 'decompiled') -o (Join-Path $work 'videos') --languages english,japanese
& $cli export-videos (Join-Path $work 'decompiled') --list
```

`export-videos` reads those Timelines from the bundle export of a `decompile-game` output (steps `vfs` and `assets`) and resolves each event in the language's banks (`Audio`, `InitAudio`, `Audio<Language>`):

- Event ids are FNV-1 32 of the lowercase name; play actions lead to sounds, layers and actor-mixers (all children), random/sequence and switch containers (the first child, noted in the report).
- Music clips set states (`SetState` actions); the music switch whose decision tree uses those states is evaluated level by level, nested switches included, down to a segment whose tracks give media, play-at time and trims.
- Voice lines are external files named by FNV-1 64 of `voice/<language>/<AudioDialog path>` in lowercase (`VoiceI18n.GetVoicePath`).
- Each sound's Wwise Volume property and its parents' are applied. Bus volumes, RTPC curves, 3D positioning and the game's ducking are not, and a -1 dBFS limiter catches peaks the summed layers push over full scale.

Media are decoded with vgmstream (`ANIMESTUDIO_VGMSTREAM_CLI`, a `vgmstream` folder beside the CLI, or `PATH`), mixed at their clip times with ffmpeg and muxed with the untouched video: MKV with one lossless FLAC track per language (default) or MP4 with one lossless ALAC track per language (`--container mp4`). Each track is tagged with its language. The video stream is copied untouched by default; the game ships cutscenes at 2340×1080 or 2640×1080 and the servers offer no higher resolution. `--upscale 2160` (GUI: **Resolution > 4K**) optionally upscales shorter videos with Lanczos and encodes them losslessly as 10-bit HEVC, which keeps the upscaled frames exactly but makes very large files and encodes slowly (minutes per minute of video). Without a full asset export, the command first collects the cutscene Timelines from every bundle chunk of the source game into `_decompile/fmv-timelines/` (once per output), so soundtracks match automatically. A cutscene's soundtrack is its subtitle config's Timeline for the language, else the Timeline named `<video>_Others_AU_<CN|EN|JP|KO|KR>`. Dialog videos (`cs_video_dlg_*` and the `f_`/`m_` protagonist variants) have no config: the dialog Timeline that plays them (`Gameplay/Dialog/Timeline/dlgtl_*`) supplies the sounds, music and voiced lines (`au_<trunk id>` in AudioDialog) that overlap the video clip, moved onto the video's clock. Music and effects that do not stop at their clip end are kept while they still play. A line recorded per protagonist uses the `_f`/`_m` recording of the video's `f_`/`m_` variant. Protagonist-variant actor bundles hold only the video clip; their sound comes from the dialog the video is named after. The parts are collected once per output into `_decompile/fmv-dialog/`, `fmv-playables/` and `fmv-cutscene/`. In 1.7.2, 117 of 119 cutscene videos get an English soundtrack; the other two are 0.83 s flashes during which the dialog plays no sound. `videos-report.jsonl` lists, per video and language, the clips, every placed sound with its gain, offset and length, and any event that did not resolve. Videos without a soundtrack Timeline (UI loops, guides) are written without audio and reported as such. In the GUI, **Endfield > Export videos with soundtrack** lists the videos with the languages each has, and exports the selected videos in the selected languages.

For separate audio files, the GUI uses the same language selection as the CLI. Both support Chinese, English, Japanese and Korean. FLAC and WAV use vgmstream. WEM preserves the original audio entries.

```powershell
& $cli audio -s '<StreamingAssets>' -o '<AudioOutput>' -b voice -l english,japanese --separate-voices -f flac
```

## Packages and downloads

`AnimeStudio.CLI packages <command>` and **Endfield > Packages and downloads** list, browse, diff and download the publicly served content: game packages (full and patch) of every channel and version found in the live API, the community archive and archive.org, their per-file manifests, the resource CDN of every platform, the launcher installers, launcher page content, official news and the public SKPORT map data. Run `packages help` for every option; [ENDFIELD-ENDPOINTS.md](ENDFIELD-ENDPOINTS.md) documents every endpoint and format.

```powershell
& $cli packages versions --refresh --verify
& $cli packages diff --channel global --from 1.6.4 --to 1.7.2
& $cli packages download --channel global --version 1.6.4 --animestudio
& $cli packages recheck
& $cli packages install --game '<GameDir>' --category voice-japanese,lipsync-japanese --download
```

`download --animestudio` fetches the verified Windows inputs AnimeStudio reads (`GameAssembly.dll`, IL2CPP metadata, `globalgamemanagers`, the built-in resources and the StreamingAssets VFS) into a version folder that `decompile-game` and the GUI open directly. `recheck` crawls every source, HEAD-checks each item, diffs with the previous crawl and compares with local downloads. Downloads resume, verify MD5 before a file is moved into place and never write into the game folder or any folder added with `packages config --protect`; `install --apply` is the separate, explicit step that verifies staged files, backs up replacements and installs gaps into the game. Settings live in `%APPDATA%\AnimeStudio\packages.json` (the standalone browser's settings are read once); the download root comes from `--root`, the settings, `ENDFIELD_PACKAGES_ROOT` or `%LOCALAPPDATA%\EndfieldPackages`.

## Verified 1.7.2 inputs

The [v1.1.0 portable CLI](https://github.com/Personal-Stuffs-johnmart19/endfield-animestudio/releases/tag/v1.1.0) extracted 52 selected tables with `--verify-md5` from the local VFS 29026241 install. All 11 Wiki tables and five other catalog inputs matched the research database's source hashes byte for byte.

For VFS 29026241, logical resource release `12026241-3`, the corpus pipeline records resource extraction at AnimeStudio commit `7dc9d96c0ca5669106871475f465ce23f300b9e4`. The subsequent story and `factory_data` export used commit `9ff7a69a9ea797589741788edd4e9175b6ebb6e6` and managed `AnimeStudio.CLI.dll` SHA-256 `630f735c868452c6ac244c7fb1ca3d5618cb84a4e4e12e6577f35b5707380764`. See the [verified extraction record](https://github.com/Personal-Stuffs-johnmart19/endfield-decompiled/blob/main/docs/PIPELINE.md#verified-172-extraction).

## Remaining work

Ranked by the number of files or users affected. See [ENDFIELD-AUDIT.md](ENDFIELD-AUDIT.md) for the per-type matrix.

1. On Windows 1.7.2, all three CAB maps built and the MD5 catalogue audit covered 538,488 files in 1,247 chunks. The InitBundle export and a model sample with cross-chunk dependencies passed. Conversion of every bundle chunk remains unverified.
2. The engine's native FlatBuffers (Streaming chunks, `fb_init_*`, `fb_streaming_*`) have no managed schema; their reader is native (the paths are built by `DynamicDataLoader`, the ECS consumer sits in virtualized native code). `decompile-game` decodes them structurally (tables, vectors, scalars, strings; no field names) and the report lists them under `structureOnlyFlatBuffers`. IV (irradiance volumes, read by UnityPlayer's `HGIrradianceVolume`) is decoded by the `iv` step (and `iv-decode`): every index layout (v3 revisions 2–4, the older v1 gacha layout) is consumed exactly, the bricks are checked to tile each volume file and inflated (LZ4Inv), and region files are split into header and cells. What the probe data inside a brick encodes is not decoded. On PC 1.7.2: 116 indexes, 176 volume files, 131,099 bricks, 7 region files; 3 volume files that no index names are reported as unreferenced.
3. The GUI exports audio and video for external playback.
4. The code browser shows C# and ISIL only from a dump made with those outputs; it does not decompile single methods on demand.
5. Android: the ARM64 `libil2cpp.so` does not initialize in Cpp2IL (see above); the wrapped metadata is supported.
6. The observed 1.7.2 BundleManifest layout exports asset paths and bundle dependency tables. `StringPathHash.bin` and `InitStringPathHash.bin` decode to JSON hash and path lists, and `FacBoneTRS.bin` exports factory bone matrices.
7. Corpus pipeline stages still outside AnimeStudio (`endfield-decompiled` `docs/PIPELINE.md`), in the order they
   are being moved in. Goal: one `decompile-game` run from the game folder produces the whole corpus.

   | Corpus stage | Today | AnimeStudio |
   | --- | --- | --- |
   | 1 Tables, JSON data, Lua | AnimeStudio `dump` | `decompile-game` `vfs`, `memorypack` (done) |
   | 5–6 C# with method bodies | patched Cpp2IL `dll_il_recovery` + `ilspycmd` | not worth porting: on this x86-64 build IL recovery leaves essentially every body `throw null;` (109,499 of them in Gameplay.Beyond alone). Method logic comes from ISIL (`--il2cpp-outputs isil`) and native C |
   | 8 Protocol schema and message registry | Python + capstone over `GameAssembly.dll`, ILSpy C# | **done**: `il2cpp` writes `protocol/schema.json`, `registry.json`, `endfield.proto` and `wire-attributes.json` (each field's ProtoMember name, packing and data format; 6,510 on 1.7.2) (Cpp2IL model + Iced); identical to the corpus for 1.7.2 (2,202 messages, 230 enums, 1,179 packet ids, 1,181 registrations) in ~30 s |
   | iFix hot patch (`Gameplay.Beyond.patch.bytes`) | `scripts/decode-ifix.py`, `describe-ifix.py` | **done**: `decompile-game` step `ifix` and `ifix-decode`; identical tables to the corpus for 1.7.2 (942 instructions, 8 patched methods), and all 8 targets matched to native code (by-ref parameters kept) |
   | 2 Story TextAssets | `export-current-story.py`, `decode-story-textassets.py` | **done**: `decompile-game` step `story` reads only the TextAssets (byte ranges of each chunk, no CAB maps) and decodes the exact `Beyond.Gameplay.DialogTree` graphs and GBK JSON in memory; 3,241 graphs from PC 1.7.2 in about 2 minutes, 3,231 byte-identical to the corpus |
   | 8 Table schemas, feature catalogue, code database | `build-table-schemas.py`, `build-feature-catalogue.py`, `build-code-db.py` (SQLite) | partly: `il2cpp/code-index.sqlite` has the code database's model, native references and calls; `protocol/protocol.sqlite` has the protocol database except `server_coverage`; `tables/table-schemas.sqlite` has the declared table schemas; `features/` has the client's feature catalogue (systems, configs, jumps, panels, references), while the corpus's hand-written feature notes stay there |
   | 4 Native metadata map (field offsets, constants) | `build-native-map.py`, `add-field-offsets.py`, `add-native-constants.py` | mostly: `il2cpp-map.json` (field offsets) and `il2cpp/constants.jsonl` (139,116 constants, same metadata locations as the corpus, correct where the corpus truncated 382 large values); the SQLite `source-map` is `il2cpp/code-index.sqlite` |
   | 7 Native C (Ghidra) | Ghidra headless scripts (hours) | to do: a `native` step that drives Ghidra's headless analyzer from the app (plan, parallel workers, timeouts, retries) with Cpp2IL's names and types; Ghidra itself stays an external install |
   | 10–11 Annotation, reports, release snapshot and compare | Python | to do after the stages above |

   Every step must classify its inputs first and route each file type to the decoder that owns it, skipping files with
   no value for the selected outputs (for example art-only Streaming FlatBuffers, terrain and irradiance volumes when
   only server data is wanted) and reporting what it skipped and why, so a run spends no time on them.

   The GUI builds and loads the CAB maps of the install a load comes from (see Model viewer).
