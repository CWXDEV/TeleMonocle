# Building and testing TeleMonocle

Install the .NET SDK specified in [global.json](../global.json). Windows restores LibVLC from NuGet. Linux uses the system LibVLC and its plugins. The macOS project restores the VideoLAN native package, with desktop playback still untested. [Linux setup and smoke test](LINUX-TESTING.md)

```sh
dotnet restore TeleMonocle.slnx --locked-mode
dotnet build TeleMonocle.slnx -c Release --no-restore
dotnet test TeleMonocle.slnx -c Release --no-build
```

The export integration tests require FFmpeg and ffprobe with libx264, AAC, VP9, and Opus encoding. Windows file-association tests use temporary registry keys. The CI workflow runs builds and tests for Windows, Linux, and macOS when the repository is pushed to GitHub. [CI workflow](../.github/workflows/build.yml)

## Build for Windows

Run these commands from the repository root in x64 PowerShell 7. Native AOT requires Visual Studio Build Tools with the **Desktop development with C++** workload and a Windows SDK.

```powershell
./scripts/Publish-WindowsPortable.ps1 -ArchiveName TeleMonocle-win-x64-local.zip
```

The script creates an unsigned local-evaluation ZIP under `artifacts/portable`. Extract the entire ZIP and launch `TeleMonocle.exe`. The ZIP includes the x64 LibVLC runtime, FFmpeg and ffprobe, and dependency notices. The script smoke-tests the extracted ZIP before making it available. Windows CI and the tagged release workflow use the same script.

To publish to a folder for local testing:

```powershell
dotnet publish src/TeleMonocle.Desktop -c Release -r win-x64 --self-contained -o artifacts/publish/win-x64
dotnet publish src/TeleMonocle.Desktop -c Release -r win-x64 -p:PublishAot=true '-p:NuGetLockFilePath=obj/packages.windows.aot.lock.json' -o artifacts/publish/win-x64-aot
```

On Windows, the build generates LibVLC's plugin cache. Keep `plugins.dat` beside the matching plugins. If the build was cross-published, run `TeleMonocle.exe --generate-plugin-cache` on Windows of the matching architecture.

### Publish a GitHub release

Create an annotated `v*` tag on the commit to release. Put the user-facing change summary in the tag message.

```sh
git tag -a v0.2.0 -F path/to/release-notes.md
git push origin v0.2.0
```

GitHub Actions builds Windows and Linux x64 Native AOT archives in Release configuration. It publishes the release with the tag message as its notes after both packages pass their smoke tests and the uploaded assets are verified. Tags like `v0.2.4` become regular releases. [Release workflow](../.github/workflows/release.yml) · [Linux setup](LINUX-TESTING.md) · [Redistribution checklist](../THIRD-PARTY-NOTICES.md#before-publishing-binaries)

Use a tag of the form `vMAJOR.MINOR.PATCH` for in-app updates. Windows packaging records the tag version in `telemonocle-package.txt`. The app reads GitHub's public Atom feed, then uses the byte count and SHA-256 in the Windows ZIP's `.update.json` release asset to verify its download. Published prereleases can be offered when they use this tag format and have the matching metadata asset.

The Windows executable supports `--register-open-with` and `--unregister-open-with` for the current user. An exit code of 0 means success. Code 1 indicates a failed or unsupported operation. Code 2 means another build owns the registration.

To install the optional music shortcut for Explorer's **Send to** menu:

```powershell
./scripts/Set-ExplorerMusicQueue.ps1 -Executable 'path/to/TeleMonocle.exe'
```

Use the same script with `-Remove` to remove the shortcut.

## FFmpeg for trimming

For Windows source builds, install FFmpeg and ffprobe for local development:

```powershell
./scripts/Install-MediaTools.ps1
```

The script verifies the pinned SHA-256 for the default build and retains its licence and provenance under `.tools/ffmpeg`. The Windows ZIP puts both programs in `tools` beside the executable. On Linux or macOS, use the system package manager. The app also checks `TELEMONOCLE_FFMPEG_DIR` and PATH for both programs.

## Performance checks

Use `--low-memory` on Windows to select software rendering for the viewer UI. LibVLC still renders video separately. Fullscreen image zoom can be slower in this mode.

```powershell
./scripts/Measure-Memory.ps1
./scripts/Measure-Memory.ps1 -MediaPath 'C:/path/to/image.jpg'
./scripts/Measure-MediaSoak.ps1
```

Both scripts accept `-LowMemory`. The soak harness uses a Release JIT build with synthetic fixtures to check repeated opens, file unlocks, resource counts, and idle CPU. Set `TELEMONOCLE_STARTUP_LOG` to an absolute writable path to record startup and first-frame timings. The log can include file paths. [Measurements and release checks](PROGRESS.md)

## Project layout

| Project | Responsibility |
| --- | --- |
| `TeleMonocle.Core` | Media types, playback timing, validation, and settings contracts |
| `TeleMonocle.Media` | LibVLC sessions and FFmpeg exports |
| `TeleMonocle.Desktop` | Avalonia UI, image decoding, queues, and Windows Explorer integration |
