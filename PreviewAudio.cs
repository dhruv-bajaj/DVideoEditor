using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio;
using NAudio.Wave;

namespace Luma;

// Standalone audio uses a bounded PCM buffer. Paused imports never open an
// output device. The WPF video dispatcher is independent of the audio pump.
sealed class PreviewAudio(string path,Action<string> failed)
{
    const int Rate=48000, BytesPerSecond=Rate*4;
    readonly WaveFormat format=new(Rate,16,2);
    CancellationTokenSource? session;
    WaveOutEvent? device;
    VolumeWaveProvider16? gain;
    double volume,offset;
    bool muted=true;
    public double SpeedRatio {get;set;}=1;
    public bool IsMuted {get=>muted;set{muted=value;ApplyVolume();}}
    public double Volume {get=>volume;set{volume=value;ApplyVolume();}}
    public bool Starting=>session!=null && device==null;
    public long DecodedBytes {get;private set;}
    void ApplyVolume(){if(gain!=null)gain.Volume=muted?0:(float)Math.Clamp(volume,0,1);}
    public TimeSpan Position{
        get{
            try{return TimeSpan.FromSeconds(offset+(device?.GetPosition()??0)*SpeedRatio/BytesPerSecond);}
            catch(MmException){return TimeSpan.FromSeconds(offset);}
        }
        set{
            bool resume=session!=null;
            Pause();offset=Math.Max(0,value.TotalSeconds);
            if(resume)Play();
        }
    }
    public void Pause(){
        if(session==null)return;
        var now=Position.TotalSeconds;
        var previous=session;session=null;
        previous.Cancel();
        if(device!=null){
            try{device.Stop();}catch(MmException){}
            device=null;
        }
        gain=null;offset=now;
    }
    public void Close()=>Pause();
    public void Play(){
        if(session!=null)return;
        session=new CancellationTokenSource();
        _=StreamAudio(session,offset,SpeedRatio);
    }

    async Task StreamAudio(CancellationTokenSource owner,double start,double speed){
        var token=owner.Token;
        var clock=Stopwatch.StartNew();
        WaveOutEvent? output=null;
        Process? process=null;
        try{
            var info=new ProcessStartInfo(Engine.Resolve("ffmpeg")){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true
            };
            foreach(var arg in new[]{"-nostdin","-v","error","-threads","1","-ss",start.ToString("0.########",CultureInfo.InvariantCulture),
                "-i",path,"-map","0:a:0","-vn","-ac","2","-ar",((int)(Rate/speed)).ToString(CultureInfo.InvariantCulture),"-f","s16le","pipe:1"})
                info.ArgumentList.Add(arg);
            process=Process.Start(info)??throw new IOException("Audio decoder unavailable");
            var errors=process.StandardError.ReadToEndAsync();
            var buffer=new BufferedWaveProvider(format){BufferLength=BytesPerSecond/2,ReadFully=true};
            var bytes=new byte[BytesPerSecond/25];
            var stream=process.StandardOutput.BaseStream;
            int skip=-1;
            while(true){
                token.ThrowIfCancellationRequested();
                while(buffer.BufferedBytes>buffer.BufferLength-bytes.Length)await Task.Delay(12,token);
                int count=await stream.ReadAtLeastAsync(bytes,bytes.Length,false,token);
                token.ThrowIfCancellationRequested();
                if(count==0)break;
                DecodedBytes+=count;
                if(skip<0){
                    // Catch up after process startup, retaining a short buffer for tiny clips.
                    skip=count==bytes.Length?(int)Math.Min(Rate,clock.Elapsed.TotalSeconds*Rate)*4:0;
                    offset=start+speed*skip/BytesPerSecond;
                }
                int discard=Math.Min(skip,count);skip-=discard;
                if(discard==count)continue;
                buffer.AddSamples(bytes,discard,count-discard);
                if(output==null){
                    token.ThrowIfCancellationRequested();
                    gain=new VolumeWaveProvider16(buffer);
                    ApplyVolume();
                    output=new WaveOutEvent{DesiredLatency=60,NumberOfBuffers=3};
                    output.Init(gain);
                    device=output;
                    output.Play();
                }
            }
            await process.WaitForExitAsync(token);
            if(process.ExitCode!=0)throw new IOException((await errors).Split('\n')[0]);
            // The timeline closes the session at the clip boundary, including
            // contiguous splits that share one decoder.
            await Task.Delay(Timeout.Infinite,token);
        }catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){
            if(session==owner){device=null;gain=null;session=null;failed(ex.Message);}
        }finally{
            if(process!=null){
                try{if(!process.HasExited)process.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}
                process.Dispose();
            }
            try{output?.Dispose();}catch(MmException ex){Debug.WriteLine(ex);}
            owner.Dispose();
        }
    }
}
