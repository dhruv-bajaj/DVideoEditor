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
        IProgress<double>? progress=null, Action? beforeCommit=null,ExportOptions? options=null,
        Action<string>? reportEncoder=null,Func<CancellationToken,Task>? waitIfPaused=null)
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
        bool snapshot=extension is ".png" or ".jpg" or ".jpeg";
        if(!snapshot && extension is not (".mp4" or ".mov" or ".webm"))throw new ArgumentException("Use MP4, MOV or WebM.");
        bool webm=extension==".webm";
        string audioRate=quality switch{
            "Low"=>"96k","Medium"=>"160k","High"=>"256k",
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

        options??=new(Encoder:"CPU",Parallel:false);
        int fps=options.Fps;
        var (spans,cuts)=Plan(clips,options,waitIfPaused!=null);
        long total=cuts[^1]-cuts[0];
        if(snapshot && (total!=1 || options.End<=options.Start))
            throw new ArgumentException("Select one frame for image export.");
        bool shortAuto=options.Encoder=="Auto" && total<10L*fps*(cuts.Length-1);
        var encoder=await HardwareExport.ResolveAsync(shortAuto?"CPU":options.Encoder,webm,width,height,token);
        bool decode=options.HardwareDecode && encoder!="CPU";
        bool direct=cuts.Length==2;
        int cores=Environment.ProcessorCount;
        int workers=options.Parallel && !direct && cores>=8 && width*height<=1920*1080 &&
            !spans.Any(s=>TextMotion.Active(s.clip)) && encoder=="CPU" ? 2:1;
        int threads=Math.Clamp(cores/workers,2,16);
        string folder=Path.Combine(Path.GetTempPath(),"DVideoEditor-"+Guid.NewGuid());
        string output=Path.Combine(Path.GetDirectoryName(destination)!,Guid.NewGuid()+extension);
        Directory.CreateDirectory(folder);
        try{
            var images=new System.Collections.Generic.Dictionary<Clip,string>();
            var masks=new System.Collections.Generic.Dictionary<(string,int,int),string>();
            // Materialize only the artwork in the current batch, after the pause checkpoint.
            async Task PrepareGraphic(Clip c){
                if(images.ContainsKey(c))return;
                token.ThrowIfCancellationRequested();
                var png=Path.Combine(folder,Guid.NewGuid()+".png");
                RasterizeLayer(c,projectWidth,projectHeight,width,height,png);
                images[c]=png;
                await Task.Yield();
            }
            var manifest=new string[cuts.Length-1];
            long completed=0;
            async Task RenderPart(int part){
                token.ThrowIfCancellationRequested();
                long frame=cuts[part];
                long frames=cuts[part+1]-frame;
                string length=Seconds(frames/(double)fps);
                string name=part+(webm?".mkv":".mov");
                var args=new System.Collections.Generic.List<string>{
                    "-y","-nostdin","-v","error","-filter_complex_threads",Math.Clamp(threads/2,1,6).ToString(),"-progress","pipe:1","-nostats",
                    "-f","lavfi","-i",$"color=c=0x{background[1..]}:s={width}x{height}:r={fps}",
                    "-f","lavfi","-i","anullsrc=r=48000:cl=stereo"
                };
                var filters=new System.Collections.Generic.List<string>();
                var maskInputs=new System.Collections.Generic.List<(string path,int layer)>();
                var trimInputs=new System.Collections.Generic.List<(string path,int layer,double opacity)>();
                var textInputs=new System.Collections.Generic.List<TextInput>();
                int index=2,voices=0;
                string visual="[0:v]",mix="[1:a]";
                var active=spans.Where(s=>s.start<cuts[part+1] && s.stop>frame).ToArray();
                foreach(var span in active){
                    var c=span.clip;
                    bool draw=!c.Hidden && !c.LayerHidden && (c.Graphic || c.Kind is "Image" or "Video");
                    bool sound=!snapshot && AudioMix.Audible(c);
                    if(!draw && !sound)continue;
                    if(c.Graphic && !TextMotion.Active(c))await PrepareGraphic(c);
                    if(c.GifPeriod>0)args.AddRange(["-stream_loop","-1","-ignore_loop","1"]);
                    if(!c.Graphic && c.Kind!="Image"){
                        if(decode && draw && c.Kind=="Video")args.AddRange(HardwareExport.DecodeArgs(encoder));
                        double offset=c.Start+(frame-span.start)/(double)fps*c.Speed;
                        args.AddRange(["-ss",Seconds(offset),"-t",Seconds(Math.Max(0.000001,c.End-offset))]);
                    }
                    if(c.Graphic && TextMotion.Active(c)){
                        var input=new TextInput(c,projectWidth,projectHeight,width,height,frame,cuts[part+1],fps);
                        textInputs.Add(input);
                        input.AddArguments(args);
                    }else args.AddRange(["-threads",c.Graphic?"1":Math.Clamp(threads/Math.Max(2,active.Length),1,6).ToString(),"-i",c.Graphic?images[c]:Path.GetFullPath(c.FilePath)]);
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
                        if(c.Portrait is {} pathData){
                            if(!pathData.Valid)throw new InvalidDataException("Invalid portrait data.");
                            crop=pathData.Filter(b,c.Start+Math.Max(0,frame/(double)fps-c.At)*c.Speed,c.Speed);
                        }
                        var first=incoming?"trim=end_frame=1,":"";
                        if(c.GifPeriod>0 && !incoming){
                            double phase=(c.Start+Math.Max(0,frame/(double)fps-c.At)*c.Speed)%c.GifPeriod;
                            first=$"fps={fps},trim=start={Seconds(phase)},";
                        }
                        var (motion,shift,lift)=MotionFilters(c,index,width,frame/(double)fps-c.At,incoming,fps);
                        // An unmodified full-frame base video needs neither an RGBA conversion nor an overlay.
                        if(source=="[0:v]" && !incoming && c.Kind=="Video" && c.Box==null && c.Portrait==null &&
                           c.Decor==null && c.Look==null && shape=="Rectangle" && c.Enter=="None" && c.Exit=="None" && c.Transition=="None"){
                            filters.Add($"[{index}:V:0]settb=AVTB,setpts=(PTS-STARTPTS)/{Seconds(c.Speed)},"+
                                $"scale={width}:{height}:force_original_aspect_ratio=decrease:force_divisible_by=2:reset_sar=1,"+
                                $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color={background},fps={fps}:round=up:eof_action=pass,"+
                                $"tpad=stop_mode=clone:stop=-1,format=yuv420p[v{index}]");
                            return $"[v{index}]";
                        }
                        string input=$"[{index}:V:0]{first}settb=AVTB,setpts=(PTS-STARTPTS)/{Seconds(c.Speed)},format=rgba";
                        if(c.Frame is {} framing){
                            if(!framing.Valid)throw new InvalidDataException("Invalid clip frame.");
                            int fw=Math.Clamp((int)Math.Round(framing.W*w),1,w),fh=Math.Clamp((int)Math.Round(framing.H*h),1,h);
                            int x=Math.Clamp((int)Math.Round(framing.X*w),0,w-fw),y=Math.Clamp((int)Math.Round(framing.Y*h),0,h-fh);
                            string front=$"{crop}scale={fw}:{fh}:reset_sar=1,format=rgba{c.Look?.Filter(sx)}";
                            string finish=$"format=rgba,colorchannelmixer=aa={Seconds(b.Opacity)}[base{index}]";
                            if(framing.Backdrop=="Blur"){
                                int extra=(int)Math.Round(framing.Blur*sx*1.5);
                                filters.Add($"{input}"+$",split=2[under{index}][over{index}]");
                                filters.Add($"[under{index}]scale={w+2*extra}:{h+2*extra}:force_original_aspect_ratio=increase:reset_sar=1,"+
                                    $"crop={w+2*extra}:{h+2*extra},format=gbrap,gblur=sigma={Seconds(Math.Max(.1,framing.Blur*sx/3))}:steps=2,crop={w}:{h},format=rgba[blurred{index}]");
                                filters.Add($"[over{index}]{front}[framed{index}]");
                                filters.Add($"[blurred{index}][framed{index}]overlay={x}:{y}:format=rgb,{finish}");
                            }else{
                                string pad=framing.Backdrop=="Color"?framing.Color:"black@0";
                                filters.Add($"{input},{front},format=rgba,pad={w}:{h}:{x}:{y}:color={pad},{finish}");
                            }
                        }else filters.Add($"{input},{crop}"+
                            $"scale={w}:{h}:force_original_aspect_ratio={fit}:reset_sar=1,format=rgba,{bound}{c.Look?.Filter(sx)},colorchannelmixer=aa={Seconds(b.Opacity)}[base{index}]");
                        if(c.Decor is {} decor && !c.Graphic){
                            var mask=Path.Combine(folder,Guid.NewGuid()+".png");
                            var trim=Path.Combine(folder,Guid.NewGuid()+".png");
                            decor.Write(c,mask,trim,w,h,sx);
                            maskInputs.Add((mask,index));trimInputs.Add((trim,index,b.Opacity));
                        }
                        if(shape!="Rectangle" || (c.Decor!=null && !c.Graphic)){
                            if(c.Decor==null || c.Graphic){
                            // Share one static mask per size and shape across segments.
                            if(!masks.TryGetValue((shape,w,h),out var path)){
                                path=Path.Combine(folder,Guid.NewGuid()+".png");
                                FrameMask.Write(path,shape,w,h);
                                masks[(shape,w,h)]=path;
                            }
                            maskInputs.Add((path,index));
                            }
                            filters.Add($"[base{index}]split=2[rgb{index}][alpha{index}]");
                            filters.Add($"[alpha{index}]alphaextract[aPlane{index}]");
                            filters.Add($"[aPlane{index}][shape{index}]blend=all_mode=multiply:repeatlast=1[mask{index}]");
                            filters.Add($"[rgb{index}][mask{index}]alphamerge[round{index}]");
                        }
                        var prepared=shape!="Rectangle"?"round":"base";
                        if(c.Decor!=null && !c.Graphic){
                            int pad=c.Decor.Margin(sx);
                            filters.Add($"[round{index}]format=rgba,pad={w+pad*2}:{h+pad*2}:{pad}:{pad}:color=black@0[pad{index}]");
                            filters.Add($"[pad{index}][trim{index}]overlay=0:0:format=rgb:repeatlast=1,format=rgba[decor{index}]");
                            prepared="decor";
                        }
                        filters.Add($"[{prepared}{index}]null{rotation}{motion}[fg{index}]");
                        // Keep dynamically scaled frames in RGBA until overlay. An automatic YUV conversion
                        // here otherwise resamples every frame back to the first frame's dimensions.
                        string blend=motion.Contains("scale=")?":format=rgb":"";
                        string window=span.TimedOverlay && (span.start>frame || span.stop<cuts[part+1])?
                            $":enable='between(n,{Math.Max(0,span.start-frame)},{span.stop-frame-1})'":"";
                        filters.Add($"{source}[fg{index}]overlay={Seconds((b.X+b.W/2)*sx)}-w/2{shift}:{Seconds((b.Y+b.H/2)*sy)}-h/2{lift}{blend}:eof_action=repeat{window}[v{index}]");
                        return $"[v{index}]";
                    }
                    if(sound){
                        // Playback rate changes pitch as it does in a rate-adjusted source.
                        int rate=(int)Math.Round(48000*c.Speed);
                        filters.Add($"[{index}:a:0]asetpts=PTS-STARTPTS,aresample=48000,asetrate={rate},"+
                            $"aresample=48000,aformat=channel_layouts=stereo{AudioMix.Filter(c,clips,(frame-span.start)/(double)fps)}[a{index}]");
                        mix+=$"[a{index}]";
                        voices++;
                    }
                    if(draw){
                        var next=c.Transition=="None"?null:clips.FirstOrDefault(n=>!n.Hidden && !n.LayerHidden && TransitionFx.Adjacent(c,n));
                        long duration=Math.Max(1,Frame(TransitionFx.Length(c),fps));
                        long start=span.stop-duration;
                        if(next==null || cuts[part+1]<=start)visual=Overlay(c,index,visual,false);
                        else{
                            // Hold the first retained frame through the transition, without moving the audio cut.
                            filters.Add($"{visual}split=2[left{index}][right{index}]");
                            if(next.Kind=="Video"){
                                args.AddRange(["-ss",Seconds(next.Start),"-t",Seconds(next.End-next.Start)]);
                            }
                            args.AddRange(["-threads","2","-i",Path.GetFullPath(next.FilePath)]);
                            string left=Overlay(c,index,$"[left{index}]",false);
                            string right=Overlay(next,index+1,$"[right{index}]",true);
                            filters.Add(TransitionGraph(c,left,right,index,duration/(double)fps,(start-frame)/(double)fps));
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
                foreach(var (path,layer,opacity) in trimInputs){
                    args.AddRange(["-threads","1","-i",path]);
                    filters.Insert(0,$"[{index++}:V:0]format=rgba,colorchannelmixer=aa={Seconds(opacity)}[trim{layer}]");
                }
                if(voices>0)filters.Add($"{mix}amix=inputs={voices+1}:duration=first:normalize=0[mix]");
                if(filters.Count>0){
                    // Keep expression-heavy motion graphs outside the Windows command line limit.
                    var graph=Path.Combine(folder,part+".txt");
                    await File.WriteAllTextAsync(graph,string.Join(";",filters),token);
                    args.AddRange(["-/filter_complex",graph]);
                }
                if(snapshot){
                    args.AddRange(["-map",visual=="[0:v]"?"0:v:0":visual,"-an","-frames:v","1","-update","1"]);
                    if(extension==".png")args.AddRange(["-c:v","png","-pix_fmt","rgb24"]);
                    else args.AddRange(["-c:v","mjpeg","-q:v","2","-pix_fmt","yuvj444p"]);
                    args.Add(output);
                    await RenderSegment(textInputs,token,args.ToArray(),_=>{});
                    if(!File.Exists(output) || new FileInfo(output).Length==0)
                        throw new IOException("No image was produced at the playhead.");
                    return;
                }
                args.AddRange(["-map",visual=="[0:v]"?"0:v:0":visual,"-map",voices>0?"[mix]":"1:a:0","-t",length]);
                args.AddRange(HardwareExport.EncodeArgs(encoder,webm,quality,threads));
                args.AddRange(["-ac","2","-ar","48000"]);
                if(direct){
                    args.AddRange(["-c:a",webm?"libopus":"aac","-b:a",audioRate]);
                    if(!webm)args.AddRange(["-movflags","+faststart"]);
                    args.Add(output);
                }else args.AddRange(["-c:a","pcm_s16le",Path.Combine(folder,name)]);
                long previous=0;
                void Advance(long n){
                    n=Math.Clamp(n,previous,frames);
                    long done=Interlocked.Add(ref completed,n-previous);
                    previous=n;
                    progress?.Report(done/(double)(total+1));
                }
                try{
                    await RenderSegment(textInputs,token,args.ToArray(),Advance);
                    Advance(frames);
                }catch(IOException ex){
                    var names=spans.Where(s=>s.start<=frame && frame<s.stop).Select(s=>s.clip.Name);
                    throw new IOException($"Render failed at {frame/(double)fps:0.##} s ({string.Join(", ",names)}). {ex.Message}",ex);
                }
                // FFmpeg resolves relative concat entries as URLs, truncating
                // folders containing '#' (including some Windows temp paths).
                var segment=Path.Combine(folder,name).Replace('\\','/').Replace("'","'\\''");
                manifest[part]=$"file '{segment}'\nduration {length}";
            }
            async Task Encode(){
                reportEncoder?.Invoke(encoder);
                await RunParts(manifest.Length,workers,RenderPart,waitIfPaused,token);
                progress?.Report(1);
                if(!direct){
                    // A single audio encode avoids successive encoder delays at joins.
                    string list=Path.Combine(folder,"list.txt");
                    await File.WriteAllLinesAsync(list,manifest,token);
                    var join=new System.Collections.Generic.List<string>{"-y","-nostdin","-v","error","-f","concat","-safe","0","-i",list,
                        "-c:v","copy","-c:a",webm?"libopus":"aac","-b:a",audioRate,"-t",Seconds(total/(double)fps)};
                    if(!webm)join.AddRange(["-movflags","+faststart"]);
                    join.Add(output);
                    await Execute("ffmpeg",token,join.ToArray());
                }
                if(!snapshot)await ValidateOutput(output,width,height,total,token,fps);
            }
            while(true){
                try{await Encode();break;}
                catch(Exception ex) when(encoder!="CPU" && !token.IsCancellationRequested && ex is IOException or InvalidDataException){
                    // Never concatenate streams from different encoders. Restart the snapshot.
                    if(decode)decode=false;
                    else encoder="CPU";
                    completed=0;progress?.Report(0);
                }
            }
            token.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            token.ThrowIfCancellationRequested();
            File.Move(output,destination,true);
        } finally{File.Delete(output);Directory.Delete(folder,true);}
    }
}
