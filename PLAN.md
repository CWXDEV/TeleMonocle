# TeleMonocle implementation plan

Planning baseline: 18 November 2026. The first prototype is implemented; verified behaviour, measurements, and remaining gates are recorded in [docs/PROGRESS.md](docs/PROGRESS.md).

## 1. Product goal

Build a fast desktop alternative to Microsoft Photos that opens local images, videos, and music, and saves trimmed copies of videos. Use C#, .NET 11, and Avalonia with no browser embedding. Prioritise low memory use, quick file opening, and a shared Windows/macOS/Linux codebase.

Start with Windows 11 x64 as the primary target and publish the source on GitHub under MIT. Windows development builds are unsigned. Linux x64 gets real-device testing next. macOS Arm64 remains an untested source target for the initial GitHub release. Add Windows Arm64 and other architectures when native dependencies and testing are available. Mobile is outside the initial scope.

## 2. Required first-release features

| Area | Behaviour |
| --- | --- |
| Open files | File picker, drag and drop, command-line paths, and OS Open With integration. An Explorer selection of photos or videos opens in one new window with Previous and Next. A selection of songs starts one music queue. Separate opens can run independently. |
| Images | Fit to window, actual size, zoom, pan, fullscreen, previous/next file, EXIF orientation, and a basic information panel. Rotation initially affects the view only. |
| Video | Play/pause, seek, volume/mute, fullscreen, playback speed, duration/current position, and audio-track selection. |
| Music | Use the same playback engine; support seeking, volume, track metadata, optional cover art, and a small in-memory queue. |
| Video trimming | Select start/end points, preview the range, and save a new file with progress and cancellation. Include both fast copy and accurate export. |
| General | Keyboard controls, accessible names/focus, light/dark themes, persisted settings, remembered window position/size/maximized state, and understandable unsupported/corrupt-file errors. |

Initial format targets, subject to a tested codec matrix:

- Images: JPEG, PNG, BMP, WebP, and GIF. Validate animated GIF decoding separately; retain only a bounded frame cache.
- Video: MP4/MOV with H.264/AAC, WebM with VP8/VP9/Opus, and common MKV combinations. HEVC and AV1 depend on the shipped decoders and available hardware.
- Audio: MP3, FLAC, WAV, AAC/M4A, and Ogg Vorbis/Opus.

Containers and codecs must be tested separately. An MP4 extension alone does not establish playback support. Publish the actual supported combinations per platform.

Later features can include crop/rotate exports, TIFF/HEIF/AVIF/RAW, subtitles, audio trimming, playlists, richer metadata, and optional library browsing. Do not introduce a permanent library scanner, database, cloud account, or background service for the initial viewer.

## 3. Technology decisions

| Component | Proposed choice | Decision gate |
| --- | --- | --- |
| Runtime/language | .NET 11 (`net11.0`), stable C# 15 | Pin the current stable SDK in `global.json`; use central package versions and locked restores. |
| Desktop UI | Avalonia 12.1.6 baseline, compiled XAML bindings | Verify current patch and native media adapter compatibility before scaffolding. |
| UI state | Small MVVM view models; CommunityToolkit.Mvvm source generators where useful | Avoid reflection-based discovery and a general application host unless required. |
| Images | Avalonia/Skia-backed decoding for supported formats | Verify orientation, colour handling, decode scaling, animation, and disposal; add a codec only for a demonstrated gap. |
| Video/audio | LibVLCSharp + LibVLC as the first candidate | Prove Avalonia 12/.NET 11 integration, rendering, memory, and native packaging on all three OSes. |
| Trimming | Pinned FFmpeg and ffprobe executables, invoked only when needed | Verify export codecs, output accuracy, cancellation, native distribution, and licences. |
| Settings | Small JSON file using source-generated System.Text.Json | Use the OS application-data directory and safe file replacement. |
| Release build | Evaluate Native AOT against normal self-contained publishing | Choose measured startup/RAM improvements after native interop and accessibility pass. |

.NET 11.0.100 / runtime 11.0.0 and Avalonia 12.1.6 are current at this planning baseline. SDK 11.0.100 is now installed and pinned for the implementation.

LibVLCSharp is a practical starting point because it provides an existing Avalonia integration and cross-platform media support. This is not evidence that it has the lowest overhead. If the prototype exposes excessive memory, incompatible UI packages, or rendering problems, compare libmpv using the same fixtures. Ship one playback backend. Do not carry two engines as permanent fallbacks.

Prefer hardware decoding and direct rendering where supported. Prove controls, resizing, fullscreen, DPI changes, and native surface composition work; initially place transport controls outside the video surface to reduce overlay integration risk. Avoid copying every decoded frame into managed bitmaps.

