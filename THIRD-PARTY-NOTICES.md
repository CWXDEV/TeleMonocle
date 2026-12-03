# Third-party notices

TeleMonocle's original code and artwork use the [MIT license](LICENSE). The components below retain their upstream terms. NuGet versions and package hashes are pinned in the platform-specific lock files.

## App and runtime dependencies

| Component | Version | Upstream source and terms |
| --- | --- | --- |
| .NET runtime and Native AOT | 11.0.0 for the current Windows packages | MIT and runtime notices. [Source](https://github.com/dotnet/runtime/tree/v11.0.0) · [License](LICENSES/DotNet-LICENSE.txt) · [Notices](LICENSES/DotNet-THIRD-PARTY-NOTICES.txt) |
| Avalonia and Fluent | 12.1.6 | MIT. [Source](https://github.com/AvaloniaUI/Avalonia/tree/cf8e564674700348947e93ab19105f27afe859a9) · [License](LICENSES/Avalonia-LICENSE.md) |
| Avalonia ANGLE Windows natives | 2.1.27548.20260419 | BSD-style terms from the package. [Source](https://github.com/AvaloniaUI/angle/tree/1c89805903c1482166356d3b950d474973180e61) · [License](LICENSES/Angle-LICENSE.txt) |
| CommunityToolkit.Mvvm | 8.4.2 | MIT. [Source](https://github.com/CommunityToolkit/dotnet/tree/35dfe7b12da0e64384bfaec7ebc0883196a89f9f) · [License](LICENSES/CommunityToolkit.Mvvm-LICENSE.md) · [Notices](LICENSES/CommunityToolkit.Mvvm-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp and native assets | 3.119.4 | MIT and native notices. [Source](https://github.com/mono/SkiaSharp/tree/f568ac94dd768ef9a2f593537cfde2dd0d348ef5) · [License](LICENSES/SkiaSharp-LICENSE.txt) · [Native notices](LICENSES/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp and native assets | 8.3.1.3 | MIT and native notices. [Source](https://github.com/mono/SkiaSharp/tree/2888c737ad016d584c74525e2d35db5097ea8576) · [License](LICENSES/HarfBuzzSharp-LICENSE.txt) · [Native notices](LICENSES/SkiaSharp-HarfBuzzSharp-THIRD-PARTY-NOTICES.txt) |
| LibVLCSharp and its Avalonia adapter | 3.10.2 | LGPL-2.1-or-later. [Source](https://code.videolan.org/videolan/LibVLCSharp/-/tree/3082c09ca955131c705fc4767fde03e9c4a14999) · [License](LICENSES/LibVLCSharp-LICENSE.txt) |
| VideoLAN.LibVLC.Windows | 3.0.24 | The NuGet package declares LGPL-2.1-or-later. Check the terms of the exact native plugins and libraries when redistributing. [NuGet package](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows/3.0.24) · [VLC release source](https://download.videolan.org/pub/videolan/vlc/3.0.24/) · [VLC LGPL text](LICENSES/VideoLAN-COPYING.LIB.txt) · [VLC GPL text](LICENSES/VideoLAN-COPYING.txt) |
| VideoLAN.LibVLC.Mac | 3.1.3.2 | The NuGet package declares LGPL-2.1-or-later. The native package's component terms apply. [NuGet package](https://www.nuget.org/packages/VideoLAN.LibVLC.Mac/3.1.3.2) · [VLC LGPL text](LICENSES/VideoLAN-COPYING.LIB.txt) |
| MicroCom.Runtime | 0.11.6 | MIT. [Source](https://github.com/kekekeks/MicroCom/tree/76785efcafd91b5902fd19dd11145f6dd655b7b4) · [License](LICENSES/MicroCom-LICENSE.txt) |
| Tmds.DBus.Protocol | 0.94.1 | MIT. [Source](https://github.com/tmds/Tmds.DBus/tree/b4a7fed0b878f74cb54f7cca84d2889af4e596ba) · [License](LICENSES/Tmds.DBus-LICENSE.txt) |

## Build, test, and media tools

- Avalonia.BuildServices 11.3.2 uses MIT. Avalonia.Headless.XUnit uses the Avalonia license above. [BuildServices source](https://github.com/AvaloniaUI/Avalonia.BuildServices/tree/777f975b0a0cecf0311273711d56697212c558c0) · [BuildServices license](LICENSES/Avalonia.BuildServices-LICENSE.txt)
- The test suite uses xUnit.net under Apache-2.0 and Microsoft.NET.Test.Sdk under MIT. [xUnit.net](https://github.com/xunit/xunit) · [Microsoft VSTest](https://github.com/microsoft/vstest)
- FFmpeg and ffprobe run as external tools for trimming and cropping. The Windows portable ZIP bundles Gyan's static 9.0.2 essentials build, which includes libx264, libvpx and libopus. `LICENSES/FFmpeg` in the ZIP contains the provider's GPL v3 license, build configuration and source reference, archive URL, and pinned SHA-256. [Gyan builds](https://www.gyan.dev/ffmpeg/builds/) · [FFmpeg source for this build](https://github.com/FFmpeg/FFmpeg/commit/946fcce07b) · [FFmpeg licensing](https://ffmpeg.org/legal.html)

## Before publishing binaries

GitHub source publication can use this repository's MIT license and notices. The Windows portable ZIP is currently an unsigned local-evaluation package. A public binary release needs a separate audit of its exact contents.

- Match the shipped native LibVLC libraries and plugins to their exact corresponding source, build inputs, and required notices. The VLC release source link above identifies the upstream release family. Verify it against the binaries and include the corresponding materials required by the applicable terms. [VideoLAN redistribution guidance](https://www.videolan.org/legal.html)
- Native AOT compiles managed dependencies, including LGPL-covered LibVLCSharp, into the application executable. Verify an LGPL-compliant way to let recipients replace or relink the LGPL components before distributing that build. A regular .NET publish keeps the managed DLLs separate and is another packaging option to evaluate. [LGPL 2.1, section 6](https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html#SEC6)
- Make the corresponding source for the packaged FFmpeg build and its linked libraries available with the public binary release. The bundled build notice records the FFmpeg revision, configuration, and linked library versions. [FFmpeg licensing](https://ffmpeg.org/legal.html)
