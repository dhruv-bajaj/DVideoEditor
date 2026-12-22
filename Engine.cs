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

static partial class Engine
{
    internal static string Resolve(string tool)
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

    internal static Task<string> Execute(string tool,CancellationToken token,params string[] args)=>
        ExecuteCore(tool,token,args,null);

    static async Task<string> ExecuteCore(string tool,CancellationToken token,string[] args,Action<long>? frames)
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
        async Task<string> ReadOutput(){
            if(frames==null)return await process.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            while(await process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line){
                if(line.StartsWith("frame=") && long.TryParse(line.AsSpan(6),out long number))frames(number);
            }
            return "";
        }
        var output=ReadOutput();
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
        bool gif=container=="gif";
        bool image=visual && !audio && (container.EndsWith("_pipe",StringComparison.Ordinal) || container is "image2" or "image2pipe" or "bmp" or "webp" or "png" or "jpeg");
        double duration=5;
        if(!image && !gif && (!format.TryGetProperty("duration",out var length) ||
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
            if(gif){
                double period=0;
                if(format.TryGetProperty("duration",out var d) && double.TryParse(d.GetString(),NumberStyles.Float,CultureInfo.InvariantCulture,out period)
                    && period>0 && double.IsFinite(period))
                    await GifPreview.Cache(path,poster,period,token).ConfigureAwait(false);
                else period=0;
                return new Clip(path,5,false,0,5){Kind="Image",Poster=poster,GifPeriod=period};
            }
            token.ThrowIfCancellationRequested();
            return new Clip(path,duration,audio,0,duration){Kind=image?"Image":visual?"Video":"Audio",Poster=poster};
        } finally{ File.Delete(temp); }
    }

    static string Seconds(double time)=>time.ToString("F9",CultureInfo.InvariantCulture);