Sources: [.NET downloads](https://dotnet.microsoft.com/en-us/download/dotnet), [.NET 11 announcement](https://devblogs.microsoft.com/dotnet/announcing-dotnet-11/), [Avalonia releases](https://github.com/AvaloniaUI/Avalonia/releases), [LibVLCSharp](https://github.com/videolan/libvlcsharp), [mpv manual](https://mpv.io/manual/stable/), [Avalonia Native AOT](https://docs.avaloniaui.net/docs/deployment/native-aot).

## 4. Small, extensible architecture

Start with three production projects and focused tests:

```text
src/
  TeleMonocle.Desktop/       Avalonia views, view models, startup, OS adapters
  TeleMonocle.Core/          Media models, navigation, trim requests, service contracts
  TeleMonocle.Media/         Image decoding, playback adapter, FFmpeg runner
tests/
  TeleMonocle.Core.Tests/
  TeleMonocle.IntegrationTests/
```

- Desktop references Core and Media. Core has no UI, native-media, or OS dependencies.
- Keep small boundaries for image loading, playback, export, and platform integration. Add interfaces at these boundaries rather than wrapping every class.
- Use one active media session. Switching media cancels pending work and releases previous decoder resources. Reject stale async results during rapid navigation.
- Keep OS-specific activation, file associations, media keys, and power-management code behind platform adapters; split projects later only if necessary.
- Future features are compiled modules registered explicitly. Avoid runtime assembly plugins initially, preserving AOT compatibility and startup simplicity.
- Native playback is in-process for lower overhead; accept that a native decoder crash can terminate the app. FFmpeg export runs in a short-lived child process.
- Each launch is an independent process/window. Window placement uses the last closed window as the next-launch default, saved atomically to avoid corruption when instances close together. Restore normal bounds and maximized state, and clamp placement to the current monitors/work area after display or DPI changes.

## 5. Memory and performance design

- Load playback libraries on the first audio/video request, not when opening an image or empty window. Validate actual native loading behaviour in the prototype.
- Stream compressed media from disk; never load an entire video or song into a byte array.
- Decode images near the display size where the decoder genuinely supports this. Scaling after full decoding does not reduce the peak allocation.
- Inspect dimensions before decoding. A 100-megapixel RGBA image needs about 381 MiB for one pixel buffer alone. Use bounded previews or reject an allocation that exceeds the chosen safety limit; do not promise unrestricted full-resolution viewing within a small RAM budget.
- Bound image and thumbnail caches by decoded bytes. Keep only the current display image by default; allow limited neighbour prefetch if measurements justify it. Virtualise any later filmstrip.
- Dispose native frames, bitmaps, media handles, cancellation sources, and event subscriptions promptly. Do not force garbage collection or trim the process working set to disguise usage.
- Cancel obsolete image loads, seeks, and thumbnail jobs. Debounce expensive work while scrubbing; cap worker concurrency and export jobs at one initially.
- Use on-demand rendering. Stop unnecessary UI timers when idle or paused, and throttle progress updates. Audio mode creates no video surface.
- Pause video when minimised by default; continue music playback. Request sleep inhibition only while appropriate for active playback.
- Use workstation GC initially. Treat AOT, runtime settings, decoder buffers, and prefetch as measured choices rather than assuming a flag reduces total memory.

Provisional engineering targets, not guarantees:

| Scenario | Initial goal |
| --- | --- |
| Empty shell, after settling | <=100 MiB private committed memory on the Windows reference machine |
| Ordinary 12 MP JPEG, fit to a 1080p window | <=180 MiB total private committed memory, with decode peak recorded separately |
| Idle window or paused image | Average CPU below 1% of one logical core over 60 seconds |
| Warm open of a local 12 MP JPEG | 95th percentile <=300 ms to visible image on the reference SSD machine |
| Repeated navigation | No sustained growth after cache and decoder warm-up across 1,000 switches |
| Video and export | Establish codec/resolution-specific budgets in the prototype; record peak RAM, CPU, GPU memory, frame drops, and power behaviour |

Record hardware, OS, build mode, cache state, and fixture details with results. Measure Release builds outside the debugger. Include native allocations and any child processes; report working set separately from private commit. On Linux and macOS, record appropriate process metrics without treating unlike OS counters as directly equivalent. Gate unexplained regressions above 10% after establishing a stable baseline.

## 6. Video trimming behaviour

The UI presents start/end handles, timestamp entry, selected duration, range preview, and Save copy. Keep export details out of the normal workflow except the meaningful choice between speed and accuracy.

1. Probe streams and duration on demand. Validate `0 <= start < end <= duration` and reject unsupported export combinations before starting.
2. **Fast copy:** copy compatible compressed streams without re-encoding. Cuts are constrained by usable seek/keyframe boundaries and may not match the selected frame. Show that limitation and the effective range when it can be established; do not label the result frame accurate.
3. **Accurate export:** decode and re-encode the selected video interval using a tested output profile. Aim to match source presentation frames at the requested boundaries; use presentation timestamps for variable-frame-rate media. Audio precision is also bounded by encoding and packetisation. Explain that re-encoding takes longer and may change quality.
4. Offer compatible MP4 H.264/AAC and WebM VP9/Opus profiles only where the shipped build supports the encoders. Select a default after the codec/distribution decision; do not silently choose an unavailable encoder.
5. Define stream mapping explicitly. Initially preserve the selected audio track, video orientation/aspect, and safe relevant metadata. Tell the user when extra tracks, subtitles, or HDR metadata will not survive an export; require an explicit compatible choice rather than silently damaging colour or track content.
6. Keep the original untouched. Write to a temporary file beside the destination, validate successful output, then rename into place. Never resolve source and output to the same file; use normal save-dialog overwrite confirmation for an existing destination.
7. Run FFmpeg with structured argument lists, without a shell. Drain progress/error streams asynchronously and bound stored logs. Support paths containing spaces and Unicode.
8. Support cancellation, disk-full errors, process failure, cleanup, and exit handling. Close input/output handles so files can be moved immediately after completion.

Acceptance fixtures cover non-keyframe starts, variable frame rate, non-zero timestamps, rotated phone video, silent clips, multiple audio tracks, very short clips, and long recordings. Compare exported presentation timestamps and A/V sync; checking FFmpeg's exit code alone is insufficient.

Sources: [FFmpeg seeking and stream copying](https://ffmpeg.org/ffmpeg.html), [FFmpeg distribution terms](https://ffmpeg.org/legal.html). Track exact native build configuration and corresponding notices/source obligations before distributing codecs.

## 7. Delivery sequence and acceptance gates

| Phase | Deliverable | Completion gate |
| --- | --- | --- |
| 0. Technical prototype | .NET 11/Avalonia shell, one image, one video/audio session, one trim, preliminary AOT build | Verify the core path on Windows, choose the playback backend, and capture memory, startup, and packaging findings. Linux real-device testing follows. |
| 1. Image viewer | Open flows, image navigation, zoom/pan, orientation, fullscreen, basic metadata | Large and corrupt files fail safely; rapid navigation remains responsive; resources return to a bounded steady state. |
| 2. Audio/video | Shared player, transport controls, queue, track selection, platform power handling | Seek, EOF, device changes, fullscreen, and repeated switching pass; hardware/software decode paths are measured. |
| 3. Trimming | Range editor, preview, copy/accurate exports, progress, cancellation | Timestamp/A/V sync fixtures pass; original is unchanged; failures leave no misleading completed file. |
| 4. Windows release | Associations, installer/portable package, accessibility, measured release build | Opens media from Explorer on a clean machine without a developer SDK; all core features and performance gates pass. |
| 5. Cross-platform releases | Selected Linux package formats. A macOS bundle is deferred pending real-device validation. | Verify native dependencies, activation, permissions, display backends, and the same feature corpus on clean supported systems. |

Run build and core tests on Windows, macOS, and Linux from the outset. Add native integration checks where runners support them and retain real-device checks for GPU rendering, audio output, and power behaviour. Test Linux Wayland and X11 explicitly; if one needs a compatibility path, state it in the supported-platform matrix.

Select minimum OS versions from the intersection of .NET 11, Avalonia, and the chosen media binaries, then publish a tested OS and architecture matrix. Use unsigned Windows builds and platform-specific assets. Before publishing binary downloads, verify the third-party notices, corresponding source, and relinking requirements for the exact package. Linux packaging requires native dependency checks.

### Later work — Windows installer and uninstall

- Package the Windows x64 Native AOT build with Inno Setup. Install for the current user without administrator rights and provide an uninstall entry in Windows Installed apps. Continue offering the portable ZIP.
- Create a Start menu shortcut for the installed copy while preserving any shortcut that points to a portable copy. Offer registration for **Open with** and the **Send to → Play in TeleMonocle** shortcut as optional setup choices. Use the existing Explorer registration and cleanup commands.
- Before removing the installed files, remove the Start menu shortcut, Open with entries, and Send to shortcut owned by that installation. Offer a separate checkbox to delete saved preferences and window placement. Preserve user media, Windows default-app choices, and registrations that belong to another copy of TeleMonocle.
- Verify install, upgrade, and uninstall on a clean Windows account. Launch the installed app from Start, check Explorer integration when selected, confirm that uninstall removes the installed payload and its shell entries, and verify both choices for saved settings.

## 8. First implementation slice

Install and pin .NET 11, scaffold the three projects, and create a minimal window that opens a JPEG, plays an MP4 and MP3, and exports a selected MP4 interval. Measure that slice on all three OSes before expanding the interface. Its output should be a backend decision, tested version set, format matrix, reproducible benchmarks, and a concrete next-phase backlog.
