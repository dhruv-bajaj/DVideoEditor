using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;

// The map lives outside the project. An original is the only path ever
// serialized, copied into a derived asset or passed to the export pipeline.
static class ProxyMedia
{
    const string Prefix="dvideo-proxy-v1-";
    internal readonly record struct Stamp(long Bytes,long Ticks){
        internal static Stamp Read(string path){
            var info=new FileInfo(path);
            return new(info.Length,info.LastWriteTimeUtc.Ticks);
        }
    }
    internal sealed record Entry(string Source,Stamp Original,string FileName,Stamp Generated){
        internal bool Valid(){
            try{return Original==Stamp.Read(Source) && Generated==Stamp.Read(FileName);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){return false;}
        }
    }
    internal sealed record Options(string Root,int Height,int Threshold,long Limit){
        internal string Folder=>Path.Combine(Path.GetFullPath(Root),"Proxies");
    }
    internal sealed record Info(int Width,int Height,bool Audio,double Duration,bool Alpha);
    internal static string Destination(string source,Stamp stamp,Options options){
        var key=FormattableString.Invariant($"{Path.GetFullPath(source).ToUpperInvariant()}|{stamp.Bytes}|{stamp.Ticks}|{options.Height}");
        return Path.Combine(options.Folder,Prefix+Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))+".mp4");
    }
    static bool Owned(FileInfo f)=>f.Name.Length==Prefix.Length+64+4 &&
        f.Name.StartsWith(Prefix,StringComparison.Ordinal) && f.Name.EndsWith(".mp4",StringComparison.Ordinal) &&
        f.Name.Substring(Prefix.Length,64).All(Uri.IsHexDigit) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint);
    static FileInfo[] Files(string folder){
        var dir=new DirectoryInfo(folder);
        if(!dir.Exists)return [];
        if(dir.LinkTarget!=null)throw new IOException("Choose a cache folder without a linked Proxies directory.");
        return dir.GetFiles(Prefix+"*.mp4").Where(Owned).ToArray();
    }
    internal static int Clear(string folder,string[] keep){
        int retained=0;
        foreach(var f in Files(folder)){
            if(keep.Contains(f.FullName,StringComparer.OrdinalIgnoreCase)){retained++;continue;}
            try{f.Delete();}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){retained++;}
        }
        return retained;
    }
    internal static async Task<Info> ReadInfo(string path,CancellationToken token){
        using var json=JsonDocument.Parse(await Engine.Execute("ffprobe",token,"-v","error","-show_entries",
            "format=duration:stream=codec_type,width,height,pix_fmt:stream_disposition=attached_pic:stream_tags=alpha_mode","-of","json",path).ConfigureAwait(false));
        var streams=json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var v=streams.First(s=>s.GetProperty("codec_type").GetString()=="video" &&
            !(s.TryGetProperty("disposition",out var d) && d.TryGetProperty("attached_pic",out var attached) && attached.GetInt32()==1));
        var fmt=v.GetProperty("pix_fmt").GetString()??"";
        bool alpha=fmt.StartsWith("yuva") || fmt.StartsWith("gbrap") || fmt.StartsWith("rgba") || fmt.StartsWith("bgra") ||
            fmt is "argb" or "abgr" || v.TryGetProperty("tags",out var tags) &&
            tags.EnumerateObject().Any(t=>t.Name.Equals("alpha_mode",StringComparison.OrdinalIgnoreCase) && t.Value.GetString()=="1");
        var duration=double.Parse(json.RootElement.GetProperty("format").GetProperty("duration").GetString()!,CultureInfo.InvariantCulture);
        if(!double.IsFinite(duration) || duration<=0)throw new InvalidDataException("Missing video duration.");
        return new(v.GetProperty("width").GetInt32(),v.GetProperty("height").GetInt32(),
            streams.Any(s=>s.GetProperty("codec_type").GetString()=="audio"),duration,alpha);
    }
    static bool Above(Info info,int size)=>Math.Min(info.Width,info.Height)>size || Math.Max(info.Width,info.Height)>size*16/9;
    internal static async Task<Entry?> Prepare(string source,Options options,bool manual,bool auto,bool rebuild,CancellationToken token,
        HashSet<string>? protectedFiles=null){
        token.ThrowIfCancellationRequested();
        var stamp=Stamp.Read(source);
        string file=Destination(source,stamp,options);
        if(!manual && !auto && !File.Exists(file))return null;
        var input=await ReadInfo(source,token).ConfigureAwait(false);
        if(input.Alpha){
            if(manual)throw new InvalidDataException("Transparent footage uses the original.");
            return null;
        }
        int h=options.Height,w=h*16/9;
        bool Matches(Info output)=>!Above(output,h) && output.Audio==input.Audio && Math.Abs(output.Duration-input.Duration)<.15;
        var files=Files(options.Folder);
        var existing=files.FirstOrDefault(f=>f.FullName.Equals(file,StringComparison.OrdinalIgnoreCase));
        if(existing!=null && !rebuild){
            try{
                if(Matches(await ReadInfo(file,token).ConfigureAwait(false)))
                    return new(source,stamp,file,Stamp.Read(file));
            }catch(Exception) when(!token.IsCancellationRequested){/* interrupted or corrupt cache */}
        }
        if(!manual && (!auto || !Above(input,options.Threshold) || !Above(input,h)))return null;
        if((File.Exists(file) && existing==null) || Path.GetFullPath(source).Equals(file,StringComparison.OrdinalIgnoreCase) ||
            protectedFiles?.Contains(file)==true)
            throw new IOException("Unsafe proxy destination.");
        long room=options.Limit-files.Where(f=>f!=existing).Sum(f=>f.Length);
        if(room<1024*1024)throw new IOException("Proxy storage is full. Delete proxies or raise the limit.");
        Directory.CreateDirectory(options.Folder);
        string temp=Path.Combine(options.Folder,Prefix+Guid.NewGuid().ToString("N")+".part.mp4");
        try{
            // Bound both portrait and landscape, leave small sources unscaled,
            // preserve timestamps and retain embedded sound for video playback.
            string scale=$"scale=w='min(iw,if(gte(iw,ih),{w},{h}))':h='min(ih,if(gte(iw,ih),{h},{w}))':force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1";
            await Engine.Execute("ffmpeg",token,"-nostdin","-n","-v","error","-threads","2","-i",source,
                "-map","0:V:0","-map","0:a:0?","-map_metadata","-1","-vf",scale,"-fps_mode","vfr","-pix_fmt","yuv420p",
                "-c:v","libx264","-preset","veryfast","-threads:v","2","-crf","23","-g","15","-bf","0",
                "-c:a","aac","-ac","2","-ar","48000","-b:a","128k","-fs",room.ToString(CultureInfo.InvariantCulture),temp).ConfigureAwait(false);
            if(new FileInfo(temp).Length>room || !Matches(await ReadInfo(temp,token).ConfigureAwait(false)))
                throw new IOException("Incomplete proxy. Check storage and the proxy limit.");
            if(Stamp.Read(source)!=stamp)throw new IOException("Source changed during generation.");
            token.ThrowIfCancellationRequested();
            File.Move(temp,file,existing!=null);
            return new(source,stamp,file,Stamp.Read(file));
        }finally{
            try{File.Delete(temp);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){}
        }
    }
}
