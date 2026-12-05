# AnimeStudio Endfield handbook

This handbook transfers the working knowledge of this fork to a new maintainer, human or AI. Read it before you change Endfield code. [ENDFIELD.md](ENDFIELD.md) is the user guide: commands, outputs and verified numbers. This handbook covers how the code is built, why it works that way, the rules for changing it, and what is left. Where the two overlap, ENDFIELD.md is authoritative for behaviour and this file for design.

## Contents

1. [Goal and scope](#goal-and-scope)
2. [Repository map](#repository-map)
3. [Build, test and run](#build-test-and-run)
4. [Game data model](#game-data-model)
5. [The decompile-game pipeline](#the-decompile-game-pipeline)
6. [Bundle conversion and parallelism](#bundle-conversion-and-parallelism)
7. [Decoders](#decoders)
8. [Resume, updates and verification](#resume-updates-and-verification)
9. [GUI integration](#gui-integration)
10. [Rules for changes](#rules-for-changes)
11. [Pitfalls already paid for](#pitfalls-already-paid-for)
12. [Known issues](#known-issues)
13. [Improvement backlog](#improvement-backlog)
14. [Handover checklist](#handover-checklist)

## Goal and scope

AnimeStudio is the single tool that turns an Arknights: Endfield installation into a complete, verifiable decompilation, from the game folder alone and with no external scripts:

- managed code (IL2CPP dump, protocol schema, iFix hot patches);
- every VFS block (tables, Lua, JSON data, audio, video, scene data, terrain, irradiance volumes, manifests);
- every Unity bundle object (textures, meshes, models, animations, MonoBehaviours, shaders);
- reports that say what is decoded, what is kept raw and why.

The CLI and the GUI run the same code. A feature exists only when both can run it. Missing stages are ported into AnimeStudio, not scripted around it. The corpus repository (`endfield-decompiled`) and the resources repository consume AnimeStudio's output.

Out of scope:
- defeating client protection (the virtualized `EndfieldBase.dll` and UnityPlayer's `.tvm0` code);
- anti-cheat bypasses;
- contacting official game servers. Only the public, unauthenticated CDN and launcher endpoints in [ENDFIELD-ENDPOINTS.md](ENDFIELD-ENDPOINTS.md) are used.

Priorities are PC first, then Android.

## Repository map

| Project | Role |
| --- | --- |
| `AnimeStudio/` | Core library: Unity serialized-file and bundle reading, `AssetsManager`, classes, Endfield VFS (`Endfield/Vfs`), audio (`Endfield/Audio`), extraction decoders (`Endfield/Extraction`), ACL clip binding (`Endfield/EndfieldACLClip.cs`). |
| `AnimeStudio.Utility/` | Conversion: `ModelConverter` (Animator/GameObject → imported model), FBX export glue, YAML/Unity-project writers, ACL decompression entry (`ACL/ACLExtensions.cs`). |
| `AnimeStudio.CLI/` | Command line. `Program.cs` routes subcommands (`RecoveryCli`, `PackagesCli`, `Il2CppCli`, `EndfieldVfsCli`), then the classic `<input> <output> [options]` exporter (`Components/CommandLine.cs` defines every option). `EndfieldDecompileGame.cs` is the whole-game pipeline. `Studio.cs`/`Exporter.cs` export assets. `ExportManifestJsonlWriter.cs` records every output. |
| `AnimeStudio.GUI/` | WinForms app. `MainForm.Endfield.cs` holds the Endfield menu; the model viewer and the decompile, VFS browser, code browser, video and audio windows live beside it. |
| `AnimeStudio.Il2Cpp/` | Vendored Cpp2IL (upstream `e57e5d5` plus Endfield fixes) with the dump writer, protocol extractor (`ProtocolExtractor.cs`) and MemoryPack schema. |
| `AnimeStudio.Packages/` | Package browser and CDN client (`packages` CLI, **Packages and downloads** window). |
| `AnimeStudio.ACL/`, `AnimeStudio.Ooz/`, `AnimeStudio.HLSLDecompiler/`, `AnimeStudio.FBXNative/` | Native helpers. Prebuilt x64 binaries are committed; `build-native.ps1` rebuilds them. |
| `*.Tests/` | Test programs. See [Tests](#tests). |
| `docs/` | `ENDFIELD.md` (user guide), `ENDFIELD-AUDIT.md` (per-type coverage), `ENDFIELD-ENDPOINTS.md` (public endpoints and formats), `RELEASING.md`, this handbook. |

Endfield-specific CLI files: `EndfieldVfsCli` (vfs-index, dump, vfs-extract, audits), `Il2CppCli` (il2cpp-dump, memorypack-decode), `EndfieldFlatBuffersCli`, `EndfieldTerrainCli`, `EndfieldIrradianceVolumeCli`, `IFixCli`, `EndfieldMissingFiles`, `EndfieldResourceExport`, `EndfieldVideoExport`, `EndfieldAudioCli`, `EndfieldGameVersionCli`, `EndfieldInspectExtraction`, `EndfieldApkPlayerData`.

## Build, test and run

### Build

```powershell
$env:DOTNET_ROLL_FORWARD = 'Major'   # Cpp2IL and some tools target .NET 9; roll forward on a .NET 10-only machine
dotnet build AnimeStudio.slnx -c Release
```

- The CLI and GUI target net8.0, net9.0 and net10.0 (Windows). **Building a test project rebuilds the CLI only for that test's framework (net9).** Before copying the CLI for a run, build `AnimeStudio.CLI/AnimeStudio.CLI.csproj` itself and check the timestamp of `bin/Release/net10.0-windows/AnimeStudio.CLI.dll`.
- Every commit builds with **0 warnings**. Fix a warning; never silence it with `#pragma`, `NoWarn` or suppressions.
- Release packaging is local (`build-portable.ps1`, then `gh release create`); see [RELEASING.md](RELEASING.md). CI workflows are manual and not used for releases.

### Tests

| Program | Run | Covers |
| --- | --- | --- |
| `AnimeStudio.CLI.Tests` | `AnimeStudio.CLI.Tests.exe decompile-resume`, `flatbuffers`, `document-store`, `wwise`, `resource-export`, `unity-project`, `spark-buffer`, `mesh-collision` (no argument runs the default set) | Pipeline resume and update handling, export slicing and range merging, converter planning, FlatBuffers/terrain, iFix, IV, VFS formats, exporters |
| `AnimeStudio.Packages.Tests` | `dotnet test` | Package browser and CDN parsing (62 tests) |
| `AnimeStudio.Utility.Tests` | run the exe | Curve-attribute resolver, shader boundaries |
| `AnimeStudio.CorpusClassifier.Tests` | run the exe | VFS corpus classifier (its "Error: vfs-profile failed…" line is an expected fixture) |
| `AnimeStudio.GUI.Tests` | run the exe | GUI logic. The viewer smoke test needs OpenGL; skip it on machines without a GPU. |

Tests are synthetic fixtures, not game files, so they run anywhere. Real-data checks are separate runs against an installation (see [Measuring](#measuring)).

### Running against the game

- The game installation is **read-only evidence**. Nothing is ever written into it; caches and outputs go elsewhere.
- Long runs use a **frozen copy** of the CLI (copy `bin/Release/net10.0-windows` to a tools folder). A build cannot overwrite DLLs a run has loaded, and a decompile output resumes only with the build that started it, or with `--redo`.
- Set `ANIMESTUDIO_LOAD_TIMING=1` to print per-phase load timing and per-asset-type export timing (`[load-timing]`, `[export-timing]`) to stderr.

## Game data model

### Installation layout

`<GameDir>/Endfield_Data/` holds:
- `StreamingAssets/VFS/<block-hash>/`: the shipped base layer;
- `Persistent/VFS/<block-hash>/`: the hot-update layer, which wins over StreamingAssets;
- `globalgamemanagers`, plus `Resources/unity default resources` and `unity_builtin_extra` (the player's built-in assets that renderers can reference).

`GameAssembly.dll` and `global-metadata.dat` (under `il2cpp_data/Metadata`) are the IL2CPP inputs.

### VFS

- Each block directory (8-hex-digit hash, for example `7064D8E2` = Bundle, `0CE8FA57` = InitBundle) has metadata `<hash>.blc` and chunk files `<chunk-md5>.chk`.
- The `.blc` lists chunks, and each chunk's logical files: name, offset, length, data MD5, encryption flag and IV seed.
- Encrypted ranges use ChaCha20. Some payloads use an LZ4 variant ("LZ4Inv") with a uint32 size prefix.
- Block types are in `EndfieldVfsBlockType`. An unknown type is still extracted byte for byte as `Unknown_<id>_<hash>`.
- **Bundle chunks** are not files to decrypt and split: AnimeStudio opens a `.chk` directly as a block file of concatenated Unity bundles, about 100,000 per large chunk. Each bundle holds one or more serialized files (CABs).
- Persistent can contain stale chunks that its metadata no longer lists, and chunks can still hold bundles that a newer release replaced. Their CAB names shadow live bundles, which is why the CAB maps are filtered (below).

### CAB maps and dependencies

Unity objects reference other serialized files by CAB name (`PPtr` with `m_FileID` → the file's externals).

- A **CAB map** (`--map_op CABMap`) maps each CAB name to `(chunk path, bundle offset)` and records dependencies. The pipeline builds three maps: `endfield-bundle`, `endfield-init` and `endfield-persistent`.
- Each map is built with `--filter_data` set to the bundle slots the current metadata lists, so stale CABs never enter it.
- With `--map_op CABMap,Load`, the exporter resolves references through the primary map and its `--fallback_cab_map`s.
- With `--load_dependencies_on_demand`, a dependency bundle is loaded the first time a `PPtr` misses (`PPtr.TryGetAssetsFile` → `AssetsManager.TryLoadDependency`). Without it, the whole transitive closure loads up front, which for Endfield is most of the game (60 GB for one chunk).
- `AssetsManager.OnDemandFiles` records what was loaded as a dependency. Those files are never export selections (`Program.SelectPrimaryFiles`).

### Managed code

- Cpp2IL reads the v29 metadata. Endfield 1.7.2 uses a reordered 92-byte type-definition record, which is detected from the image table.
- The Android `global-metadata.dat` is XOR-wrapped: header words 2..67 with `0x66666666`, and bytes 4096..20479 of every 64 KiB block with `0x66`. It is unwrapped in memory.
- The ARM64 `libil2cpp.so` doesn't initialize in Cpp2IL yet (generic adjustor-thunk indices), so managed dumps come from the PC build.

## The decompile-game pipeline

`EndfieldDecompileGame.Run` is one resumable workflow, shared by `decompile-game` and the GUI's **Decompile game**. Steps run in this order:

| Step | Does | Output |
| --- | --- | --- |
| `il2cpp` | Cpp2IL dump; protocol schema, registry, `.proto` and ProtoMember wire attributes; every const and enum value | `il2cpp/` (DummyDll, il2cpp-map.json, memorypack-schema.json, protocol/, constants.jsonl, code-index.sqlite) |
| `vfs` | Extract and decode every non-bundle VFS file | `vfs/` |
| `index` | Index every logical file (Persistent over StreamingAssets) with MD5 status | `index/vfs-index.jsonl` |
| `release` | Release identity (same as `release-info`): package version, app code, region and channel from the launcher's encrypted `config.ini`; SHA-256 of the native inputs; version, file count and size of each local resource index (`index_`/`pref_` main and initial); every VFS block version. `server_release` has a server release manifest's `client` fields; with `--release-online` the public launcher API adds `cdn` (package `file_path`, `game_files_md5`, the main and initial resource roots with their CDN folder suffixes) and whether they match the install. Rewritten on every run (6 s) | `release/release.json` |
| `memorypack` | JsonData and JsonLip binary records to JSON | `json-decoded/` |
| `flatbuffers` | Managed-schema FlatBuffers to named JSON; native-schema ones decoded structurally | `flatbuffers/` |
| `terrain` | `TRET` terrain tiles to PNG and header JSON | `terrain/` |
| `iv` | Irradiance volume indexes, bricks and regions | `iv/` |
| `ifix` | InjectFix patches against the IL2CPP dump | `ifix/` |
| `story` | TextAssets of every bundle chunk, decoded in memory: dialogue graphs (exact type `Beyond.Gameplay.DialogTree`), GBK JSON, and the InitBundle's other JSON (boot configs); the network mask with message names | `story/` (decoded-dialogue/, decoded-text/, init-assets/, network-mask.json, dialogue-graphs.jsonl, dialogue-summary.json) |
| `tables` | Declared schema of every config table, read from the Table block in memory: each SparkBuffer file carries its type definitions (root map or bean, beans with typed fields, enums with values). Per table: root, key and value types, row count, beans, bean fields, enums, enum items, and corpus-style dotted field paths (`name[]` array elements, `name{}` map values, depth 3). 34 s | `tables/table-schemas.sqlite`, `tables/schemas/<table>.json` |
| `features` | The client's feature catalogue, extracted from its data: every `UnlockSystemType` system (116) with its system configs (GameSystemConfigTable: id, English name and description, icon, red-dot key), the UI jumps bound to it (SystemJumpTable: 903, with the panel phase each opens), every config table row that names it, and the Lua UI panels with the jumps that open them. Reads `vfs/Table`, `tables/table-schemas.sqlite` and `vfs/Lua`; rewritten on every run (12 s) | `features/features.sqlite`, `features/features.json` |
| `protocol` | Protocol database from the other outputs: messages, fields, enums (protocol schema); request/reply pairs by name and from the network mask; Lua lines naming a message (`vfs/Lua`); send sites, handlers, client field use, Lua send calls resolved to their requests, the send-like calls of each send site and handler field reads with their null-check state (`code-index.sqlite`). Rewritten on every run (seconds) | `protocol/protocol.sqlite` |
| `cabmaps` | The three filtered CAB maps | `cabmaps/` |
| `assets` | Convert every bundle chunk | `assets/<block>/<hash>/<chunk>/` plus `_export-manifest.jsonl` |
| `loose` | Copy loose serialized files and startup data | `loose/` |
| `unity` | Optional Unity project | `unity-project/` |
| `report` | Coverage and failures | `decompile-report.json`, `failures.jsonl` |
| `resources` | Optional text/data repository tree | `<repo>/<platform>/` |

- **Choosing steps.** `--steps a,b` or `--profile server|research|full` (the last one given wins). `server` is il2cpp, vfs, index, release, memorypack, placements, ifix, story, tables, features and protocol: what the local server and its research tools read, without the bundle asset export. Its vfs step writes only the blocks those steps and the server read (Table, JsonData, JsonLip*, Lua, IFixPatch, BundleManifest, the extend data), not Audio, Video or the world streaming blocks (`--vfs-blocks LIST|all` chooses them for any run and is saved with the task). The GUI's **Server only** button selects the same steps and its **Server game files only** box the same blocks. A full `--profile server` run of the PC 1.7.2 install (resource release 12286495-6) took 17.4 min on 16 threads: 7.4 GB in 181k files (130k of them decoded lip-sync JSON), no failures. `export-resources` also publishes the step outputs the server reads (`protocol/`, `tables/`, `features/`, `release/`, `ifix/`, `story/`, `placements/`; SQLite databases under 45 MiB are committed; `story/` byte for byte, since its manifests hash the shipped TextAssets), counted in `coverage/steps.json`. `research` is the default set. `full` adds the loose copies and the Unity project. `report` always runs; `resources` needs `--resources-repo`.
- **Intermediates are not written.** Blocks that are only the input of a selected decode step are not written by the `vfs` step. These are JsonLip ×4 (`memorypack`), Streaming and DynamicStreaming (`flatbuffers`), Terrain (`terrain`) and IV (`iv`), listed in `EndfieldDecompileGame.InMemoryBlocks`. The decode step reads them from the chunks through `EndfieldFileTree.FromVfsBlock`, checking each file's data MD5. The `vfs` ledger still records each such file, with format `deferred` and no outputs, so coverage and the report are unchanged. A deferred row is reused only while the file stays deferred.
  - `--keep-raw` writes the copies again (and the decode steps then read them), plus the story step's JSON TextAssets under `story/raw/`.
  - The `resources` step always gets the copies, because it publishes files from the ledger.
  - JsonData stays on disk, because its text JSON and StringPool are outputs too.
  - On PC 1.7.2 this saves about 216k files and 8.4 GB. The outputs are byte-identical to decoding the copies (checked for JsonLipEnglish, JsonData, DynamicStreaming and IV, including the order of `decode-results.jsonl`).
- **FlatBuffer structures on request.** Native-schema FlatBuffers are written decompressed (`.fb`). `--flatbuffers-structure` also writes the inferred `.structure.json` of each, which is 63k files and 6.1 GB on 1.7.2.
- **Parallel tree decoders.** `flatbuffers` and `terrain` decode files on all hardware threads in batches of 1,024 (`EndfieldFileTree.ProcessInOrder`), writing results in the listing order. Measured on 16 threads: Streaming 649 s → 62 s, DynamicStreaming 117 s → 4 s, terrain 459 s → 173 s, with byte-identical output. `memorypack` learns each folder's root type first, then decodes its files the same way, one `MemoryPackDecoder.Fork()` per thread (a decoder's member and size caches and recursion guard are not thread-safe): 543 s → 281 s for JsonData and the four lip-sync blocks, byte-identical across 130,334 files. `iv` stays sequential (302 large files).
- State lives in `<output>/_decompile/`: `state.json` (done steps, fingerprints, failures), `task.json` (the original arguments, for `--resume`) and `run.lock`.
- Exit code 2 means unresolved failures, for example omitted model parts or missing chunks.

## Bundle conversion and parallelism

This is the most performance-sensitive part. Read it before touching `AssetsManager`, `Studio.ExportAssets` or the `assets` step.

### Why processes, not threads

Objects of one serialized file share one reader: `ObjectReader` resets the shared stream position, type-tree reads seek, and `ResourceReader` reads `.resS` data from a shared stream. Exporting two assets of the same file on two threads corrupts reads. Rather than lock every read path, each converter is a separate **single-threaded process**, and parallelism comes from running many of them.

### Planning from the machine

`EndfieldDecompileGame.PlanConverters(available, total, threads, --jobs)`:

- **Reserve.** An eighth of RAM, at least 2 GB, stays for the system.
- **Jobs.** As many converters as the rest allows at 3 GB each, at most one per hardware thread. `--jobs` overrides the count.
- **Cap.** Each converter's memory cap is its share of the rest, clamped to 3–8 GB.

Examples: a 16 GB PC runs 2 converters at about 3.5 GB each; a 128 GB, 16-thread PC runs 16 at about 5 GB each. Converters run at below-normal priority, and a new one starts only while at least 2 GB is actually free.

### Splitting a chunk (bundle ranges)

Loading a whole 94,561-bundle chunk takes about 53 s and 10 GB, regardless of how much is exported. So each converter loads only a range of bundles:

- The parent writes `.bundle-offsets.txt`, every bundle offset of the chunk taken from the VFS metadata, and passes `--export_slice i/n --block_offsets <file>`.
- `AssetsManager.LoadBlockFile` loads only the `i`-th of `n` contiguous offset ranges. It sets `OffsetStream.Offset` per bundle, because the offsets are listed up front instead of by the scanning enumerator.
- Bundles outside the range are loaded on demand when referenced.
- **Unmapped bundles** (in the chunk but in no CAB map) cannot be found on demand, so every range also loads them, as dependencies only (`OnDemandFiles`).
- `SlicesFor` creates one range per 128 MB of chunk, and more when there are fewer chunks than converters, so a single chunk still fills every thread.
- Without known offsets (no `--block_offsets` and no CAB-map offsets), the slice applies to the export list instead (`Studio.SliceRange`).

### Memory cap and continuation

Dependencies loaded on demand stay loaded, so a converter grows with every model it exports. Unloading is unsafe because `PPtr` caches file indices.

- **Cap check.** `--memory_cap_mb` makes `Studio.ExportAssets` check private bytes at most twice a second. Above the cap, or above 1.5x the size at export start if that is larger, the converter stops after the current asset.
- **Hand-off.** It writes `resumeAt` into the manifest summary. The scheduler queues the rest (`--export_from resumeAt`) at the front of the queue for a fresh process.
- **Scheduler.** Worker threads take jobs from a shared queue, with continuations first so started chunks finish before new ones begin. Each (chunk, range, start) job writes to `staging/.slices/<range>-<start>/`.
- **Merge and finish.** The last job of a chunk calls `MergeSlices`: it moves the files into the chunk staging folder (keeping a duplicate texture once), concatenates the manifest rows and writes one summary. It then writes `.done` and moves staging into place.
- **Failure.** One failed range fails the chunk. The chunk's queued ranges are skipped, its staging is deleted, and the next run converts it again.

### In-process costs

- PNG encoding goes through Skia with zlib level 3 and all filters (`ImageExtensions.PngOptions`). It is lossless, a little larger, and several times faster than level 6.
- `ModelConverter.EncodedTextures` is a 512 MB LRU of encoded model textures (`ByteSizedLruCache`), because many models share materials. Process-lifetime caches keyed by asset objects are forbidden: they caused 15–25 GB converters.

### Measuring

- Measure one converter in isolation by running the child command by hand. Copy the arguments from the `assets` step, and add `--export_from 999999999` to time loading only.
- With `ANIMESTUDIO_LOAD_TIMING=1`, the costs show up as `BlockOffsetLoop`/`ContainerFileCtor` (loading) and the `ModelRenderers` export stage (texture conversion). The [improvement backlog](#improvement-backlog) lists the open ones.
- Sample `Get-Process AnimeStudio.CLI` private bytes in one-minute steps. Don't run multi-hour profiles to answer a question one chunk can answer.

Reference measurement on 1.7.2 chunk `EFC022A17644998F93606243228FF88E.chk` (94,561 bundles): 16 converters took 282 s, at about 5 GB each. One process would take roughly 45 minutes.

## Decoders

| Data | Code | Notes |
| --- | --- | --- |
| SparkBuffer tables | `Endfield/Vfs` (SparkBuffer) | Signed `Long` map values |
| MemoryPack JsonData and JsonLip | `Il2CppCli` `memorypack-decode` | Schema from the dump; JsonLip needs the JsonData StringPool |
| Lua | VFS extract | Plain UTF-8 documents keep their bytes |
| Wwise audio | `Endfield/Audio` | Banks and media by ID; vgmstream for FLAC/WAV |
| USM video | `EndfieldVideoExport` | VP9 copied to MP4; soundtracks rebuilt from Timelines and Wwise events (see ENDFIELD.md) |
| FlatBuffers | `EndfieldFlatBuffersCli` | Managed schemas from `Gameplay.Beyond.dll` accessors; native-schema buffers decoded structurally only |
| Terrain | `EndfieldTerrainCli` | `TRET` header; heights to 16-bit PNG |
| Irradiance volumes | `EndfieldIrradianceVolume` | Indexes v1 and v3 r2–4; bricks LZ4Inv; probe payload not interpreted |
| iFix patches | `IFixPatchDecoder`, `IFixCli` | Tables, VM listings, targets matched to native RVAs |
| Protocol | `ProtocolExtractor` | Schema, registry and `.proto` from the dump plus Iced disassembly |
| BundleManifest, StringPathHash, FacBoneTRS | VFS extract | Paths, dependency tables, hash/path lists, factory bone matrices |
| ACL animation | `EndfieldACLClip`, `AnimeStudio.ACL` | Stock ACL 2.1 (format 10), not the HoYo variant; constant bindings fall back to `m_ValueArrayDelta` |
| Textures | `Texture2DExtensions` + native decoders | Platform formats (BCn, ASTC on Android) |

A decoder must either decode a file exactly or leave its bytes untouched and report it raw, with the reason. Never write a partial or guessed decode as if it were exact. For guessed structure, follow the pattern of `flatbuffers-decode --infer-structure`.

## Resume, updates and verification

- **Fingerprints.** Each finished step records a fingerprint of the inputs it read (`StepInputs`).
- **Updates.** After a game update or hotfix, a resume rebuilds only the steps whose inputs changed. The VFS ledger records each file's `dataMd5`, so only changed files are extracted again; legacy rows fall back to chunk name and length.
- **AnimeStudio updates.** A newer build reuses finished steps and names them; `--redo <steps>` rebuilds them.
- **Verification.** MD5 checks are on by default. `--verify-assets` converts every object but keeps only the manifests, which shows whole-game coverage without the full output. A later run without the flag converts those chunks again.
- **Missing chunks.** `missing-files` and `--download-missing` fetch chunks the local metadata names from the public CDN, verify them, and cache them outside the game folder.
- **Version.** It is detected locally from `globalgamemanagers`, never from the network.

## GUI integration

- The **Endfield** menu mirrors the CLI: Packages, VFS browser, Cpp2IL dump, code browser, **Decompile game**, existing extractions, videos, audio and the model viewer.
- Opening a file inside an install calls `PrepareEndfieldLoad`. It builds the install's CAB maps once with the CLI (cached per user, rebuilt after an update) and turns on dependency resolution and on-demand loading. Users load bundles from the game folder with no setup.
- The model viewer renders with OpenGL: GPU skinning, humanoid retargeting through the Avatar, NPR eye compositing, background loading. GLSL sources must be pure ASCII; a non-ASCII character once truncated a shader, and a test now checks this.

## Rules for changes

These rules come from the maintainer and from past incidents.

1. **Everything goes in AnimeStudio.** No one-off scripts produce outputs. A missing feature is added to the CLI and the GUI, so every result can be reproduced from the game folder.
2. **Classify before you process.** Route each file type to the decoder that owns it. Skip files with no value for the selected outputs, and report what was skipped and why.
3. **Exact or raw.** Decoders are exact or keep the original bytes and report them (see [Decoders](#decoders)).
4. **0 warnings, passing tests, no suppressions** in every commit.
5. **No hardcoded machine paths** in code, tests or docs. Use `<GameDir>`, environment variables or arguments.
6. **Never write into the game installation.** It is evidence.
7. **Git.** Commit to `main` and push. Rebase, never merge. Never force-push. Don't use `git stash`. Commit messages end with the co-author line the maintainer's tooling specifies.
8. **Never commit** logs, captures, saves, account identifiers or game images.
9. **Performance work is measured.** Profile one chunk, fix the measured cost, then re-measure. Don't start long runs until a short one shows the gain.
10. **Respect the machine.** Size parallel work from free memory and threads, never from a fixed count. Converters run below normal priority.

## Pitfalls already paid for

- **Stale frozen build.** The test build refreshes only net9, so a net10 copy can be stale. Build the CLI project before freezing it.
- **Unbounded caches.** A `ConditionalWeakTable` keyed by assets that live for the whole process is a leak. Use a bounded cache.
- **Lazy offset enumeration.** `OffsetStream.GetOffsets` without known offsets finds each bundle by reading the one before it. It cannot be listed or skipped ahead; supply offsets.
- **Same-chunk dependencies.** On-demand loading finds only bundles in some CAB map. Bundles missing from every map must be loaded explicitly.
- **Cached PPtr indices.** Removing files from `assetsFileList` breaks them. Never unload loaded files; recycle the process instead.
- **Interrupted runs.** If a parent dies, its children can be killed while it stays alive and idle. Before restarting, check `Get-Process AnimeStudio.CLI` and delete `_decompile/chunk-staging-*` and `run.lock`.
- **PowerShell `Math.Max` on `[int]`.** Use `[long]` when sampling memory sizes.
- **Long command lines.** On Windows, write long patch scripts to a file and run the file.

## Known issues

- **Missing meshes.** Chunk `EFC022A17644998F93606243228FF88E.chk` (PC and Android 1.7.2): renderers in CAB-93bd77b0… and CAB-ecfb7570… use meshes in CAB-2d38d33f93593d128c29fe478186998a, which no CAB map lists. The models export without those parts, and the chunk is reported as failed. It's unknown whether the CAB ships in another block, an undownloaded resource, or nowhere.
- **Native-schema FlatBuffers.** Streaming, `fb_init_*` and `fb_streaming_*` are decoded structurally only, without field names (their reader is in native code).
- **IV probe payload.** The probe data inside irradiance-volume bricks isn't interpreted.
- **Android ARM64.** The ARM64 IL2CPP binary doesn't initialize in Cpp2IL.
- **Unity project limits.** HyperGryph native component classes and a few managed-reference MonoBehaviours can't round-trip into the Unity editor (see ENDFIELD.md).
- **Remaining stages.** The corpus stages still outside AnimeStudio are listed in ENDFIELD.md "Remaining work", item 7: `protocol.sqlite`'s `server_coverage` (it reads the server checkout, so it belongs to the server's tools), a Ghidra-driving `native` step, and reports. Story graphs, the constants table, the code index, the protocol database, the table schemas and the feature catalogue's client data are done; the catalogue's hand-written feature notes stay in the corpus.
- **Malformed game TextAsset.** PC 1.7.2 ships `data_npc_prefabtable` (CAB-4208a66d…) as invalid JSON (a missing `:` near line 37,383). Python rejects it too. The story step lists it under `unresolved_payloads` and doesn't fail.
- **Corpus constants defect.** The corpus's `native/metadata/constants.jsonl` (made by `add-native-constants.py`) truncates large compressed values. 382 constants differ, for example `AkCallbackType.AK_Monitoring` 32 instead of 536,870,912 (0x20000000), and `Proto.RepeatedField`1.MAX_ARRAY_LENGTH` −2,139,090,944 instead of 2,146,435,071. AnimeStudio's `il2cpp/constants.jsonl` has the right values. No packet ID, field number or protocol enum value is affected.

## What gets written (output analysis)

A full decompile used to leave millions of files and hundreds of GB on disk. Many were intermediates or content nobody uses. Deleting one PC output took over 3.6 million file deletions. This section records what is written and why, and the policy to move to.

### Measured: the `vfs` step on PC 1.7.2

From the extraction ledger: 287,470 logical files (29.5 GB) became **533,028 output files (30.0 GB)**.

| Block | Files in | Outputs | Size | What the output is | Used for |
| --- | --- | --- | --- | --- | --- |
| Audio, Audio{Chinese,English,Japanese,Korean}, InitAudio, HotfixAudio | 25 `.pck` | 245,220 `.wem`/`.bnk` | 12.8 GB | Unpacked Wwise media | Media only; never by the server |
| Terrain | 63,692 | 63,692 raw `.bytes` | 1.5 GB | Raw copy; the `terrain` step writes PNG + JSON from it (another 127k files) | Intermediate |
| Streaming | 61,481 | 61,481 raw `.bytes` | 0.8 GB | Raw copy; the `flatbuffers` step writes `.fb`, and with `--infer-structure` a `.structure` several times larger | Intermediate |
| JsonData (MemoryPack) | 60,591 | 60,591 raw binaries | 0.2 GB | Raw copy; `memorypack` writes the JSON (39k files) | Intermediate |
| JsonLip ×4 languages | 91,129 | 91,129 raw binaries | 0.8 GB | Raw copy; `memorypack` writes 91k JSON files | Intermediate; lip sync is media |
| IV | 302 | 302 raw | 5.3 GB | Raw copy; the `iv` step decodes it | Intermediate; lighting only |
| Video | 747 | 747 `.mp4` | 7.1 GB | Remuxed video | Media only |
| Table | 863 | 863 JSON | 0.6 GB | Decoded tables | **Server, research** |
| Lua | 1,567 | 1,567 | 0.02 GB | Decrypted source | **Server, research** |
| JsonData (text JSON), ExtendData, BundleManifest, IFix | ~4,400 | ~4,750 | 0.8 GB | Decoded data | **Server, research** |

The later steps add more on top:
- **Decoded data:** about 130k MemoryPack JSON files, about 63k `.fb` files plus optional `.structure` dumps, 127k terrain files and the IV output.
- **Bundle conversion:** millions of textures, meshes, FBX and MonoBehaviour JSON files.
- **Resources repository:** a second copy of the text outputs.

### Problems

1. **Intermediates on disk.** About 277k raw files (8.6 GB) are written only so a later step can read them back and decode them.
2. **Media written whether wanted or not.** 245k audio files and 7 GB of video for every run, including runs that only need server data.
3. **Huge numbers of small files.** Lip sync (91k), MemoryPack JSON (39k) and audio (245k) each cost a file-system entry. Writing and deleting them dominates disk time far more than their bytes do.
4. **Verify runs wrote everything and deleted it.** Fixed: `--verify-assets` now converts with `--discard_outputs` and writes only the manifests.
5. **Raw copies are redundant anyway.** The index records every logical file's chunk, offset and MD5, so any raw file can be extracted again from the install in milliseconds.

### Policy (profiles, in-memory decoding, `--keep-raw` and opt-in structures done; packing and finer profiles proposed)

1. **Output profiles.** Done at step level: `--profile server|research|full`. The finer split below (by content inside a step) is still proposed. `--profile server` (the default for server work): tables, Lua, decoded JSON data, protocol, IL2CPP map, schema and DummyDll, iFix, bundle manifest and path hashes, story text, gameplay MonoBehaviour/ScriptableObject JSON, index and reports. `research` adds FlatBuffers JSON, terrain heightmaps and IV. `full` adds textures, models, audio, video and lip sync. The GUI's content checkboxes map onto the same profiles.
2. **Decode in memory.** Done (see "Intermediates are not written" above). The `memorypack`, `flatbuffers`, `terrain` and `iv` steps read logical files straight from the VFS chunks (`EndfieldVfsLoader`) instead of from `vfs/` copies. The `vfs` step writes a file only when its final form is the file itself and the profile selects it. Raw copies need `--keep-raw`.
3. **Pack small files.** Selected outputs made of many small files go into one SQLite store per block: the existing `--document_store` writer, extended to VFS outputs, plus an `inspect-extraction` reader. Examples: MemoryPack JSON, lip sync, audio media. Loose files remain an option for tools that need them.
4. **No structure dumps by default.** Done (`--flatbuffers-structure`). `.structure` files (inferred FlatBuffers layouts) are produced only on request, for the file being investigated.
5. **Resources repository without a second copy.** Write it straight from the decoded data, or hard-link files from the decompile output on the same volume.

Expected result for `server`: a few GB in well under 100k files, instead of hundreds of GB in millions of files. Media are produced only by `full` or by the media commands (`export-videos`, `audio`).

## Server inputs and coverage

Since 2026-12-03 the server follows LR-S (upstream `git.xeondev.com/adri/LR-S`): it reads only the client tables and configs it needs, one JSON file each under `assets/tables/` and `assets/configs/`, with a Zig struct per file that lists the fields it uses. `export-server-assets <endfield-resources/pc> -o <server>` (GUI: Endfield > Export server tables and configs) writes them in upstream's layout from an `export-resources` platform folder: every file already in those folders is rewritten from the release, and so is every one the server's code names (a `"<Name>.json"` in `gamesv/src/Assets.zig` or `gamesv/src/Assets/**/*.zig`; under `Assets/Tables` a table, elsewhere a config), so adding a table to the server is adding its Zig struct and running the export; `--table`/`--config` add others and `--no-declared` turns the discovery off. `--check` (GUI: checked by default) then verifies that every top-level field without a default of a struct with `pub const file = "<Name>.json";` is in every row, which is what `std.json` needs to load it, and lists written files no code names; it exits with 1 when a field is missing. Tables follow their declared schema: maps become `[{"Key": …, "Value": …}]` lists with the declared key type (int-keyed maps keep numeric keys), `I18nText` becomes its `I18nTextTable_EN` text (id 0 is empty), `float` fields are written as shortest binary32 text, everything else is copied. Configs: any table whose root is one bean (`ActivityConst`, `GlobalConst`, …), `LevelConfigTable` (`LevelConfig/*.json` keyed by `m_id`), `MapMarkDataTable` (`LevelMapMark.json`), `TeleportValidationDataTable` (every `*TeleportValidationDataTable.json`, MemoryPack `[key, value]` pair lists included), `WorldEntityRegistry` and `InteractiveTemplates` (every `Interactive/InteractiveData` template, and each of its variants, with the properties its instances save: name, `propertyKeyToIdMap` id, parameter type and default bits) and `InteractiveRewards` (the `reward_id` property of every interactive placed in `LevelData/**`, chests and collectibles, keyed by `levelLogicId`; an instance placed twice must name the same reward). `MissionDefinitions` reads `MissionRuntimeAsset/<id>.json` with its `<id>_meta.json`: per mission its type, accept mode and accept level (the meta's `modeInfo` level, else its own), level, reward, main path and quests (predecessors, objective count, reward, and objectives as condition `uniqueId`, constant `_progressToCompare` target defaulting to 1, whether the condition is a `GameConditionServerPlaceHolder`, and the nested conditions' ids), with an NPC mission's accept dialog and finish. `DialogIds` is `GameplayConfig/DialogIdTable.json`'s dialog and dialog option numbers, each number naming one id. `LevelScripts` reads every `LevelData/**` file's `levelScripts`: per script id its level number (`levelIdNum`), type, highest stage and the ids of its properties; a script declared twice must be declared the same way. Against upstream's 1.7.2 files the 12286495-6 output differs only by newer rows (one shop goods id, 173 more teleport validations), map order, the spelling of equal binary32 values, and fields upstream's dumper added (Unity `Vector3.magnitude`, `isInit`) that its loader ignores. `CommonSkillConfig` is a bundle ScriptableObject with no source in this export, so it is kept as is and reported.

Use `--config NpcProxyDefinitions` or enter `NpcProxyDefinitions` in **Add configs** in the server export window. Select the output location with `-o` or **Browse** next to **Server repository**. The recipe joins the two authored NPC proxy tables, preserves dialogue variant order, and includes a placement only where the client declares one.

Use `--config EnemyPlacements` or add `EnemyPlacements` in the server export window to recover enemy levels and initial create states from the main and sub-level data. The recipe checks each placement's scene and template against the world registry and reports incomplete or duplicate placements.

Use `--config ExplorationTrial` or add it in the server export window for the first Exploration Level trial. The recipe checks its mission and dungeon requirements, entrance and exit actors, intro and finish callbacks, inherited battle task, and the forty-level enemy placements and group kill thresholds.

Use `--config MissionGuideBindings` or add `MissionGuideBindings` in the same window to export quest hooks that start or accept guide groups and objectives that check guide completion. The file includes the authored group ID, quest and action trigger, action-chain IDs, and the objective and condition IDs. Guide actions with a broken chain or a group ID that the exporter cannot resolve fail the export with the source file in the error.

Use `--config LevelScriptVolumes` or add `LevelScriptVolumes` in the server export window to export trigger volumes from concrete `LevelScriptData` payloads. The file maps script and slot IDs to entry limits. A limit of zero allows repeat entries.

Use `--config ValleyPacPlacement` or enter `ValleyPacPlacement` in **Add configs**. This recipe joins the Valley quest with its scripted prompt, world-entity identity, map and factory definitions. It exports the authored marker, interaction radius, hub ports and power, and a local grid position centered on the marker within the first-tier panel bounds.

The commissioning binding also uses the story dialogue manifest and the level-script paths for the film and teleport callbacks. The exporter checks the matching PAC and Relay Tower guide poses across device variants. It selects a pose inside the commissioning area that clears the PAC footprint.

Select `ValleyRelayTutorial` under **Add configs**, or pass `--config ValleyRelayTutorial`. Supply the converted PAC power guide through **Guide assets** or `--guide-assets`. The recipe verifies the three device variants, the first two power-transmission objectives, the script callbacks and task conditions, and the PAC interaction area.

Use `--config SnsDialogGraph` or add `SnsDialogGraph` in the server export window to export SNS routing to the selected destination. The graph keeps content and option IDs, branch targets, flags for server-side effects, and mission tracking references. Dialogue text and media stay in the client. A reference to a dialogue absent from this release stays visible in the binding list so it can be audited.

Use `--config ChapterSkipRoutes` or add `ChapterSkipRoutes` in the same window to export Chapter Early Unlock. The recipe checks that the activity and skip IDs agree, then joins the destination chapter, authored time ranges, mission prerequisites and facility restrictions. The activity's preview reward and the skip's actual grant appear as separate fields.

Use `--config DialogContracts` or add `DialogContracts` in the same window after exporting the story graphs. This recipe verifies graph hashes against `story/dialogue-graphs.jsonl` and joins authored finish and choice IDs to the dialog registry. It also records pending submission references and lists uncovered dialog IDs with their reasons.

Use `--config EquipmentTurnInRoutes` or add `EquipmentTurnInRoutes` in that window to export the equipment hand-ins. The recipe joins `EquipTable` and `SubmitItem` with verified story graphs, mission objectives, and the NPC's authored dialogue slot. It checks that each term asks for a single equipment instance and that the dialogue has separate payment and cancellation outcomes.

`QuestGuideRoutes` joins the supported quest objectives to their converted Unity guide definitions. Extract the guide bundles from the matching install with `vfs-extract --asset-path-regex '^assets/beyond/dynamicassets/gameplay/guide/guide_group_(equip_enhance|team)(_ct|_mb)?\.asset$'` and use **Export Unity assets** with **Convert** and **MonoBehaviour**. Pass the converted folder with `--guide-assets` or select it in the **Guide assets** field in **Export server tables and configs**. The exporter checks the Equipment Enhancement and Team device variants, including whether the guide requires a key step and the character named in the Team close condition.

`ValleyOpeningFight` checks the first Valley IV battle's client-only guide groups and authored actor task. Extract the guides with `vfs-extract --asset-path-regex '^assets/beyond/dynamicassets/gameplay/guide/guide_battle_team_(intro|skill|skillnext)(_ct|_mb)?\.asset$'`. Convert the seven MonoBehaviour assets with AnimeStudio and select their output for **Guide assets**, or pass it to `export-server-assets --config ValleyOpeningFight --guide-assets <folder>`.

`ValleySubPac` also uses **Guide assets** for the separate Depot Unloader script task. Include `guide_group_depot_unloader_e1m6`, `guide_group_depot_unloader_e1m6_mb` and `guide_group_depot_unloader_e1m6_ct` from the selected client build. The exporter checks each variant’s Loader quest prerequisite, Inventory path and guide completion against the authored level-script task.

What `endfield-server` and its research tools read, and where it comes from (checked 2026-12-02):

| Server input (corpus path) | AnimeStudio output | State |
| --- | --- | --- |
| `protocol/schema.json`, `registry.json`, `endfield.proto` | `il2cpp/protocol/` | Done; identical for 1.7.2 |
| `layers/resources-*/` tables, JSON data, Lua | `vfs/`, `json-decoded/` (and `--resources-repo`) | Done |
| `native/ifix/target-manifest.json` | `ifix/` | Done; identical tables |
| `story/<layer>/dialogue-graphs.jsonl`, `decoded-dialogue/` | `story/` | Done. Same index fields (`asset_name`, `graph`, `graph_sha256`, `graph_bytes`, `declared_type`, `node_count`, `connection_count`), plus source identity (`chunk`, `serialized_file`, `path_id`, `source_offset`). No base64 wrapper is written: `--keep-raw` keeps the TextAsset bytes instead. 3,231 of the corpus's 3,234 graph hashes are identical; the few name differences are most likely the newer Persistent hotfix chunks (not verified). |
| `native/metadata/constants.jsonl` | `il2cpp/constants.jsonl` | Done: 139,116 constants, with metadata offset, data index and type index matching the corpus rows. The values are correct where the corpus's are not (see Known issues). |
| `native/metadata/native-protocol-constants.json` | `il2cpp/protocol/` (packet IDs, field numbers, enums) + `constants.jsonl` (locations) | Same facts; the corpus's combined file is not written |
| Server `release/current.json` `client` and `cdn` (hand-maintained), `check-client-release.py`'s installed facts | `release/release.json` `server_release` | Done. On the PC install of 2026-12-02 it shows the resource hotfix `12286495-6` (VFS 29286495) over the 1.7.2 package; the server still pins `12026241-3` (VFS 29026241). With `--release-online` the `cdn` block has the same package `file_path` and `game_files_md5` as the server's manifest, plus the hotfix's resource roots. Not derived: `native_core_version` (no local source found yet). |
| `databases/features.sqlite`, `docs/FEATURES.md` | `features/features.sqlite`, `features/features.json` | Done for the client facts: the same 116 unlock types (name and value) and 855 UI panels, plus what the corpus does not join: 18 system configs with English names and descriptions (Gacha has two: Acquisition Center and Headhunting), 903 jumps from systems to panels, and 1,081 table rows that name a system. The corpus's 28 hand-written features (prose, server duties, regex-matched messages, server coverage) are research notes, not client data, and stay in the corpus. |
| `databases/tables.sqlite`, `docs/TABLE-SCHEMAS.md` | `tables/table-schemas.sqlite`, `tables/schemas/` | Done, declared rather than inferred: the same 799 tables (none unreadable), with field types as declared (for example `double` where the corpus saw `10.0` and wrote float), enum names and values, and the bean graph. Every corpus field path of its map and bean tables is covered once a map key (`levelInfos.1`) is read as `levelInfos{}`. 739 row counts match; the other 60 are maps of scalars that the corpus's inference reads as one object (`I18nTextTable_VN` has 175,562 entries, not 1), and its 4,952 "fields" of those tables are their keys. |
| `native/metadata/source-map.sqlite` | `il2cpp/code-index.sqlite` | Done: the same model tables (images, types, methods, fields, constants, FTS5 `search`) with the same type, method and field ids (62,019 / 482,012 / 333,657), plus what the native code does, which the corpus gets from Ghidra: `code_refs` (1.96M metadata cells read by 354,901 bodies, decoded as the runtime does: types, methods, fields, string literals) and `code_calls` (1.1M direct calls and jumps), `generic_bodies` (546k concrete generic instances), and `field_accesses` (11,756 message field stores and loads: a message is followed from `ProtoBufFactory.Allocate<T>` or a message parameter through register copies, and across a branch over a throw helper; flow is otherwise linear, so this is evidence, not proof). A load's `null_check` says what the body does with it next: `checked` (tested for null, the null path continues), `throws` (tested, the null path is a throw stub), `unchecked` (dereferenced first) or `unused` (passed on, stored or overwritten first); this replaces the server's objdump scan of Ghidra-exported bodies (`null-field-audit.py`). 31 s, 875 MB (the corpus's model-only file is 559 MB). |
| `databases/protocol.sqlite` | `protocol/protocol.sqlite` (`protocol` step) | Done except `server_coverage`. Identical to the corpus: `messages` (2,202), `fields` (6,510), `enums` (3,767), the 281 name-rule `pairs`, the 11 `lua_refs` and the 1,146 `handlers` (methods outside Proto with a CS_ or SC_ parameter). `pairs` also has the network mask's 256 pairs (rule `network_mask`, column `config`; 88 of them the name rule does not find). `send_sites` (from `code-index.sqlite`) covers 1,128 of the corpus's 1,135 (message, method) pairs and all 432 sent CS messages: a request is allocated through `ProtoBufFactory.Allocate<T>`, read from its method reference or a call to its generic instance, and a method that ends in a jump to a sender counts too (`via` = `tail_jump`, as Ghidra credits it). `client_field_use` has two kinds of `evidence`: `call` (direct `set_`/`get_` accessor calls) and `inline` (plain stores and loads at a message's field offsets, from the code index's `field_accesses`). Together they cover 1,027 of the corpus's 1,168 fills (88%) and 1,317 of its 1,363 reads (97%), plus about 7,000 pairs it lacks. Most missing fills are protobuf-net presence flags (`__pbn__X`) of pooled `BATTLE_*` data objects, which come from object pools rather than `Allocate<T>`. Schema 3 adds `lua_sends` (each Lua `GameInstance.player.<system>:Send<X>(` call, its Beyond.Gameplay method and the requests that method, or one it calls up to three calls deep, builds; 1.7.2: 105 of 106 calls, the last is the generic `inventory.SendUIMsg`), `sender_calls` (680 send-like calls of send sites, which tell a `UIBusSender` masked send from a plain `SendMsg`) and `field_reads` (2,679 handler field reads with their null-check state). The server's `lua-send-map.py`, `null-field-audit.py`, `contract-audit.py` and `coverage-atlas.py` read these instead of the corpus's source map, WSL objdump and Ghidra exports. 18 s. |
| `dialogue-wire-attributes-options.json` | `il2cpp/protocol/wire-attributes.json`; `wire_name`, `packed` and `data_format` on each field in `schema.json` and in `protocol.sqlite`'s `fields`; `[packed = ...]` on repeated scalars and enums in `endfield.proto` | Done, for every message rather than the corpus's 13 dialogue and `CSHead` records. Each `ProtoBuf.ProtoMemberAttribute` blob is decoded by Cpp2IL: constructor field number, named `Name`, `IsPacked`, `DataFormat` (an omitted name keeps the attribute default). Records keep the corpus shape (`owner`, `property`, `return_type`, `attribute_blob_hex`, `attributes`, `field_number`, `is_packed`, `data_format`). 1.7.2: 6,510 attributes, one on every schema field, all field numbers equal to the `FieldNumber` constants; 216 packed, all `DataFormat` default. The 13 corpus records match in number, packing, format, name and arguments (the corpus copy is from an older build, so tokens and the constructor index inside the blob differ). Packing differs by direction: `CS_FINISH_DIALOG` sends `OptionIds` and `FinishNums` unpacked while `DIALOG` and `SC_FINISH_DIALOG` pack them, and 56 repeated scalars are unpacked although proto3 would pack them by default. |
| `native/network-mask-container-v2/NetworkMaskConfig.decoded.json` | `story/init-assets/NetworkMaskConfig.json` (the TextAsset as shipped) and `story/network-mask.json` | Done. `NetConsts.NETMASK_CONFIG_JSON_PATH` names an InitBundle JSON TextAsset: per config key (v1d0…v1d6) a CSMessageID → SCMessageID map. `network-mask.json` keeps the keys and pair order and adds the CS_/SC_ names from `il2cpp/protocol/schema.json` (ids only without it); `unnamed_ids` lists ids the schema does not name. 1.7.2: 256 pairs in 8 keys (v1d7 is new since the corpus's 1.6.4 copy); 15 ids (for example CS 652–655, SC 951–954) are in no 1.7.2 message enum, so the mask still lists retired messages. The InitBundle's 21 other boot configs (InitTextMap per language, quality maps, settings) are in `init-assets/` too. |
| Server `release/current.json` `source` pin, `check-client-release.py`, `update-release.py`, `vendor-release-runtime-data.py`, connector hook check | endfield-resources `pc/` (`export-resources` of a server run): `release/release.json`, `il2cpp/protocol/schema.json`, `il2cpp/types/`, `files/Table/Table/` | Done (2026-12-02): the server pins an endfield-resources commit instead of a corpus commit; its release check reads only AnimeStudio output (14/14 identities, 23/23 pins, protocol and 799 tables identical for 12286495-6) |
| `docs/coverage/coverage.json` (coverage atlas: client facts joined with the server's own handlers; mechanic contracts and the impact report) | `protocol/protocol.sqlite` and `il2cpp/protocol/schema.json`, joined by the server's `tools/coverage-atlas.py` with its own contract audit | Done (2026-12-02). The atlas is built in the server, where its server half lives; `update-release.py` builds it in step 7. Regenerated contracts equal the 351 corpus-built ones except one masked flag (`CS_FRIEND_CHAT_LIST_SIMPLE_SYNC`: Ghidra credits a `SendUIMsgAndDispose` call that is not a direct call in the compiled body). The corpus's hand-written per-system notes are not client data; the order and state checks they gave stay in the server's reviewed fixtures. |
| `docs/CHANGES-<old>-vfs-<N>.md` (release diff) | none | To do: a compare of two decompile outputs. The server's vendor step now compares table hashes itself and reads schema changes from `tables/schemas/` |
| `native/metadata/*` for `proto-native-diff.py` (`patch` proposes `.proto` additions) | `il2cpp/constants.jsonl`, `il2cpp/types/` and `il2cpp/protocol/schema.json` | Done (2026-12-02): the server tool reads the published il2cpp folder; its report is identical to the corpus-input report |
| `databases/memorypack.sqlite` + `source-map.sqlite` for `vendor-release-runtime-json.py` (decoded data to the server's `database/Json` shape) | `il2cpp/memorypack-schema.json`, `il2cpp/types/`, `il2cpp/constants.jsonl` | Done (2026-12-02): the gate over 15,614 files gives a report identical to the corpus-input one |
| `native/dialogue-contract-support/*` (DialogIdTable to dialogue graph join and the finish-default proof, for the server's `dialogue_contracts.py` and `npc_records.py`) | decoded `GameplayConfig/DialogIdTable.json`, `story/dialogue-graphs.jsonl` and `story/decoded-dialogue/`, the type map | Done (2026-12-03): the server joins them itself; the default proof is the type map's `DialogTreeFinishNode` fields (an Int32 and an enum, CLR zero default). `export-resources` used to rewrite the story graphs with LF line endings, so they no longer matched `dialogue-graphs.jsonl`'s hashes; `story/` is now copied byte for byte |
| `tools/contracts/dynamic-tree-placements.py`'s own FlatBuffers walk of `vfs-index` and `dump` output (CS89 tree placement adapter) | `placements/trees.jsonl`, `placements/summary.json` (`placements` step, in `--profile server`; GUI **Tree placements and scene controls**) | Done (2026-12-03): every DynamicStreaming tree root of every map (PC 1.7.2: 2,943 in 669 main chunks of 108 maps; map01 1,596, map02 681) with its tree type, hit type, model level, raw binary32 position and area groups, and each map's FBStreamArea root-visible areas; read from the VFS chunks in memory (12 s). The server's generator gives the same 2,243 placements as its own decode |
| Ghidra native C (`npc_records.py`, `npc_activation.py`, `packets.py --native-root`) | the type map (signature, token, VA per method), `protocol.sqlite` `handlers` and `send_sites`, `ifix/target-manifest.json`, and for call proofs `il2cpp/code-index.sqlite` `method_calls` | Done for what those tools read (2026-12-03): they name methods by owner and name (the corpus's Ghidra method ids were from an older build) and take a body's calls from the code index. Decompiled C itself is not produced: no tool reads more than these facts |

What AnimeStudio reads but does not extract completely: native-schema FlatBuffers (no field names), the IV probe payload, Android ARM64 IL2CPP (Cpp2IL can't initialize it), and the one CAB no map lists (Known issues).

## Improvement backlog

Ranked by expected gain for the effort. Measure before and after each one.

Done:
- `--verify-assets` writes nothing (`--discard_outputs`).
- The `story` step reads only TextAssets, in byte ranges of each chunk with no CAB maps, and decodes them in memory. The whole PC game took 104–156 s, against tens of minutes for a full `assets` export.
- `--profile` step sets; `--keep-raw` for the story intermediates.
- The `vfs` intermediates are decoded in memory (216k files, 8.4 GB fewer); FlatBuffer structures are opt-in (63k files, 6.1 GB fewer); `flatbuffers`, `terrain` and `memorypack` decode in parallel.
- The `cabmaps` maps and the `videos` Timeline passes run in parallel (`RunInParallel`, sized from free memory and threads).
- Bundle ranges are balanced by bytes (`AssetsManager.ByteBalancedRange`).

The `unity` step stays sequential: every chunk writes into one shared Unity project (skeleton, plugins, folder `.meta` files).

1. **The output policy above**: packed small files (the 91k lip-sync and 245k audio files), finer profiles (audio and video only in `full`).
2. **Build the Bundle CAB map per chunk in parallel, then merge.** It is one process over the whole block, the longest of the three maps.
3. **Make the `videos` passes cheaper.** Each of the three passes loads the whole chunk. One child per chunk applying all three filters would load it once.
4. **Share encoded textures across converters.** Ranges and continuations re-encode textures that other processes already wrote. A content cache on disk keyed by CAB and path ID would skip the repeats.
5. **Don't re-verify chunk MD5 in the `assets` step** when the `vfs`/`index` ledger already verified the same chunk bytes.
6. **Parent process memory.** The parent once held 22 GB with no children running. Profile it: likely the catalogue, the ledger or the MD5 digests.
7. **Group exports by dependency.** Ordering a range's assets by referenced CABs would load fewer dependency bundles per converter and cause fewer restarts.
8. **Faster or parallel texture encoding inside a converter.** Decoding and encoding run single-threaded per texture. With few converters (a small PC), encoding large textures on a few threads would help. GPU decoding helps only if decoding, rather than PNG compression, turns out to dominate.
9. **Finish the remaining corpus stages** (ENDFIELD.md item 7) and the file-type routing and skip policy.

## Handover checklist

For anyone picking this up:

1. Read this handbook, then ENDFIELD.md "Remaining work".
2. Build the solution with 0 warnings and run every test program.
3. Run one bundle chunk with `decompile-game … --steps assets --verify-assets --max-chunks 1` on a frozen build. Expect a 16-converter machine to finish a 900 MB chunk in about 5 minutes.
4. Check `git log` for the latest work; commit messages explain intent and carry measurements.
5. Before a long run, check free memory and that no stale AnimeStudio processes or `run.lock` remain.
