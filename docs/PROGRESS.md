# TeleMonocle progress report

## 20 November 2026

These checks used a Windows x64 Native AOT development build. See the [Windows build instructions](DEVELOPMENT.md#build-for-windows) to create a local build.

| Area | Completed |
| --- | --- |
| Interface | Compact light and dark themes, a single toolbar for photo controls, wider Windows caption buttons, and matching Settings and Queue menus. Removed the shortcut and file-type footer. Errors and export results appear below the toolbar when needed and can be dismissed. |
| Playback | Replaced Play and Pause text with icons. The seek bar updates up to about 30 times per second and continues moving on hover. Elapsed time shows tenths of a second. Scrubbing and paused seeking still work. |
| Queue | Photos, videos, and songs opened together share an ordered list in one window. **Open selected** jumps to a file, and **Add files…** appends to the queue. Consecutive songs advance automatically. The file counter has more spacing, and the unavailable arrow is dimmed at either end. |
| Branding | Added the cleaned mint-and-charcoal logo to the title bar and embedded the Windows icon in the project. Windows extraction verified the 16 px and 32 px versions in Debug and Native AOT executables. |

### Performance and validation

- Median time from process launch to the first observed video frame fell from **1.85 s to 0.76 s** when switching from the previous Debug build to Native AOT. Each build ran the same local MP4 three times on the development PC.
- Windows checks covered switching themes, play and pause, hovering and dragging the seeker, dismissing file errors, opening a mixed Explorer selection, opening a queued video, audio auto-advance, and disabled navigation at both ends of the queue.
- The Windows suite passed all **88 tests** across Core, desktop, and native media/export integration.

### Release checks still open

- Validate the unsigned Windows build on a clean Windows x64 installation. Before publishing binary downloads, complete the [redistribution checks](../THIRD-PARTY-NOTICES.md#before-publishing-binaries). The app source and artwork use the [MIT license](../LICENSE).
- Test Linux on a real device using the [Linux smoke test](LINUX-TESTING.md). macOS remains untested for the initial GitHub release.
- Recheck the two existing Avalonia DirectComposition diagnostics during broader Native AOT device validation.

## 19 November 2026 baseline

The first implementation slice is present. Windows Native AOT now publishes and runs. Phase 0 is not complete: broader AOT validation and real-device macOS/Linux validation remain open.

## Verified locally

- .NET SDK 11.0.100 / runtime 11.0.0, C# 15, Avalonia 12.1.6, LibVLCSharp 3.10.2, Windows LibVLC package 3.0.24.
- Native Windows shell, rendered 4000×3000 JPEG, native 720p H.264/AAC video, and functioning pause controls observed in the running app.
- Core tests: 44. Native media/export integration tests: 20. Desktop tests: 20. Total: 84 passing on Windows. Four registry cases skip on other OSes.
- Integration fixtures exercise accurate non-keyframe trimming, output duration/A/V start alignment, fast-copy decoding, cancellation cleanup/retry, refusal to overwrite, original-file hashing, and native media handle disposal.
- Headless tests verify scaled JPEG preview/full decoding, actual EXIF-rotated pixels, corrupt-file cleanup, and cancelled decode recovery.
- FFmpeg/ffprobe 9.0.2 Gyan essentials installed in the ignored `.tools` directory; archive checked against the provider's SHA-256.
- Dependency graphs resolved for Windows, Linux, and macOS into separate lockfiles. This establishes dependency availability, not runtime portability.
- Visual Studio Build Tools 2026 18.12.1 installed with the C++ desktop workload, MSVC 14.52.37025, and Windows SDK 10.0.26100.0. Installer reported success and no reboot required.
- Published Windows x64 Native AOT executable; checked shell startup and native H.264/AAC video rendering/pause in that executable. Module inspection confirmed native LibVLC and no `coreclr.dll` in the AOT video process.

## Initial memory observations

Release JIT build, outside the debugger, Ryzen 7 5800X3D, Windows build 26300, 1180×800 window. Each run settled for five seconds and sampled once per second for ten samples. These are process counters; they do not include GPU allocations.

| Scenario | Mean private commit | Mean working set | CPU, % of one logical core | Native VLC loaded |
| --- | --- | --- | --- | --- |
| Empty window | 173.2 MiB | 139.9 MiB | 3.68% | No |
| 12 MP JPEG, scaled preview | 190.1 MiB | 156.3 MiB | 3.62% | No |

`RTSSHooks64.dll` was injected in both runs. Treat these numbers as development-machine observations, not a clean baseline or minimum hardware claim. User monitoring settings were not changed. Native VLC lazy loading is confirmed for these two scenarios.

The original image path used full-size decoding and a second pixel buffer. An earlier single-process snapshot showed roughly 330 MiB private commit. The revised path decodes JPEG previews near the viewing size directly into an Avalonia bitmap, and loads full pixels on 1:1. Separate-run measurements above show the current implementation; the earlier snapshot is not a controlled comparative benchmark.

These initial RTSS-injected runs missed the provisional memory/CPU targets. The subsequent clean comparison below supersedes them for the current baseline. Decode peaks, startup percentiles, and repeated navigation/video measurements remain to be established. No working-set trimming or forced GC is used.

## RTSS-free JIT / Native AOT comparison

After the user closed RTSS, published AOT and normal Release builds were measured in fresh processes using the same machine, window size, fixture, five-second settling period, and ten one-second samples. No detected overlay modules were loaded. CPU timing now ends with the sampling interval, before module and hardware queries.

| Build / scenario | Mean private commit | Mean working set | CPU, % of one logical core |
| --- | --- | --- | --- |
| JIT, empty | 119.0 MiB | 139.0 MiB | 1.39% |
| AOT, empty | 103.3 MiB | 95.5 MiB | 1.54% |
| JIT, 12 MP JPEG preview | 134.2 MiB | 153.5 MiB | 2.16% |
| AOT, 12 MP JPEG preview | 125.0 MiB | 103.1 MiB | 0.31% |

`coreclr.dll` was present only in the JIT processes. Native VLC remained unloaded in all four image/empty scenarios. Raw reports are in ignored `artifacts/memory-{jit,aot}-{empty,image}-clean.json` files. These are preliminary single-run observations, not statistically established CPU or startup comparisons; GPU memory and decode peaks are excluded. The image memory target is met in these runs. The <=100 MiB empty-window target is narrowly missed, and idle CPU still needs investigation and longer sampling.

Native AOT publish emits two upstream Avalonia 12.1.6 DirectComposition interop diagnostics involving `CreateTargetForHwnd`. Avalonia tracks this in [issue #22817](https://github.com/AvaloniaUI/Avalonia/issues/22817), with a [fix merged to main](https://github.com/AvaloniaUI/Avalonia/pull/22820). The current tested shell/video paths work; the diagnostics remain visible and un-suppressed. Keep the pinned stable dependency until a suitable stable fix is available, then revalidate composition/device paths.

## Open gates

1. Extend Native AOT checks to file dialogs, trimming, accessibility, fullscreen/DPI changes, and graphics-device recovery. Revisit the upstream DirectComposition diagnostics when a stable Avalonia fix is available. This is a working development build, not a release-qualified AOT configuration.
2. Run the configured Windows/Linux/macOS CI jobs after this repository is connected to GitHub; they have not been submitted or run here. Verify GUI playback on real macOS and Linux devices, including Wayland/X11 behaviour.
3. Extend the current synthetic codec corpus with real-world files, HEVC/AV1/10-bit variants, damaged/truncated files, long recordings, and HDR rendering. Rotation, silent clips, variable frame rate, non-zero timestamps, multiple tracks, and HDR-tag rejection are now covered by generated fixtures.
4. Verify the complete native file-dialog/save flow, drag/drop, scrubbing, fullscreen/DPI changes, decoder/device changes, and rapid switching/close cancellation. The Windows automation tool could inspect the shell/video controls but could not reliably target native file-dialog controls in this session.
5. Add GIF animation, optional music cover art, macOS/Linux file associations, accessible application icon, installers, and distribution notices as later phases. Music metadata/queue and audio-track selection are implemented. Multiple independent instances are an explicit requirement; single-instance activation is excluded.

Playback backend remains the LibVLC candidate. Package size and memory must be measured on clean target systems before calling that choice final.

## Expanded validation and native engine lifetime fix

The user reports successful playback and trimming with several personal videos. No format-specific details or private media were collected.

Added regression coverage for:

- Silent video in both trim modes, with no unwanted audio stream.
- Two audio tracks plus subtitles: fast copy retains them; accurate export follows the documented first-audio/no-subtitle policy.
- A 90-degree phone-style display matrix: fast copy retains it; accurate export rotates the pixels and removes the matrix, avoiding double rotation.
- Variable frame rate: output retains both tested frame intervals and the expected frame count/duration.
- Non-zero starting timestamps, with a normalised two-second accurate output.
- Synthetic PQ-tagged video: accurate export refuses it; fast copy retains its tags. This tests metadata policy, not HDR colour fidelity.
- Corrupt video, overlapping exports, cancellation cleanup/retry, and repeated native playback with exclusive file-handle checks.

Repeatedly constructing and releasing the original LibVLC engine produced roughly 18 extra Windows handles per file. In a diagnostic run, counts grew from 606 to 826 over thirteen sessions and settled at 825. Repeating the sessions with one engine avoided that growth. The application now lazily creates one engine per window, disposes individual sessions when files change, and disposes the engine only when closing. A thirteen-session regression test checks that handle growth stays bounded after warm-up; it does not claim a long-duration memory soak has been completed.

Shutdown also waits for the file-open gate before releasing the engine, covering the case where a cancelled older open outlives a newer request that failed validation. Broader rapid-switch/close interaction testing remains open.

The updated AOT development build is published separately at `artifacts/publish/win-x64-aot-validated`, keeping the user's earlier running build available. Existing upstream Avalonia AOT diagnostics remain unchanged.

Windows Open With registration and persisted theme/volume settings are now implemented. Recommended next implementation slice: music queue/metadata UI and audio-track selection. Cross-platform CI, packaging, and longer resource/performance checks remain release gates.

## Multiple instances and remembered window placement

User requirement: multiple copies must be allowed to run at the same time, with window size and position remembered. The plan no longer calls for redirecting file opens into a single existing instance.

Each launch remains an independent process/window. Window placement now loads at startup and saves when a window actually closes. The most recently closed window supplies the default for the next launch. The saved record contains normal client size in logical units, screen position in pixels, and maximized state; closing minimized/fullscreen retains normal geometry without reopening minimized/fullscreen.

Placement is fitted to a current monitor's working area and scaling, including frame size when available. Invalid/missing settings do not prevent startup. Writes use generated JSON metadata for AOT, unique temporary files, complete-file replacement, and bounded retries for concurrent Windows renames. There is no background settings timer or instance lock.

Validated the published `artifacts/publish/win-x64-aot-multiwindow` build with two simultaneous Windows processes. Closing the first left the other running. After moving/resizing the first, a fresh process restored the exact captured frame geometry: 1171×832 pixels at (153,106), corresponding to saved client size 1169×800 at window position (146,106). Maximized state also restored; returning to normal recovered those same frame bounds. These are test observations, not hard-coded defaults; subsequent user moves are saved normally.

The 20 added automated cases cover 24 simultaneous settings writers, malformed/missing/unwritable settings, negative monitor coordinates, small/high-DPI work areas, independent window closure, normal/maximized placement restoration, and cancelled closes. They passed alongside the existing 39 tests. Real macOS/Linux placement and display-layout changes remain unverified.

After resuming the interrupted UI check, opened two fresh AOT processes, closed the empty window, confirmed the image window remained responsive, and then closed it. Both exited cleanly, settings remained valid, and the user's subsequently saved geometry was preserved. No test instances remain running.

## Preferences and Windows file registration

Added a Settings flyout with Dark/Light/System appearance, saved volume, and Windows Add/Remove Open with controls. Themes apply per window; shared palettes also cover the image stage, trim panel, info panel, status bar, and buttons. The source-generated JSON store saves only changed preferences on close and merges under a short exclusive file lock, avoiding stale-instance overwrites. Existing window-placement JSON stays compatible and reuses the same complete-file replacement helper.

Added per-user Windows capabilities, image/video/audio ProgIDs, application SupportedTypes, and OpenWithProgIDs entries. Quoted commands and the Document selection model launch independent windows. Default extension values and Explorer UserChoice values are never written. Removal is scoped to this application's entries and refuses requests from an older/different executable path. Registration is available in the UI or without UI through the two documented command-line switches.

Published `artifacts/publish/win-x64-aot-settings`. Its registration command exited successfully, and snapshots of JPG/MP4/MP3 default ProgIDs/UserChoice hashes were unchanged. In the actual AOT UI, selected Light and volume 0, closed, confirmed the saved values, and reopened successfully in Light. Existing upstream compositor diagnostics remain visible and unchanged.

Explorer listed TeleMonocle in the generated JPEG's Open with menu. Selecting it opened the image in a new process while the existing empty window stayed open. Restored Dark/75 in that first window and closed it, then closed the unchanged Light/0 image window: the saved defaults remained Dark/75. Both test application processes exited cleanly. Registration remains available for the latest AOT build.

Added 21 regression cases for defaults/normalisation, mute persistence, concurrent merging, bounded lock contention/recovery, independent themes, stale/unchanged windows, cancelled closes, registration quoting, document launches, preserving other handlers/defaults, registration ownership, and invalid executables. All 80 tests passed; new registry tests use private temporary branches rather than real file associations.

## First-media startup delay and plugin cache

The user reported roughly a minute waiting after selecting a recording in a fresh viewer window. Its metadata was readable in 0.16 seconds: five-minute, 5120×1440, 60 fps AV1 video with AAC audio. A fresh AOT output reproduced a 25.97-second native engine initialization delay, before opening the recording; the complete process reached displayed frames at 26.88 seconds. The output had no `plugins.dat`, so VLC discovered modules by scanning/loading plugin DLLs. Warm-path tests had hidden this first-use cost. No security setting or exclusion was changed; the exact cause of any additional DLL-loading latency was not established.

Added a Windows cache-generation command and automatic build/publish targets for the build machine's matching architecture, following [VideoLAN's plugin-cache recommendation](https://docs.videolan.me/libvlcsharp/docs/best_practices.html). Publish checks that the cache exists, and cross-published Windows architectures must generate it on the matching target before distribution. Cache generation happens during building/publishing, keeping image-only launches lazy and avoiding background initialization or scanning.

Local AOT observations with that same recording:

| Scenario | Native engine initialization | First displayed frame observed |
| --- | --- | --- |
| Fresh output without plugin cache | 25.97 s | 26.88 s from process start |
| Output with generated plugin cache | 0.02 s | 0.96 s from process start |
| Cached output copied to a new directory | 0.49 s | 6.53 s from process start |
| Fresh window, actual Open file flow on 19 November | 0.30 s | 3.64 s after picker return |

The last flow used the application's Open file button and native dialog. Actual video rendering was observed, with D3D11VA AV1 hardware decoding on the Radeon RX 9070 XT. Remaining first-use decoder/output loading accounts for some variability; these are individual observations, not cold-cache percentiles or a guaranteed one-second startup. The original full minute was not reproduced exactly.

Opt-in `TELEMONOCLE_STARTUP_LOG` records picker return, gate acquisition, previous-media release, engine/surface setup, native VLC messages, first displayed-frame statistics, and stop duration. It is disabled during ordinary use. Raw logs remain in ignored `artifacts/startup-*.log` files. All 80 tests passed after the change, and the final AOT publish succeeded with its 260,709-byte x64 plugin cache and the same two upstream compositor diagnostics.

Latest build: `artifacts/publish/win-x64-aot-cached`. Windows Open with registration now points there. Test application windows were closed after validation.

## Audio track selection

Videos with multiple audio tracks now offer a selector beside playback speed. Accurate trim uses the selected audio stream. Fast copy retains all streams. The exporter matches audio stream order and rejects a selection if VLC and FFmpeg report different audio stream counts.

Windows integration tests switched to a stereo track in both MP4 and MKV and confirmed that the accurate trim included that stream. The MP4 fixture used custom container track IDs. The fast-copy test confirmed that a selection still preserves both tracks. The Windows desktop UI was checked with a two-track fixture. Music metadata and queue controls remain the next Phase 2 features.

## Music metadata and queue

The current music session reads title, artist, and album as VLC discovers local tags during playback. Each window holds a queue of up to 200 file paths. It can add multiple files, play a selected entry, move forward or back, and advance on natural playback end. Opening a song directly starts a new queue. Optional cover art remains pending.

The Windows desktop UI opened two generated FLAC tracks through the same picker, advanced to the second at end of playback, then returned to the first using Previous track. The first song displayed all three tags. The native integration test also verifies tag values and a natural end event.

Dropping one or more songs onto a window now uses the same queue as Add music. It starts playback in an empty viewer and appends without interrupting media already playing. A headless Avalonia test sends a two-file drop to one of two windows and verifies append order and queue independence. Explorer Open with uses the Document launch model, so it opens files individually when the command is available.

Added a separate per-user **Send to → Play in TeleMonocle** shortcut and a `--play-queue` startup command. The Windows Explorer check sent two selected FLAC files to a single viewer window, showed both queue entries, and advanced to the second song. All 84 tests pass. The installed shortcut points to the new Windows AOT build.

## Grouped Explorer Open

Image and video associations now use a Windows Player verb backed by an out-of-process selection handler. Each invocation opens one independent viewer with Previous and Next for the selected files. The viewer loads one media item at a time. The registered COM class ID is tied to the executable path so activation can follow the selected build after an upgrade.

The registered Native AOT handler received one JPG and two MP4 files in a single shell item array. Keyboard navigation reached both videos and returned to the previous item in the same window. Explorer’s ordinary Open command for two files of an isolated test extension launched one additional window. That test association was removed. The 84-test suite passed, the Windows x64 publish succeeded, and user defaults were preserved.

Audio associations now use the same Player verb. The registered AOT audio handler received a FLAC and an MP3 in one shell selection, added both to one queue, and advanced to the MP3. All 84 tests passed. The current-user registration and Send to shortcut point to the grouped-audio build.

## Windows resource soak and audio-output handle leak

Added `scripts/Measure-MediaSoak.ps1` and a separate diagnostic executable that drives the production window/open/close code in a normal Release JIT process. The harness waits for displayed video frames or advancing audio time, checks exclusive access to released files, and samples resources after every 20 switches. It uses 100 warm-up opens followed by 1,000 measured switches: 500 JPEG opens, 250 video opens, and 250 audio opens. Fixtures are two 4000×3000 JPEGs, a five-second 1280×720/30 fps H.264/AAC MP4, and a five-second stereo 48 kHz FLAC. Both audio fixtures are silent.

Reference machine: Ryzen 7 5800X3D, Radeon RX 9070 XT, Windows build 26300, .NET 11.0.0. The actual window and native video output run with the user's saved placement. These measurements include the diagnostic harness and previously loaded playback libraries; they are not image-only startup baselines or GPU-memory measurements. No forced GC or working-set trimming is used. The UI heartbeat is stopped before measuring idle CPU.

The first complete run failed the handle gate. Handles rose from 1,517 after warm-up to 2,034 after 1,000 switches and a 60-second idle interval. First/last-quarter mean handle growth was 403.8 against a limit of 32. Private commit increased by 28.4 MiB between those quarters, below the 10%/20 MiB growth allowance. GDI objects remained at 27, and USER objects returned to 51. UI heartbeat p95/max were 62.8/78.2 ms, with no interval above 250 ms. All released files unlocked, 20 bursts of 22 overlapping opens resolved to the newest valid image, and six close-during-load cases completed. Raw report: `artifacts/soak/soak-20261119-155048.json`.

An audio/image-only run reproduced the handle growth. A separate console reproduction without RTSS gained about one handle per playback, whether creating or reusing a media player. Selecting dummy audio or DirectSound removed that linear growth. The pinned [LibVLC 3.0.24 MMDevice source](https://github.com/videolan/vlc/blob/3.0.24/modules/audio_output/mmdevice.c#L1234) creates an initialization semaphore and omits its destruction from both cleanup paths. Windows playback now selects DirectSound to avoid that native leak; other platforms keep their existing audio-output selection. The native regression test now checks 100 sessions after 13 warm-up sessions, so a one-handle-per-session leak exceeds its limit. All 84 tests pass with the workaround.

The complete rerun with DirectSound passed all resource, file-unlock, overlapping-open, and close-cancellation checks. Handles finished at 1,484 versus 1,493 after warm-up; first/last-quarter mean growth was -1.6. Private-commit growth between those quarters was 32.5 MiB against a 40.2 MiB allowance. GDI objects stayed at 27 and USER objects finished at 51. UI heartbeat p95/max were 62.6/77.7 ms with no intervals above 250 ms. Open-to-ready p95 was 478 ms across the mixed corpus; this is not the image-only startup target. The run took 342 seconds. Raw report: `artifacts/soak/soak-20261119-160333.json`; log: `artifacts/soak-1000-directsound.log`.

RTSS was injected into the GUI runs. The initial full run measured 5.26% of one logical core while idle and the rerun measured 4.66%. Both exceed the provisional target and do not establish an overlay-free viewer baseline. These are individual observations, not evidence of a CPU improvement. RTSS settings were not changed. The separate console reproduction confirmed that the handle leak also occurs without its hook. Audio-device changes and full Native AOT/device qualification remain release gates.

Published the updated Windows x64 Native AOT development build at `artifacts/publish/win-x64-aot-soak`. The native smoke log confirmed DirectSound selection, stereo audio-output initialization, and displayed video frames 0.92 seconds after launch. Module inspection found LibVLC and no `coreclr.dll`; shutdown completed normally. Its x64 plugin cache is present. The two existing Avalonia compiler diagnostics remain visible, and VLC logged a `SetThumbNailClip` error during surface teardown. Raw smoke log: `artifacts/soak-aot-smoke.log`. The 1,000-switch soak qualifies the JIT diagnostic process, not the entire AOT feature/device matrix. Explorer registration and Send to were not changed.

Normal solution locked restore passed. AOT publishing uses separate `obj/packages.windows.aot.lock.json` files because its runtime identifier and implicit compiler/linker packages differ from the normal dependency graph; the checked-in platform lockfiles remain usable by ordinary locked restores.

## Clean 60-second idle measurements

After the user closed RTSS, launched fresh processes of the unchanged `win-x64-aot-soak` build with startup logging disabled. Each settled for five seconds, then sampled for 60 seconds. Module inspection confirmed no detected overlay hooks, no `coreclr.dll`, and no LibVLC loading in either image/empty scenario. Hardware and OS were unchanged from the soak reference machine. No monitoring settings were changed by the diagnostic scripts.

| AOT scenario | Mean private commit | Maximum sampled private commit | Mean working set | CPU, % of one logical core |
| --- | --- | --- | --- | --- |
| Empty window | 108.6 MiB | 116.3 MiB | 95.4 MiB | 0.00% |
| 12 MP JPEG preview | 128.1 MiB | 135.9 MiB | 105.4 MiB | 0.00% |

CPU is rounded to two decimal places. Both runs meet the idle CPU target; the image meets its 180 MiB settled-memory target, while the empty window still exceeds 100 MiB. These sampled maxima exclude startup/decode peaks. The new measurements establish clean idle observations, not startup percentiles or proof of a memory regression against the earlier shorter runs. Raw reports: `artifacts/memory-aot-{empty,image}-rtss-free-60s.json`.

A fresh JIT diagnostic process also loaded the mixed image/video/audio corpus for 100 warm-up opens and 20 additional switches, then measured idle CPU for 60 seconds with the diagnostic heartbeat stopped. It averaged 0.052% of one logical core with no overlay hook detected. Handles finished at 1,443 versus 1,442 after warm-up, and all file-unlock, overlapping-open, and close-cancellation checks passed. This clean idle check used 120 opens; the complete 1,000-switch resource validation is recorded separately above. Raw report: `artifacts/soak/rtss-free-idle-after-warmup.json`. All diagnostic processes exited.

## Windows low-memory mode

`--low-memory` selects software UI rendering for that launch. GPU UI rendering remains the default. The Windows GPU stack accounted for most of the difference in a diagnostic comparison. A minimal themed window used about 106 MiB with GPU rendering, while the full viewer used about 18 MiB with software rendering. A size-optimized AOT build and alternate GPU paths did not reduce empty-window commit enough to adopt. In the 5120×1440 original-pixel zoom probe, the 95th percentile animation callback interval was 29.4 ms in software and 12.8 ms with the default GPU path. Callback intervals are a responsiveness proxy rather than measured presentation frame times.

| Windows x64 AOT scenario | Mean private commit | CPU, % of one logical core |
| --- | --- | --- |
| Default GPU, empty | 108.6 MiB | 0.00% |
| Default GPU, 12 MP JPEG preview | 128.1 MiB | 0.00% |
| Low-memory, empty (first run) | 53.2 MiB | 3.41% |
| Low-memory, empty (repeat) | 17.6 MiB | 0.00% |
| Low-memory, 12 MP JPEG preview | 26.1 MiB | 0.00% |

Each sample ran for 60 seconds after a five-second settling period, with no overlay hook detected. Both low-memory empty samples met the 100 MiB target. The first missed the CPU target and the cause of the variation is unresolved. Raw reports are in `artifacts/memory-low-mode-*-60s.json`. The default GPU samples use the preceding build with the same graphics configuration.

The published `win-x64-aot-memory-options` build passed the Windows UI checks for image preview, original pixels, fullscreen, the Settings flyout, and video pause and seek. The paused seek changed the slider and displayed frame while the elapsed-time label retained its previous value. Native video used D3D11VA hardware decoding and DirectSound audio output. All 84 automated tests passed.

The 1,000-switch Release JIT soak also passed in low-memory mode. Handles finished at 554 versus 555 after warm-up. Between the first and last quarters, mean private commit grew by 2.4 MiB against a 25.3 MiB allowance and mean handles grew by 8.5 against a limit of 32. The longest UI heartbeat interval was 77.8 ms. File unlocking, overlapping opens, and closing during loads all passed. RTSS was injected during this run, which measured 0.078% idle CPU over 60 seconds after cycling the media. Raw report is in `artifacts/soak/soak-20261119-215313.json`.

Fixed the paused seek clock in `win-x64-aot-paused-seek`. Slider and arrow-key seeks now update both the playhead and elapsed-time label without restarting playback polling. In the published AOT build with `--low-memory`, seeking via the slider moved the clock from 00:00:09.603 to 00:02:24.467. A Right Arrow seek with focus on the Play button then advanced it by five seconds, and playback stayed paused. All 84 automated tests passed.

Verified the Windows AOT **Save copy** flow with the native save dialog. Fast copy saved a path containing spaces and Unicode and produced a 2.517 s MP4 from a 2.497 s selection. A queued progress callback replaced the success message with “Exporting · 100%”. The `win-x64-aot-trim-status` build ignores progress once the corresponding export finishes or is cancelled. An accurate export from 0.978 to 2.993 s displayed the saved path and produced a 2.033 s MP4. Both outputs retained H.264/AAC streams and decoded without errors. The original SHA-256 matched and the output directory contained no partial files. All 84 automated tests passed. WebM and cancellation remain covered by automated tests rather than this native dialog check.

`scripts/Publish-WindowsPortable.ps1` builds an unsigned x64 Native AOT development ZIP with the matching LibVLC runtime and plugin cache. Omitting the other architectures, linker libraries and debug symbols reduced the expanded payload from 513.27 to 142.14 MiB. The ZIP is 64.15 MiB and includes dependency provenance and launch instructions. FFmpeg stays separate.

Extracted the ZIP into a fresh directory outside the repository and launched it with Windows System32 as the only PATH entry and no `DOTNET_ROOT` variables. The synthetic MP4 opened from a path with spaces and Unicode, displayed frames, and closed with exit code 0. The process loaded LibVLC without `coreclr.dll`. This was on the development machine. Clean Windows x64 validation and the public redistribution checks remain open. Report is in `artifacts/windows-portable-smoke.json`.

`dumpbin /dependents` inspected all 327 packaged executables and DLLs. Every listed import resolved to a packaged DLL, a Windows API set, or a System32 DLL on the reference host. No Visual C++ Redistributable imports appeared. Full results are in `artifacts/windows-portable-imports.csv`. This check covers binary imports and leaves runtime loading and behavior on a clean Windows image open. Windows Sandbox is present as an optional feature on the reference host and is currently disabled.

Deferred clean Windows check. When ready, enable Windows Sandbox from **Turn Windows features on or off** and restart if prompted. Open Sandbox, copy in `artifacts/portable/TeleMonocle-win-x64-dev.zip` and the synthetic JPEG and MP4 from `artifacts/soak`, then extract and run the viewer before installing any developer tools. Confirm the app opens, displays the JPEG, plays and seeks the MP4, and closes cleanly. Record the Windows build and any missing DLL or launch errors. [Microsoft’s Windows Sandbox setup guide](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-install)

Refreshed the native UI with a lavender accent in both themes, a simpler start screen, and smaller playback controls. Video fills more of the window by default. **Trim** reveals the edit panel and stays enabled for toggling whenever an export is idle. The Windows preview showed video playback and the expanded trim controls. The `win-x64-aot-ui-refresh` build displayed a 12 MP image and its file information. All 84 tests passed.

The `win-x64-aot-playback-bar` build uses a compact, rounded dock below the native video surface. It fades after four seconds without pointer or keyboard activity during playback and stays visible while paused, trimming, or operating the controls. The dock keeps its layout space so the video does not resize during fades. The Windows AOT check showed the bar hidden during playback, revealed after pointer activity over the native video, and visible when paused. All 84 tests passed with the final idle delay.

Updated current-user Explorer registration and the Send to music shortcut from `win-x64-aot-grouped-audio` to `win-x64-aot-playback-bar`. The video selection handler launched the new executable, and the MP4 default association entries matched their pre-update values.

The `win-x64-aot-video-overlay` build places the playback controls in a native Windows popup anchored over the video. The video retains the same size as the bar fades, and opening Trim moves the overlay above that panel. The Windows title row now combines the filename, viewer actions, and window buttons. Verified seeking and Trim in the Windows preview, then checked idle fade and pointer reveal on the shell-launched AOT build. All 84 tests passed. Explorer and Send to point to the overlay build, and the MP4 default was preserved. Other platforms retain the docked player and native title bar.

## Playing several audio tracks together

The audio selector is now a flyout with a checkbox per track, so any combination can play at once (for example game audio plus a microphone). The first checked track stays on; mute silences playback. Switching between single tracks works as before, with no restart.

LibVLC 3 decodes one audio track per input, and audio slaves proved unreliable in probes: attaching a pre-mixed sidecar made VLC report early ends and lose position on seek. With two or more tracks checked, FFmpeg instead writes a playback copy to `%TEMP%\TeleMonocle\audio-mix`: video, subtitles, and fonts are stream-copied, and the checked tracks are summed into one FLAC track (`amix`, `normalize=0`, each track padded from the file start). Mono-only mixes stay mono; otherwise mono tracks go to both speakers at full level and surround folds to stereo. Playback then reopens the copy at the same position, speed, pause state, and subtitle choice, so sync, seeking, and volume come from a single input. The original keeps playing while the copy is written, and the flyout shows progress. The copy is deleted when the mix changes, the media closes, or the app exits; leftovers older than a day are purged at startup. MP4 timed-text subtitles are converted to SRT, and subtitles that still cannot go into Matroska are dropped from the copy.

Trim preview plays whatever playback plays, so it hears the mix. Accurate export encodes the checked tracks mixed into one. Fast copy still copies the video and every original track unchanged, and adds the mix as the first, default audio track (AAC, FLAC in Matroska, Opus in WebM, MP3 in AVI), so the result plays the mix while keeping the separate tracks. Restarting the app for subtitle styling reopens the original with the first checked track only.

The Audio and Subtitles pickers now use a bordered dropdown style (`Button.picker` in `Themes/Controls.axaml`) with an icon and chevron, and an accent border while open. Tracks are named once: "Track 2", or "Track 2 · Mic (English)" when the file has a title or language; LibVLC's own "Track N" placeholder is dropped.
