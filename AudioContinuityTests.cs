using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace Luma;

public partial class Editor
{
    async Task CheckAudioContinuity(string folder,Action<bool,string> check){
        var video=await Engine.Probe(Path.Combine(folder,"clip.mp4"));
        var audio=(await Engine.Probe(Path.Combine(folder,"audio.wav"))) with{Track=-1};
        ApplyProject([video,audio],[video,audio],[new(0,"Video"),new(-1,"Narration")]);
        foreach(int track in new[]{0,-1}){
            Select(clips.ToList().FindIndex(c=>c.Track==track),.4);
            Split(this,new RoutedEventArgs());
        }
        check(clips.Count==4 && ContinuousSource(clips[0],clips[1]) &&
            ContinuousSource(clips[2],clips[3]),"adjacent split audio and video share source time");
        var right=clips[3];
        check(!ContinuousSource(clips[2],right with{Start=right.Start+.1}) &&
            !ContinuousSource(clips[2],right with{At=right.At+.1}) &&
            !ContinuousSource(clips[2],right with{Speed=2}) &&
            !ContinuousSource(clips[2],right with{FilePath=video.FilePath}) &&
            !ContinuousSource(clips[0] with{Transition="Dissolve"},clips[1]),
            "changed source, timing, speed and transitions require a separate decoder");
        clips[3]=right with{Volume=.35};
        SeekProject(0);
        var narration=layers[-1].AudioPlayer!;
        var camera=layers[0].Player!;
        for(int n=0;n<100 && layers.Values.Any(l=>l.Opening);n++)await Task.Delay(40);
        StartPlayback();
        for(int n=0;n<150 && cursor<.65;n++)await Task.Delay(25);
        check(playing && cursor>=.65 && ReferenceEquals(layers[0].Player,camera) &&
            ReferenceEquals(layers[-1].AudioPlayer,narration) &&
            layers[0].Running && layers[-1].Running && !narration.IsMuted &&
            narration.Position.TotalSeconds>.4 && Math.Abs(narration.Volume-.35)<Eps,
            "split playback keeps both decoders running and applies the new volume");
        Split(this,new RoutedEventArgs());
        check(playing && playbackClock.IsRunning && clips.Count==5 &&
            ReferenceEquals(layers[-1].AudioPlayer,narration),"live audio split keeps playing without resetting the clock");
        Pause();
    }
}
