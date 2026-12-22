# Components distributed with DVideoEditor

## Media tools

FFmpeg and FFprobe are separate executable programs invoked by DVideoEditor. They are unmodified copies of the Windows x64 [Gyan essentials 9.0.2 build](https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2). Copyright the FFmpeg developers and contributors. The build enables GPL and version 3 components. See FFmpeg-LICENSE.txt for the GNU General Public License, version 3.

[Corresponding FFmpeg source snapshot](https://github.com/FFmpeg/FFmpeg/tree/946fcce07b6dcd0331c8cc609192aeff5e1924f8) · [Build provider, configuration and libraries](https://www.gyan.dev/ffmpeg/builds/) · [Source archive on the R10 release](https://github.com/dhruv-bajaj/DVideoEditor/releases/download/R10/FFmpeg-9.0.2-source.tar.gz)

Run `ffmpeg.exe -buildconf` in the application folder for the configuration of the bundled build.

## .NET

The application includes the .NET and Windows Desktop runtimes. Their license files and runtime notices are included next to the executable. [Runtime source](https://github.com/dotnet/runtime) · [Windows desktop source](https://github.com/dotnet/wpf)

These notices apply to the respective third-party components. No license is granted for DVideoEditor by this document.
