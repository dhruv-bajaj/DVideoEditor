using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Luma;

static class Engine
{
    static string Resolve(string tool)
    {
        string executable=tool+".exe";
        var bundled=Path.Combine(AppContext.BaseDirectory,executable);
        if(File.Exists(bundled))return bundled;
        var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WinGet");
        var link=Path.Combine(root,"Links",executable);
        if(File.Exists(link))return link;
        var folder=Path.Combine(root,"Packages","Gyan.FFmpeg.Essentials_Microsoft.Winget.Source_8wekyb3d8bbwe");
        return (Directory.Exists(folder)?Directory.EnumerateFiles(folder,executable,SearchOption.AllDirectories).FirstOrDefault():null)??tool;
    }

    static async Task<string> Execute(string tool,CancellationToken token,params string[] args)
    {
        token.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(Resolve(tool)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var a in args)info.ArgumentList.Add(a);
        using var process=Process.Start(info)??throw new IOException("Unable to launch "+tool);
        using var registration=token.Register(()=>{
            try{ if(!process.HasExited)process.Kill(entireProcessTree:true); }
            catch(InvalidOperationException){}
            catch(System.ComponentModel.Win32Exception){}
        });
        var output=process.StandardOutput.ReadToEndAsync();
        var error=process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(output,error).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0)throw new IOException((await error).Trim());
        return await output;
    }

    public static async Task<Clip> Probe(string path,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        if(!File.Exists(path))throw new FileNotFoundException("Missing media: "+path);
        path=Path.GetFullPath(path);
        using var data=JsonDocument.Parse(await Execute("ffprobe",token,"-v","error","-show_entries",
            "format=duration,format_name:stream=codec_type:stream_disposition=attached_pic","-of","json",path).ConfigureAwait(false));
        var format=data.RootElement.GetProperty("format");
        var streams=data.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        bool audio=streams.Any(s=>s.GetProperty("codec_type").GetString()=="audio");
        bool visual=streams.Any(s=>s.GetProperty("codec_type").GetString()=="video" &&
            !(s.TryGetProperty("disposition",out var d) && d.TryGetProperty("attached_pic",out var a) && a.GetInt32()!=0));
        if(!visual && !audio)throw new InvalidDataException("No video, image or audio stream found.");
        string container=format.GetProperty("format_name").GetString()??"";
        bool image=visual && !audio && (container.EndsWith("_pipe",StringComparison.Ordinal) || container is "image2" or "image2pipe" or "bmp" or "webp" or "png" or "jpeg");
        double duration=5;
        if(!image && (!format.TryGetProperty("duration",out var length) ||
            !double.TryParse(length.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out duration) ||
            !double.IsFinite(duration) || duration<=0))throw new InvalidDataException("Cannot determine media duration.");
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".png");
        try{
            if(visual)
                await Execute("ffmpeg",token,"-v","error","-i",path,"-map","0:V:0","-frames:v","1","-vf",
                    "scale=320:180:force_original_aspect_ratio=decrease",temp).ConfigureAwait(false);
            else
                await Execute("ffmpeg",token,"-v","error","-t","60","-i",path,"-filter_complex",
                    "[0:a:0]aformat=channel_layouts=mono,aresample=8000,showwavespic=s=320x150:colors=0x845EFF[wave]",
                    "-map","[wave]","-frames:v","1",temp).ConfigureAwait(false);
            using var stream=File.OpenRead(temp);
            var poster=new BitmapImage();
            poster.BeginInit();
            poster.CacheOption=BitmapCacheOption.OnLoad;
            poster.StreamSource=stream;
            poster.EndInit();
            poster.Freeze();
            token.ThrowIfCancellationRequested();
            return new Clip(path,duration,audio,0,duration){Kind=image?"Image":visual?"Video":"Audio",Poster=poster};
        } finally{ File.Delete(temp); }
    }

    public static async Task Render(Clip[] clips,string destination,int width=1920,int height=1080,string background="#141521")
    {
        if(clips.Length==0)throw new InvalidDataException("Add a scene before exporting.");
        if(width<=0 || height<=0 || width%2!=0 || height%2!=0)
            throw new ArgumentException("Export dimensions must be positive even numbers.");
        if(!Regex.IsMatch(background,@"\A#[a-fA-F0-9]{6}\z"))
            throw new ArgumentException("Choose a background color in #RRGGBB format.");
        foreach(var clip in clips){
            if(clip.Kind!="Background" && (clip.Missing || !File.Exists(clip.FilePath)))
                throw new FileNotFoundException("Relink missing media before exporting: "+clip.FilePath);
            if(!double.IsFinite(clip.Length) || clip.Length<=0 || clip.Start<0)
                throw new InvalidDataException("Invalid clip range.");
        }
        string folder=Path.Combine(Path.GetTempPath(),"Luma-"+Guid.NewGuid());
        string output=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(destination))!,Guid.NewGuid()+".mp4");
        Directory.CreateDirectory(folder);
        try{
            // Bound decoder memory by normalizing one scene at a time. Encode AAC
            // only once after joining to avoid inserting encoder delay at each cut.
            for(int i=0;i<clips.Length;i++){
                var c=clips[i];
                var args=new System.Collections.Generic.List<string>{
                    "-v","error","-f","lavfi","-i",$"color=c=0x{background[1..]}:s={width}x{height}:r=30",
                    "-f","lavfi","-i","anullsrc=r=48000:cl=stereo"
                };
                if(c.Kind!="Background"){
                    if(c.Kind!="Image")args.AddRange(["-ss",c.Start.ToString("F6",CultureInfo.InvariantCulture)]);
                    args.AddRange(["-i",Path.GetFullPath(c.FilePath)]);
                }
                if(c.Kind is "Image" or "Video"){
                    // The color source keeps the output at 30 fps and holds the
                    // last frame of a still image for exactly the selected time.
                    args.AddRange(["-filter_complex",
                        $"[2:V:0]scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1[fg];"+
                        "[0:v][fg]overlay=(W-w)/2:(H-h)/2:eof_action=repeat[v]","-map","[v]"]);
                }else args.AddRange(["-map","0:v:0"]);
                bool sourceAudio=c.Kind=="Audio" || (c.Kind=="Video" && c.Audio);
                args.AddRange(["-map",sourceAudio?"2:a:0":"1:a:0",
                    "-t",c.Length.ToString("F6",CultureInfo.InvariantCulture),"-c:v","libx264","-preset","veryfast",
                    "-crf","19","-pix_fmt","yuv420p","-af","apad","-ac","2","-ar","48000","-c:a","pcm_s16le",
                    Path.Combine(folder,i+".mov")]);
                await Execute("ffmpeg",CancellationToken.None,args.ToArray());
            }
            string list=Path.Combine(folder,"list.txt");
            await File.WriteAllLinesAsync(list,clips.Select((c,i)=>$"file '{i}.mov'"));
            await Execute("ffmpeg",CancellationToken.None,"-v","error","-f","concat","-i",list,
                "-c:v","copy","-c:a","aac","-b:a","192k","-movflags","+faststart",output);
            File.Move(output,destination,true);
        } finally{File.Delete(output);Directory.Delete(folder,true);}
    }
}
