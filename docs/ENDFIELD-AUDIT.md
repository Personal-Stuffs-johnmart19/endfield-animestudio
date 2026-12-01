# Endfield 1.7.2 coverage audit

What an unmodified Arknights: Endfield 1.7.2 install (VFS 29026241, GameAssembly SHA-256 `c4bc24d4…`) contains, and what AnimeStudio does with each kind of file. Counts come from `vfs-index` over `Endfield_Data\Persistent` with `StreamingAssets` as fallback (538,488 logical files in 1,247 chunks) and from the loose files of the install. Rows are ranked by file count.

Columns: **Open** = AnimeStudio reads and lists it; **Preview** = shows its decoded content; **Export** = writes a decoded form (raw = byte for byte). GUI means the main asset list for Unity data and *Endfield > Browse game data* for VFS files.

## VFS blocks

| Block (hash dir) | Files | Content | CLI | GUI | Status |
| --- | ---: | --- | --- | --- | --- |
| Bundle (`7064D8E2`) | 271,397 | Unity asset bundles (`.ab`) in 50 `.chk` chunks, 49 GB | Export per chunk with CAB maps (`--map_op CABMap,Load`); `decompile-game` exports all chunks | Open chunk in asset list; Unity previews (texture, mesh, animation YAML, shader, font, text, MonoBehaviour fields) | All maps built; full conversion unverified |
| JsonLip Korean/English/Japanese/Chinese | 91,129 | MemoryPack `LipSyncRawDataCriware` (lip-sync curves) | `memorypack-decode` verified all 91,129 records across four languages | Decoded JSON preview and export | Done |
| Terrain (`F84BF5E6`) | 63,692 | Custom `TRET` terrain tiles and layers | Raw | Hex preview, raw export | Gap: format not decoded |
| Streaming (`C3442D43`) | 61,481 | FlatBuffers-style streaming chunk data | Raw | Hex preview, raw export | Gap: schema not mapped |
| JsonData (`775A31D1`) | 43,207 | 39,195 MemoryPack binaries, 3,932 text JSON, 79 string pool blocks and their index | `memorypack-decode`: 39,195 of 39,195 exact, equal to the corpus | Decoded JSON preview and export (needs the Cpp2IL dump) | Done |
| DynamicStreaming (`23D53F5D`) | 3,054 | FlatBuffers-style scene streaming | Raw | Hex preview, raw export | Gap |
| Lua (`19E3AE45`) | 1,567 | XXTEA Lua sources and 2 Markdown files | Decrypted source | Source preview and export | Done |
| InitBundle (`0CE8FA57`) | 1,082 | Unity bundles of the first-run set | As Bundle | As Bundle (verified: 5,642 assets listed, 3,752 MonoBehaviours with fields) | Done |
| Table (`42A8FCA6`) | 799 | SparkBuffer tables | JSON | JSON preview and export | Done |
| Video (`55FC21C6`) | 747 | CRI USM (VP9, no audio) | MP4 with ffmpeg, else demuxed streams; `export-videos` adds the per-language soundtrack from the cutscene Timelines and Wwise banks | Export to MP4 / streams; Export videos with soundtrack (language selection); no in-app playback | Done (no playback) |
| IV (`A63D7E6A`) | 302 | Irradiance volume data | Raw | Hex preview, raw export | Gap |
| Audio, HotfixAudio, InitAudio, Audio{Chinese,English,Japanese,Korean} | 25 | Wwise AKPK packages (16 GB) | Split to decrypted BNK and WEM | Batch decompile or select languages in Export audio | Done |
| ExtendData (`D6E622F7`), InitialExtendData (`3C9D9D2D`) | 4 | CompressData records, path hashes, factory bone transforms | JSON | Decoded export | Done on 1.7.2, including 295,463 transform frames |
| BundleManifest (`1CDDBF1F`) | 1 | `manifest.hgmmap` | JSON paths, bundle records and dependency arrays | Summary preview and decoded export | Done on 1.7.2, including 373,175 asset records and 272,479 bundles |
| IFixPatchOut (`DAFE52C9`) | 1 | InjectFix patch for `Gameplay.Beyond` | Raw (the corpus `decode-ifix.py` reads it) | Hex | Gap |
| Unknown block 23 (`11A48078`) | 0 | Empty metadata in this build | Listed | Listed | n/a |

## Loose files of the install

| Files | Count | Content | CLI | GUI | Status |
| --- | ---: | --- | --- | --- | --- |
| `GameAssembly.dll` + `il2cpp_data/Metadata/global-metadata.dat` | 2 | IL2CPP code and metadata | `il2cpp-dump`: 62,019 types, 482,012 methods, DummyDll, address map, MemoryPack schema | *Dump managed code*, *Code browser* | Done (new) |
| `Endfield_Data/*.assets`, `level0`, `level1`, `globalgamemanagers`, `resources.assets.resS` | 9 | Plain Unity serialized files | Standard Unity export | Load File / Load Folder | Done |
| `il2cpp_data/Resources/*.dll-resources.dat` | 3 | .NET resource blobs of mscorlib, System.Data, System.Drawing | Not read | Not read | Out of scope |
| `Persistent/*.json`, `StreamingAssets/index_*.json` | 6 | VFS indexes and preferences (text) | Kept as evidence by `vfs-index` | Not listed | Text files |
| Launcher, CEF, Qt, SDK and anti-cheat files (`*.dll`, `*.exe`, `*.pak`, `*.qm`, `*.woff2`, …) | ~520 | Third-party runtimes, not game content | Not read | Not read | Out of scope |

## MonoBehaviour type trees

Endfield bundles carry serialized type trees: every sampled MonoBehaviour (all 3,752 in the InitBundle chunk, 18 in a sampled Bundle chunk) deserializes from the tree stored in the bundle, with or without dummy assemblies. The Cpp2IL dump's `DummyDll` folder is the fallback for objects without one; the GUI loads it automatically when a dump is open, and the asset preview names the script class, its assembly and which source the fields came from.

## Ranked remainder

1. Terrain `TRET` tiles (63,692 files): reverse the tile and layer layout.
2. Streaming and DynamicStreaming (64,535 files): map the FlatBuffers schemas from the IL2CPP dump (the readers are in `Gameplay.Beyond`).
3. IV and IFixPatchOut: the corpus has a separate InjectFix reader.
4. Run conversion across all bundle chunks and check output manifests for exclusions or partial assets.
5. Android ARM64 `libil2cpp.so`: metadata unwraps, binary initialization fails (see ENDFIELD.md).
