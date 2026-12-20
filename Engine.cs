using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Luma;

static class Engine
{
    static async Task<string> Execute(string tool,params string[] args)
    {
        var links=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WinGet","Links",tool+".exe");
        var folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Microsoft","WinGet","Packages","Gyan.FFmpeg.Essentials_Microsoft.Winget.Source_8wekyb3d8bbwe");
        var installed=Directory.Exists(folder)?Directory.EnumerateFiles(folder,tool+".exe",SearchOption.AllDirectories).FirstOrDefault():null;
        var info=new ProcessStartInfo(installed??(File.Exists(links)?links:tool)){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
        };
        foreach(var a in args)info.ArgumentList.Add(a);
        using var p=Process.Start(info)!;
        var output=p.StandardOutput.ReadToEndAsync();
        var error=p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        if(p.ExitCode!=0)throw new IOException((await error).Trim());
        return await output;
    }

    public static async Task<Clip> Probe(string path)
    {
        if(!File.Exists(path))throw new FileNotFoundException("Missing video: "+path);
        using var data=JsonDocument.Parse(await Execute("ffprobe","-v","error","-show_entries","format=duration:stream=codec_type","-of","json",path));
        var types=data.RootElement.GetProperty("streams").EnumerateArray().Select(x=>x.GetProperty("codec_type").GetString()).ToArray();
        if(!types.Contains("video"))throw new InvalidDataException("No video stream");
        double duration=double.Parse(data.RootElement.GetProperty("format").GetProperty("duration").GetString()!);
        string temp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".jpg");
        try{
            await Execute("ffmpeg","-v","error","-i",path,"-frames:v","1","-vf","scale=320:180:force_original_aspect_ratio=decrease",temp);
            using var stream=File.OpenRead(temp);
            var poster=new BitmapImage();
            poster.BeginInit();
            poster.CacheOption=BitmapCacheOption.OnLoad;
            poster.StreamSource=stream;
            poster.EndInit();
            poster.Freeze();
            return new Clip(path,duration,types.Contains("audio"),0,duration){Poster=poster};
        } finally{ File.Delete(temp); }
    }

    public static async Task Render(Clip[] clips,string destination)
    {
        string folder=Path.Combine(Path.GetTempPath(),"Luma-"+Guid.NewGuid());
        Directory.CreateDirectory(folder);
        string output=Path.Combine(Path.GetDirectoryName(destination)!,Guid.NewGuid()+".mp4");
        try{
            // Normalize segments separately to bound decoder memory on long timelines.
            for(int i=0;i<clips.Length;i++){
                var c=clips[i];
                await Execute("ffmpeg","-v","error","-ss",c.Start.ToString("F6"),"-i",c.FilePath,
                    "-f","lavfi","-i","anullsrc=r=48000:cl=stereo","-map","0:v:0","-map",c.Audio?"0:a:0":"1:a:0",
                    "-t",c.Length.ToString("F6"),"-vf","scale=1920:1080:force_original_aspect_ratio=decrease:force_divisible_by=2,pad=1920:1080:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30",
                    "-c:v","libx264","-preset","veryfast","-crf","19","-pix_fmt","yuv420p","-af","apad","-ac","2","-ar","48000","-c:a","aac","-b:a","192k",Path.Combine(folder,i+".mp4"));
            }
            string list=Path.Combine(folder,"list.txt");
            await File.WriteAllLinesAsync(list,clips.Select((c,i)=>$"file '{i}.mp4'"));
            await Execute("ffmpeg","-v","error","-f","concat","-i",list,"-c","copy","-movflags","+faststart",output);
            File.Move(output,destination,true);
        } finally{File.Delete(output);Directory.Delete(folder,true);}
    }
}
