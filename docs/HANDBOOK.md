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
| `il2cpp` | Cpp2IL dump; protocol schema, registry and `.proto` | `il2cpp/` (DummyDll, il2cpp-map.json, memorypack-schema.json, protocol/) |
| `vfs` | Extract and decode every non-bundle VFS file | `vfs/` |
| `index` | Index every logical file (Persistent over StreamingAssets) with MD5 status | `index/vfs-index.jsonl` |
| `memorypack` | JsonData and JsonLip binary records to JSON | `json-decoded/` |
| `flatbuffers` | Managed-schema FlatBuffers to named JSON; native-schema ones decoded structurally | `flatbuffers/` |
| `terrain` | `TRET` terrain tiles to PNG and header JSON | `terrain/` |
| `iv` | Irradiance volume indexes, bricks and regions | `iv/` |
| `ifix` | InjectFix patches against the IL2CPP dump | `ifix/` |
| `cabmaps` | The three filtered CAB maps | `cabmaps/` |
| `assets` | Convert every bundle chunk | `assets/<block>/<hash>/<chunk>/` plus `_export-manifest.jsonl` |
| `loose` | Copy loose serialized files and startup data | `loose/` |
| `unity` | Optional Unity project | `unity-project/` |
| `report` | Coverage and failures | `decompile-report.json`, `failures.jsonl` |
| `resources` | Optional text/data repository tree | `<repo>/<platform>/` |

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
- **Remaining stages.** The corpus stages still outside AnimeStudio are listed in ENDFIELD.md "Remaining work", item 7: story TextAssets, table schemas and the feature catalogue, the code database, the native field-offset and constant map, a Ghidra-driving `native` step, and reports.

## Improvement backlog

Ranked by expected gain for the effort. Measure before and after each one.

1. **Write nothing in `--verify-assets`.** Converters write every PNG/FBX and then delete it. A discard sink for verify mode would remove most disk writes and some CPU.
2. **Use the scheduler for the other per-chunk loops.** The `unity` and `videos` steps and the `cabmaps` step still run their child processes one after another.
3. **Balance ranges by size.** Ranges split bundles by count, so some finish early and CPU drops near the end of a lone chunk. Split by bundle byte length (from the VFS metadata), or use smaller ranges.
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
