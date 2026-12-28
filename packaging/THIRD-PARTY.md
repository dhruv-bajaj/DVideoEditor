# Components distributed with DVideoEditor

## Media tools

FFmpeg and FFprobe are separate executable programs invoked by DVideoEditor. They are unmodified copies of the Windows x64 [Gyan essentials 9.0.2 build](https://github.com/GyanD/codexffmpeg/releases/tag/9.0.2). Copyright the FFmpeg developers and contributors. The build enables GPL and version 3 components. See FFmpeg-LICENSE.txt for the GNU General Public License, version 3.

[Corresponding FFmpeg source snapshot](https://github.com/FFmpeg/FFmpeg/tree/946fcce07b6dcd0331c8cc609192aeff5e1924f8) · [Build provider, configuration and libraries](https://www.gyan.dev/ffmpeg/builds/) · [Source archive on the R10 release](https://github.com/dhruv-bajaj/DVideoEditor/releases/download/R10/FFmpeg-9.0.2-source.tar.gz)

Run `ffmpeg.exe -buildconf` in the application folder for the configuration of the bundled build.

## NAudio.Core and NAudio.WinMM 2.2.1

[NAudio](https://github.com/naudio/NAudio) provides the Windows audio output for standalone preview tracks.

MIT License

Copyright (c) 2023 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## .NET

The application includes the .NET and Windows Desktop runtimes. Their license files and runtime notices are included next to the executable. [Runtime source](https://github.com/dotnet/runtime) · [Windows desktop source](https://github.com/dotnet/wpf)

These notices apply to the respective third-party components. No license is granted for DVideoEditor by this document.
