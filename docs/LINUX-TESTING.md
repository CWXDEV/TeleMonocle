# Linux smoke test

The Linux x64 release archive is built on Ubuntu 24.04. Install the native dependencies below, extract the archive, and run `./TeleMonocle` from the extracted directory. The archive includes .NET and uses the system LibVLC. On a Wayland session, install XWayland (`sudo apt install xwayland`).

Run these checks in a native Linux desktop session with the .NET SDK selected by [global.json](../global.json). The video surface uses LibVLC's X11 integration. Start with X11, then repeat the video checks under Wayland with XWayland if available. Record each session separately.

On Ubuntu 24.04, install the native dependencies:

```sh
sudo apt update
sudo apt install libvlc-dev libvlc5 vlc-plugin-base vlc-plugin-video-output libfontconfig1 ffmpeg
dotnet restore TeleMonocle.slnx --locked-mode
dotnet test TeleMonocle.slnx -c Release --no-restore
dotnet run --project src/TeleMonocle.Desktop -c Release --no-restore
```

Use your distribution's equivalent package names on other systems. FFmpeg and ffprobe are needed for trimming and the export tests. The app reads `TELEMONOCLE_FFMPEG_DIR` for a custom tools directory. [Ubuntu VLC packages](https://packages.ubuntu.com/source/noble/vlc)

| Area | What to check |
| --- | --- |
| Images | Open a JPEG and PNG. Check Fit, 1:1, zoom, pan, and fullscreen. |
| Video | Play a local H.264/AAC MP4. Check for a visible picture and audible sound, then pause, scrub while paused, resume, resize, and enter and leave fullscreen. |
| Queue | Open a photo, video, and song together. Confirm all three are listed in order and **Open selected** switches between them. |
| Audio | Open two songs and confirm playback advances to the next song. |
| Trim | Save a short copy to a new filename with FFmpeg installed and play the result. |
| Settings | Switch theme, close the viewer, and open it again to check that the setting is saved. |

For a GitHub issue, record the distribution and version, CPU architecture, desktop environment, session type (`echo "$XDG_SESSION_TYPE"`), and LibVLC version (`pkg-config --modversion libvlc`). Include the failed check, the media format or codec, and any terminal error. Use a sample you can share if the problem depends on the file.