    public static async Task Render(Clip[] clips,string destination,int width=1920,int height=1080,
        string background="#141521",string quality="Medium",CancellationToken token=default,int projectWidth=0,int projectHeight=0,
        IProgress<double>? progress=null, Action? beforeCommit=null)
    {
        if(projectWidth==0)projectWidth=width;
        if(projectHeight==0)projectHeight=height;
        token.ThrowIfCancellationRequested();
        if(clips.Length==0)throw new InvalidDataException("Add a scene before exporting.");
        if(width<=0 || height<=0 || width%2!=0 || height%2!=0)
            throw new ArgumentException("Export dimensions must be positive even numbers.");
        if(Math.Max(width,height)>2560 || Math.Min(width,height)>1440)
            throw new ArgumentException("Maximum output is 2560 × 1440, 1440 × 2560 or 1440 × 1440.");
        if(!Regex.IsMatch(background,@"\A#[a-fA-F0-9]{6}\z"))
            throw new ArgumentException("Choose a background color in #RRGGBB format.");
        string extension=Path.GetExtension(destination).ToLowerInvariant();
        if(extension is not (".mp4" or ".mov" or ".webm"))throw new ArgumentException("Use MP4, MOV or WebM.");
        bool webm=extension==".webm";
        var (crf,audioRate)=quality switch{
            "Low"=>(webm?"42":"29","96k"),
            "Medium"=>(webm?"32":"23","160k"),
            "High"=>(webm?"24":"17","256k"),
            _=>throw new ArgumentException("Choose Low, Medium or High quality.")
        };
        destination=Path.GetFullPath(destination);
        foreach(var clip in clips){
            if(clip.Until>Editor.MaxSeconds+.000001)throw new InvalidDataException("Export duration exceeds four hours.");
            if(!string.IsNullOrEmpty(clip.Slot))throw new InvalidDataException("Replace media slot "+clip.Slot+" before exporting.");
            if(clip.SourceFile && (clip.Missing || !File.Exists(clip.FilePath)))
                throw new FileNotFoundException("Relink missing media before exporting: "+clip.FilePath);
            if(clip.SourceFile && destination.Equals(Path.GetFullPath(clip.FilePath),StringComparison.OrdinalIgnoreCase))
                throw new IOException("Export to a new file instead of an original source.");
            if(!double.IsFinite(clip.At+clip.Length) || clip.At<0 || clip.Length<=0 || clip.Start<0 ||
               clip.Speed is not (.5 or 1 or 1.5 or 2))
                throw new InvalidDataException("Invalid clip range or speed.");
        }

        // Each span has one fixed set of inputs. Only decode active tracks,
        // regardless of how many clips the entire project contains.
        static long Frame(double t)=>(long)Math.Round(t*30,MidpointRounding.AwayFromZero);
        var spans=clips.Select(c=>(clip:c,start:Frame(c.At),stop:Math.Max(Frame(c.At)+1,Frame(c.At+c.Length))))
            .OrderBy(s=>s.clip.ZOrder).ThenBy(s=>s.clip.Track).ToArray();
        var cuts=spans.SelectMany(s=>new[]{s.start,s.stop}).Concat(spans.Where(s=>s.clip.Transition!="None")
            .Select(s=>Math.Max(s.start,s.stop-Frame(TransitionFx.Length(s.clip))))).Append(0L).Distinct().Order().ToArray();
        string folder=Path.Combine(Path.GetTempPath(),"DVideoEditor-"+Guid.NewGuid());
        string output=Path.Combine(Path.GetDirectoryName(destination)!,Guid.NewGuid()+extension);
        Directory.CreateDirectory(folder);
        try{
            var images=new System.Collections.Generic.Dictionary<Clip,string>();
            var masks=new System.Collections.Generic.Dictionary<(string,int,int),string>();
            foreach(var c in clips.Where(c=>c.Graphic && !c.Hidden && !c.LayerHidden && !TextMotion.Active(c))){
                token.ThrowIfCancellationRequested();
                var png=Path.Combine(folder,Guid.NewGuid()+".png");
                RasterizeLayer(c,projectWidth,projectHeight,width,height,png);
                images[c]=png;
                await Task.Yield();
            }
            var manifest=new System.Collections.Generic.List<string>();
            for(int part=0;part<cuts.Length-1;part++){
                token.ThrowIfCancellationRequested();
                long frame=cuts[part];
                string length=Seconds((cuts[part+1]-frame)/30d);
                string name=part+(webm?".mkv":".mov");
                var args=new System.Collections.Generic.List<string>{
                    "-nostdin","-v","error","-filter_complex_threads","2","-progress","pipe:1","-nostats",
                    "-f","lavfi","-i",$"color=c=0x{background[1..]}:s={width}x{height}:r=30",
                    "-f","lavfi","-i","anullsrc=r=48000:cl=stereo"
                };
                var filters=new System.Collections.Generic.List<string>();
                var maskInputs=new System.Collections.Generic.List<(string path,int layer)>();
                var textInputs=new System.Collections.Generic.List<TextInput>();
                int index=2,voices=0;
                string visual="[0:v]",mix="[1:a]";
                foreach(var span in spans){
                    if(span.start>frame || span.stop<=frame)continue;
                    var c=span.clip;
                    bool draw=!c.Hidden && !c.LayerHidden && (c.Graphic || c.Kind is "Image" or "Video");
                    bool sound=AudioMix.Audible(c);
                    if(!draw && !sound)continue;
                    if(c.GifPeriod>0)args.AddRange(["-stream_loop","-1","-ignore_loop","1"]);
                    if(!c.Graphic && c.Kind!="Image"){
                        double offset=c.Start+(frame-span.start)/30d*c.Speed;
                        args.AddRange(["-ss",Seconds(offset),"-t",Seconds(Math.Max(0.000001,c.End-offset))]);
                    }
                    if(c.Graphic && TextMotion.Active(c)){
                        var input=new TextInput(c,projectWidth,projectHeight,width,height,frame,cuts[part+1]);
                        textInputs.Add(input);
                        input.AddArguments(args);
                    }else args.AddRange(["-threads","2","-i",c.Graphic?images[c]:Path.GetFullPath(c.FilePath)]);
                    string Overlay(Clip c,int index,string source,bool incoming){
                        var b=c.Bounds(projectWidth,projectHeight);
                        double sx=(double)width/projectWidth,sy=(double)height/projectHeight;
                        int w=Math.Max(2,(int)Math.Round(b.W*sx)),h=Math.Max(2,(int)Math.Round(b.H*sy));
                        if(c.CircleCrop)w=h=Math.Min(w,h);
                        string shape=FrameMask.Name(c);
                        bool cover=b.Cover || shape!="Rectangle";
                        string fit=cover?"increase":"decrease";
                        string bound=cover?$"crop={w}:{h}":$"pad={w}:{h}:(ow-iw)/2:(oh-ih)/2:color=black@0";
                        string angle=Seconds(b.Rotation*Math.PI/180);
                        string rotation=Math.Abs(b.Rotation)<.0001?"":$",rotate={angle}:ow=rotw({angle}):oh=roth({angle}):c=black@0";
                        string crop=b.CropW==1 && b.CropH==1?"":$"crop=iw*{Seconds(b.CropW)}:ih*{Seconds(b.CropH)}:iw*{Seconds(b.CropX)}:ih*{Seconds(b.CropY)},";
                        var first=incoming && (c.Start==0 || c.Kind=="Image")?"trim=end_frame=1,":"";
                        if(c.GifPeriod>0 && !incoming){
                            double phase=(c.Start+Math.Max(0,frame/30d-c.At)*c.Speed)%c.GifPeriod;
                            first=$"fps=30,trim=start={Seconds(phase)},";
                        }
                        var lead=incoming && c.Kind=="Video" && c.Start>0?Math.Max(0,c.At-frame/30d-c.Start/c.Speed):0;
                        var pad=lead>0?$",tpad=start_mode=clone:start_duration={Seconds(lead)}":"";
                        var (motion,shift,lift)=MotionFilters(c,index,width,frame/30d-c.At,incoming);
                        filters.Add($"[{index}:V:0]{first}settb=AVTB,setpts=(PTS-STARTPTS)/{Seconds(c.Speed)},format=rgba,{crop}"+
                            $"scale={w}:{h}:force_original_aspect_ratio={fit}:reset_sar=1,format=rgba,{bound}{c.Look?.Filter(sx)},colorchannelmixer=aa={Seconds(b.Opacity)}[base{index}]");
                        if(shape!="Rectangle"){
                            // Share one static mask per size and shape across segments.
                            if(!masks.TryGetValue((shape,w,h),out var path)){
                                path=Path.Combine(folder,Guid.NewGuid()+".png");
                                FrameMask.Write(path,shape,w,h);
                                masks[(shape,w,h)]=path;
                            }
                            maskInputs.Add((path,index));
                            filters.Add($"[base{index}]split=2[rgb{index}][alpha{index}]");
                            filters.Add($"[alpha{index}]alphaextract[aPlane{index}]");
                            filters.Add($"[aPlane{index}][shape{index}]blend=all_mode=multiply:repeatlast=1[mask{index}]");
                            filters.Add($"[rgb{index}][mask{index}]alphamerge[round{index}]");
                        }
                        var prepared=shape!="Rectangle"?"round":"base";
                        filters.Add($"[{prepared}{index}]null{rotation}{motion}{pad}[fg{index}]");
                        // Keep dynamically scaled frames in RGBA until overlay. An automatic YUV conversion
                        // here otherwise resamples every frame back to the first frame's dimensions.
                        string blend=motion.Contains("scale=")?":format=rgb":"";
                        filters.Add($"{source}[fg{index}]overlay={Seconds((b.X+b.W/2)*sx)}-w/2{shift}:{Seconds((b.Y+b.H/2)*sy)}-h/2{lift}{blend}:eof_action=repeat[v{index}]");
                        return $"[v{index}]";
                    }
                    if(sound){
                        // Playback rate changes pitch as it does in a rate-adjusted source.
                        int rate=(int)Math.Round(48000*c.Speed);
                        filters.Add($"[{index}:a:0]asetpts=PTS-STARTPTS,aresample=48000,asetrate={rate},"+
                            $"aresample=48000,aformat=channel_layouts=stereo{AudioMix.Filter(c,clips,(frame-span.start)/30d)}[a{index}]");
                        mix+=$"[a{index}]";
                        voices++;
                    }
                    if(draw){
                        var next=c.Transition=="None"?null:clips.FirstOrDefault(n=>!n.Hidden && !n.LayerHidden && TransitionFx.Adjacent(c,n));
                        long duration=Math.Max(1,Frame(TransitionFx.Length(c)));
                        long start=span.stop-duration;
                        if(next==null || cuts[part+1]<=start)visual=Overlay(c,index,visual,false);
                        else{
                            // Use source preroll before the edit without moving the audio boundary.
                            filters.Add($"{visual}split=2[left{index}][right{index}]");
                            if(next.Kind=="Video"){
                                double available=Math.Min(next.Start,(span.stop-frame)/30d*next.Speed);
                                args.AddRange(["-ss",Seconds(next.Start-available),"-t",Seconds(Math.Max(available,.12))]);
                            }
                            args.AddRange(["-threads","2","-i",Path.GetFullPath(next.FilePath)]);
                            string left=Overlay(c,index,$"[left{index}]",false);
                            string right=Overlay(next,index+1,$"[right{index}]",true);
                            filters.Add(TransitionGraph(c,left,right,index,duration/30d,(start-frame)/30d));
                            visual=$"[fx{index}]";
                            index++;
                        }
                    }
                    index++;
                }
                foreach(var (path,layer) in maskInputs){
                    args.AddRange(["-threads","1","-i",path]);
                    filters.Insert(0,$"[{index++}:V:0]format=rgba,alphaextract[shape{layer}]");
                }
                if(voices>0)filters.Add($"{mix}amix=inputs={voices+1}:duration=first:normalize=0[mix]");
                if(filters.Count>0){
                    // Keep expression-heavy motion graphs outside the Windows command line limit.
                    var graph=Path.Combine(folder,"filters.txt");
                    await File.WriteAllTextAsync(graph,string.Join(";",filters),token);
                    args.AddRange(["-/filter_complex",graph]);
                }
                args.AddRange(["-map",visual=="[0:v]"?"0:v:0":visual,"-map",voices>0?"[mix]":"1:a:0","-t",length]);
                if(webm)args.AddRange(["-c:v","libvpx-vp9","-b:v","0","-row-mt","1","-cpu-used","4"]);
                else args.AddRange(["-c:v","libx264","-preset","veryfast","-bf","0"]);
                args.AddRange(["-crf",crf,"-pix_fmt","yuv420p","-ac","2","-ar","48000","-c:a","pcm_s16le",Path.Combine(folder,name)]);
                try{
                    await RenderSegment(textInputs,token,args.ToArray(),n=>
                        progress?.Report(Math.Min(frame+n,cuts[part+1])/(double)(cuts[^1]+1)));
                }catch(IOException ex){
                    var names=spans.Where(s=>s.start<=frame && frame<s.stop).Select(s=>s.clip.Name);
                    throw new IOException($"Render failed at {frame/30d:0.##} s ({string.Join(", ",names)}). {ex.Message}",ex);
                }
                // FFmpeg resolves relative concat entries as URLs, truncating
                // folders containing '#' (including some Windows temp paths).
                var segment=Path.Combine(folder,name).Replace('\\','/').Replace("'","'\\''");
                manifest.Add($"file '{segment}'");
                manifest.Add("duration "+length);
            }

            // Encode audio once to avoid adding encoder delay at every cut.
            progress?.Report(1);
            string list=Path.Combine(folder,"list.txt");
            await File.WriteAllLinesAsync(list,manifest,token);
            var join=new System.Collections.Generic.List<string>{"-nostdin","-v","error","-f","concat","-safe","0","-i",list,
                "-c:v","copy","-c:a",webm?"libopus":"aac","-b:a",audioRate,"-t",Seconds(cuts[^1]/30d)};
            if(!webm)join.AddRange(["-movflags","+faststart"]);
            join.Add(output);
            await Execute("ffmpeg",token,join.ToArray());
            await ValidateOutput(output,width,height,cuts[^1],token);
            token.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            token.ThrowIfCancellationRequested();
            File.Move(output,destination,true);
        } finally{File.Delete(output);Directory.Delete(folder,true);}
    }
}
