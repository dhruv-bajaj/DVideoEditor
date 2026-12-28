using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Luma;

internal static class HardwareExport
{
    internal static readonly string[] Choices=["Auto","NVIDIA","AMD","Intel","CPU"];

    // A listed encoder may still fail to open a session (missing driver, absent
    // device, remote desktop, session limit). Share real, bounded tests between
    // dialogs and renders. Cancelling one caller must not cancel another's probe.
    static readonly object gate=new();
    static Task<string[]>? devices;
    static long refreshAt;
    internal static async Task<string[]> AvailableAsync(CancellationToken token){
        token.ThrowIfCancellationRequested();
        Task<string[]> query;
        lock(gate){
            if(devices==null || devices.IsCompleted && Environment.TickCount64>=refreshAt){
                refreshAt=Environment.TickCount64+TimeSpan.FromMinutes(10).Ticks/TimeSpan.TicksPerMillisecond;
                devices=Task.Run(async ()=>{
                    var gpus=Choices[1..^1];
                    var usable=await Task.WhenAll(gpus.Select(ProbeAsync)).ConfigureAwait(false);
                    return gpus.Where((_,i)=>usable[i]).Append("CPU").ToArray();
                });
            }
            query=devices;
        }
        return (await query.WaitAsync(token).ConfigureAwait(false)).ToArray();
    }

    static async Task<bool> ProbeAsync(string encoder){
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try{
            string result=await Engine.Execute("ffmpeg",timeout.Token,
                ["-v","error","-nostdin","-progress","pipe:1","-nostats","-f","lavfi","-i",
                 "testsrc2=size=1280x720:rate=30","-frames:v","2",.. EncodeArgs(encoder,false,"Medium"),
                 "-f","null","-"]).ConfigureAwait(false);
            return result.ReplaceLineEndings("\n").Split('\n').Contains("frame=2");
        }catch(Exception ex) when(ex is IOException or OperationCanceledException or System.ComponentModel.Win32Exception){
            return false;
        }
    }

    internal static async Task<string> ResolveAsync(string choice,bool webm,int width,int height,CancellationToken token){
        token.ThrowIfCancellationRequested();
        if(choice=="CPU" || webm || width<160 || height<160)return "CPU";
        var ready=await AvailableAsync(token).ConfigureAwait(false);
        return choice=="Auto"?ready[0]:ready.Contains(choice)?choice:"CPU";
    }

    // Use system-memory frames for the existing CPU composition graph.
    // D3D11VA handles decode on Windows independently of AMF or Quick Sync.
    internal static string[] DecodeArgs(string encoder)=>encoder switch{
        "NVIDIA"=>["-hwaccel","cuda"],
        "AMD" or "Intel"=>["-hwaccel","d3d11va"],
        _=>[]
    };

    internal static string[] EncodeArgs(string encoder,bool webm,string quality,int threads=0){
        var (q,vp9)=quality switch{
            "Low"=>("29","42"),"Medium"=>("23","32"),"High"=>("17","24"),
            _=>throw new ArgumentException("Choose Low, Medium or High quality.")
        };
        string[] limit=threads>0?["-threads:v",threads.ToString(CultureInfo.InvariantCulture)]:[];
        if(webm)return ["-c:v","libvpx-vp9","-b:v","0","-row-mt","1","-cpu-used","4","-crf",vp9,.. limit,"-pix_fmt","yuv420p"];
        // Never reorder H.264 frames across independently encoded segment joins.
        // QSV takes NV12 input. Its H.264 bitstream is still standard 8-bit 4:2:0.
        string[] codec=encoder switch{
            "NVIDIA"=>["-c:v","h264_nvenc","-preset","p4","-rc","vbr","-cq",q,"-b:v","0"],
            "AMD"=>["-c:v","h264_amf","-quality","balanced","-rc","cqp","-qp_i",q,"-qp_p",q],
            "Intel"=>["-c:v","h264_qsv","-preset","fast","-global_quality",q],
            "CPU"=>["-c:v","libx264","-preset","veryfast","-crf",q,.. limit],
            _=>throw new ArgumentException("Select a supported encoder.")
        };
        return [.. codec,"-bf","0","-pix_fmt",encoder=="Intel"?"nv12":"yuv420p"];
    }

    internal static async Task CheckAsync(string folder,Action<bool,string> check){
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var token=timeout.Token;
        var ready=await AvailableAsync(token);
        check(ready.Last()=="CPU" && await ResolveAsync("Auto",false,1920,1080,token)==ready.First(),
            "encoder auto selection: "+string.Join(", ",ready));
        check(await ResolveAsync("Auto",true,1920,1080,token)=="CPU" &&
              await ResolveAsync("Auto",false,64,36,token)=="CPU" &&
              await ResolveAsync("Unavailable",false,1920,1080,token)=="CPU","VP9, small frame and unavailable encoder fallbacks");
        foreach(var name in Choices.Skip(1)){
            var presets=new[]{"Low","Medium","High"}.Select(q=>string.Join(" ",EncodeArgs(name,false,q))).ToArray();
            check(presets.Distinct().Count()==3 && presets.All(s=>s.Contains("-bf 0")),"quality levels and no B frames: "+name);
        }
        foreach(var name in ready){
            var file=Path.Combine(folder,"encode-"+Guid.NewGuid()+".mov");
            try{
                await Engine.Execute("ffmpeg",token,["-nostdin","-v","error","-ss","0.2","-i",Path.Combine(folder,"camera.mp4"),
                    "-an","-frames:v","7","-vf","scale=1280:720",.. EncodeArgs(name,false,"Medium"),file]);
                var count=await Engine.Execute("ffprobe",token,"-v","error","-select_streams","v:0","-count_frames",
                    "-show_entries","stream=nb_read_frames","-of","csv=p=0",file);
                check(count.Trim()=="7","H.264 round trip: "+name);
            }finally{File.Delete(file);}
        }
    }
}
