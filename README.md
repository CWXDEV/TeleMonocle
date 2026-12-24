<p align="center">
  <img src="src/TeleMonocle.Desktop/Assets/TeleMonocle.png" width="112" height="112" alt="TeleMonocle logo">
</p>
<h1 align="center">TeleMonocle</h1>
<p align="center">Open local photos, videos, and music in one queue. Trim and crop videos on your desktop.</p>

## What it does

- View JPEG, PNG, BMP, WebP, and the first frame of GIFs. Zoom, pan, fit to the window, or view at original size.
- Play videos and music with a smooth seek bar, playback speed, volume, audio-track selection, and song metadata.
- Choose a subtitle track or **Off** from the playback controls. Set the font, size, and bold style for text subtitles in Settings, then choose **Restart to apply** to pick up where you left off.
- Open photos, videos, and songs together in one **Queue**. Jump to a file with **Open selected** or use **Add files…** to append to the list.
- Trim a video or crop it with a draggable, resizable box.
- Use dark, light, or system appearance. The viewer remembers its window placement and playback volume.

TeleMonocle uses .NET, Avalonia, and LibVLC. It works on local files.

## Platforms

| Platform | Status |
| --- | --- |
| Windows 11 x64 | Primary target and tested on the development machine. Portable development builds are unsigned. |
| Linux | Source configuration included. Real-device testing is next, starting with X11. [Linux test guide](docs/LINUX-TESTING.md) |
| macOS | Source and CI configuration are included. Desktop playback is untested. |

## Run from source

Install the .NET SDK selected by [global.json](global.json). On Linux, install LibVLC and its native dependencies first. [Linux setup](docs/LINUX-TESTING.md)

```sh
dotnet restore TeleMonocle.slnx --locked-mode
dotnet run --project src/TeleMonocle.Desktop -c Release --no-restore
```

Choose **Open…** or drag files onto the window. The picker accepts multiple files. You can also pass a file path after `--` when running from the command line.

On Windows, extract the whole portable ZIP before running `TeleMonocle.exe`. Build an unsigned development ZIP from source with the portable packaging script. [Windows build instructions](docs/DEVELOPMENT.md#build-for-windows)

Choose **Settings → Add to Start menu** to list TeleMonocle under **All apps** for your Windows account. If you move the portable folder, choose **Add to Start menu** again from its new location.

### Update on Windows

In a versioned Windows x64 portable release, choose **Settings → Check for updates**. Enable **Check for updates on startup** to check in the background each time TeleMonocle opens. If that check finds a newer release, a banner at the top of the window offers **Update and restart app** and **Postpone update**. Postponing hides the banner until the next time TeleMonocle opens. You can also choose **Update and restart** in Settings. Either way, TeleMonocle downloads and verifies the release, then replaces the packaged files. Your media and settings stay where they are. Close any other TeleMonocle windows before applying an update. Older builds without **Check for updates** need one manual download from the release page. [GitHub releases](https://github.com/CWXDEV/TeleMonocle/releases)

### Open with on Windows

In **Settings**, choose **Add to Open with** for your Windows account. Select the media in Explorer, then choose **Open with → TeleMonocle** when Windows offers the command. Files delivered together appear in one queue. Separate Explorer invocations open separate windows.

The arrows beside the file count and **Alt+Left** or **Alt+Right** move through the queue. Explorer's plain **Open** follows the Windows default for the file type. Register again if you move the executable or upgrade from a Media Viewer development build.

Turn on **Settings → Reuse window for new videos** to open a single video in a running TeleMonocle window and replace its current queue item. The rest of the queue stays in place.

### Trim or crop a video

Choose **Edit** in the playback controls. Drag the start and end handles on the timeline to select the part to keep. Choose **Save copy** to export the highlighted range.

Enable **Crop video** and drag inside the box to move it. Drag an edge or corner to resize it. **Save copy** keeps the area inside the box using **Accurate export**.

- **Fast copy** retains the streams and may cut at nearby keyframes. With several audio tracks checked, it adds their mix as the default audio track.
- **Accurate export** re-encodes to MP4 or WebM with the checked audio tracks mixed into one. It omits other tracks, subtitles, and metadata and rejects detected HDR.

The Windows portable ZIP includes FFmpeg and ffprobe. For a Windows source build, use the tools script. On Linux or macOS, install FFmpeg and ffprobe with your package manager. [Tool setup](docs/DEVELOPMENT.md#ffmpeg-for-trimming)

## Development

- [Build, test, and package](docs/DEVELOPMENT.md)
- [Project roadmap](PLAN.md)
- [Development measurements and release checks](docs/PROGRESS.md)

## License and credits

TeleMonocle's own code and artwork are licensed under MIT, copyright 2026 CWXDEV. The dependencies have their own terms. [MIT license](LICENSE) · [Credits](CREDITS.md) · [Third-party notices](THIRD-PARTY-NOTICES.md)
