# Building and releasing locally

Everything is built on the release machine. GitHub Actions no longer builds the native libraries; the `Build` workflow is manual-only and consumes the committed prebuilts.

## Prerequisites

- Visual Studio 2026 Build Tools (18.x) with the C++ workload (v145 toolset) and Windows SDK 10.0.26100. No Visual Studio 2022 is needed. `build-native.ps1` builds the `.vcxproj` files with MSBuild; for a CMake build of `AnimeStudio.Ooz/CMakeLists.txt`, use the `Visual Studio 18 2026` generator.
- .NET 10 SDK (the managed build also targets .NET 8 and 9; set `DOTNET_ROLL_FORWARD=Major` when only .NET 10 is installed)
- PowerShell 7 (`pwsh`)
- GitHub CLI (`gh`) signed in with write access to the repository

## 1. Native libraries (only when native sources changed)

`AnimeStudio.Libraries` holds the prebuilt HLSLDecompiler, Ooz, `AnimeStudio.ACL.*` and FBXNative DLLs together with `NATIVE-MANIFEST.json`. The manifest records the source commit, toolchain, MSVC version, Windows SDK, FBX SDK and SHA-256 hash of each DLL. FBXNative is built only when the Autodesk FBX SDK 2020.3.11 is installed (or `-FbxSdkDir`/`FBX_SDK_DIR` points at another install); otherwise the committed DLL is kept. FMOD is a vendor binary and stays as committed. Every project builds at warning level 4 and the script treats warnings as errors. Builds are reproducible: two runs of `build-native.ps1` on the same commit, in any output directories, give byte-identical DLLs, so the hashes in the manifest can be checked by rebuilding.

To check FBX export end to end, export a mesh with an animation and re-read the file with the FBX SDK:

```powershell
dotnet run --project AnimeStudio.CLI.Tests -c Release -- fbx-export <folder-with-chk-files> <animator-name> <clip-name> D:\work\probe.fbx
```

Commit the native source changes first. The script refuses to build sources that differ from `HEAD`, because the manifest has to name their commit.

```powershell
pwsh -NoProfile -File .\build-native.ps1 -OutputDirectory D:\work\native-<date> -Install
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet run --project AnimeStudio.CLI.Tests -c Release
dotnet run --project AnimeStudio.Utility.Tests -c Release
dotnet run --project AnimeStudio.CorpusClassifier.Tests -c Release
git add AnimeStudio.Libraries
git commit -m "Libraries: rebuild native DLLs at <commit>"
```

`AnimeStudio.CLI.Tests` checks that each committed DLL loads and exports the entry points that AnimeStudio binds to. Set `ANIMESTUDIO_ENDFIELD_ANIMCLIP_JSON_DIR` to a folder of locally exported Endfield AnimationClip JSON files to also decode real ACL clips through `AnimeStudio.ACL.DB`. Never commit those files.

## 2. Managed build and tests

```powershell
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet build AnimeStudio.slnx -c Release --no-incremental   # must report 0 warnings, 0 errors
dotnet run --project AnimeStudio.CLI.Tests -c Release
dotnet run --project AnimeStudio.Utility.Tests -c Release
dotnet run --project AnimeStudio.CorpusClassifier.Tests -c Release
git push origin main
```

## 3. Portable package

Build from a clean checkout of the commit to release. The output directory must not exist yet.

```powershell
pwsh -NoProfile -File .\build-portable.ps1 -Tag vX.Y.Z -OutputDirectory D:\work\release-vX.Y.Z
```

The script publishes self-contained CLI and GUI builds and copies the tracked native DLLs. It records the source commit, SDK, runtimes and native hashes in `release-build.json`, then extracts the archive and runs the extracted CLI to verify it. It writes `AnimeStudio-Endfield-vX.Y.Z-win-x64.zip` and its `.sha256` file.

## 4. Publish

```powershell
$tag = 'vX.Y.Z'
$commit = git rev-parse HEAD
$zip = "D:\work\release-$tag\AnimeStudio-Endfield-$tag-win-x64.zip"
git tag $tag $commit
git push origin $tag
gh release create $tag $zip "$zip.sha256" --verify-tag --title "AnimeStudio Endfield $tag" `
  --notes "Self-contained Windows x64 AnimeStudio Endfield CLI and GUI. Source commit: $commit."
```

The `Build` workflow can still publish from CI with `gh workflow run build.yml --ref main -f release_tag=vX.Y.Z`. That path runs the same `build-portable.ps1` with the committed native DLLs.
