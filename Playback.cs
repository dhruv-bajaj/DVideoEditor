using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Luma;

public partial class Editor
{
    sealed class PreviewLayer(Clip clip)
    {
        public Clip Clip { get; } = clip;
        public FrameworkElement? View;
        public MediaElement? Player;
        public MediaPlayer? AudioPlayer;
        public Canvas? Host;
        public bool Warming,Running;
        public bool Opening, Buffering, Failed;
        public bool Active;
    }

    readonly Dictionary<int, PreviewLayer> layers = new();
    readonly DispatcherTimer frameTimer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    readonly Stopwatch playbackClock = new();
    double playbackOrigin, lastSync;
    bool playing, ready;
    Window? fullPreview;

    void SetupPlayback()
    {
        clips.CollectionChanged+=(_,_)=>previewIndex=null;
        frameTimer.Tick += (_, _) =>
        {
            if (!playing || !playbackClock.IsRunning) return;
            // Follow only while the playhead is in view, so manual scrolling sticks.
            double previous=X(cursor)-Rail.HorizontalOffset;
            cursor = Math.Min(Duration, playbackOrigin + playbackClock.Elapsed.TotalSeconds);
            if (cursor >= Duration) Pause();
            RefreshPreview();
            ShowHead(previous>=0 && previous<=Rail.ViewportWidth);
        };
        Closed += (_, _) =>
        {
            waveStop.Cancel();
            Pause();
            foreach (var layer in layers.Values) ReleaseLayer(layer);
            foreach (var layer in upcoming.Values) ReleaseLayer(layer);
            upcoming.Clear();
            layers.Clear();
        };
        RefreshPreview();
    }

    // Keep the final frame visible when the cursor is at the project boundary.
    double PreviewTime => cursor >= Duration ? Math.Max(0, Duration - 1.0 / 30) : Math.Max(0, cursor);

    void RefreshPreview(bool force = false)
    {
        double time = PreviewTime;
        Welcome.Visibility = clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var layer in layers.Values) layer.Active = false;
        TimelineIndex.Active(time,activeClips);
        int visualRank=0;
        foreach (var c in activeClips)
        {
            if (time < c.At || time >= c.At + c.Length || c.Kind == "Background") continue;
            var track = tracks.Find(t => t.Id == c.Track);
            bool visible = c.Track >= 0 && c.Kind != "Audio" && track?.Hidden != true && !c.LayerHidden;
            bool audible = AudioMix.Audible(c) && !TrackSilent(c.Track);
            if (!visible && !audible) continue;
            if (!layers.TryGetValue(c.Track, out var layer) || !ReferenceEquals(c, layer.Clip))
            {
                if (layer != null) ReleaseLayer(layer);
                bool warmed=upcoming.TryGetValue(c.Track,out var next) && ReferenceEquals(next.Clip,c);
                layer = warmed ? next! : new PreviewLayer(c);
                layers[c.Track] = layer;
                if(warmed){
                    upcoming.Remove(c.Track);
                    layer.Warming=false;
                    ResetHost(layer.Host!);
                    if(layer.Player!=null && !layer.Opening && !layer.Failed && playing && !layer.Running){
                        layer.Player.Play();layer.Running=true;
                    }
                }else OpenLayer(layer);
            }
            layer.Active = true;
            if(layer.AudioPlayer is MediaPlayer sound){
                sound.Volume=playing ? AudioMix.Level(c,time,activeClips,TrackSilent) : 0;
                continue;
            }
            if (layer.View == null) continue;
            visualRank+=2;
            if(layer.Host!=null && Panel.GetZIndex(layer.Host)!=visualRank)Panel.SetZIndex(layer.Host,visualRank);
            if(c.GifPeriod>0 && layer.View is Canvas host && host.Children[0] is Image gif){
                gif.Source=GifPreview.At(c,time);
            }
            ApplyMotion(layer.View,c,time,projectWidth);
            if(!visible)layer.View.Opacity=0;
            if (layer.Player is MediaElement player && !layer.Failed)
            {
                player.IsMuted = !playing || !audible;
                player.Volume = audible ? AudioMix.Level(c,time,activeClips,TrackSilent) : 0;
            }
        }
        foreach (var pair in layers)
        {
            if(pair.Value.Active)continue;
            layers.Remove(pair.Key);
            ReleaseLayer(pair.Value);
        }
        UpdateTransitions(force);
        SyncPreview(force || !playing);
        Handles.Visibility=playing?Visibility.Hidden:Visibility.Visible;
        if(!playing)UpdateCanvasTools();
    }

    void ReleaseLayer(PreviewLayer layer)
    {
        layer.Active = false;
        layer.AudioPlayer?.Close();
        if (layer.Player is MediaElement player) player.Close();
        if (layer.Host != null) Stage.Children.Remove(layer.Host);
    }

    void OpenLayer(PreviewLayer layer)
    {
        var c = layer.Clip;
        var box=c.Bounds(projectWidth,projectHeight);
        if (c.SourceFile && (c.Missing || !File.Exists(c.FilePath)))
        {
            layer.Failed = true;
            Status.Text = $"Missing file • Relink {c.Name} in Media";
            return;
        }
        if(c.Kind=="Audio"){
            // No visual or layout dependency for standalone sound, including voiceovers.
            var sound=new MediaPlayer{Volume=0,IsMuted=true};
            layer.AudioPlayer=sound;
            layer.Active=true;
            layer.Opening=true;
            sound.MediaOpened+=(_,_)=>{
                if(!layer.Active)return;
                layer.Opening=false;
                sound.Pause();
                SyncPreview(true);
            };
            sound.MediaFailed+=(_,_)=>{
                if(!layer.Active)return;
                layer.Failed=true;
                Status.Text=$"Cannot preview audio for {c.Name}. Video will continue.";
                SyncPreview(false);
            };
            sound.Open(new Uri(c.FilePath));
            sound.Pause();
            return;
        }
        if(c.Graphic)layer.View=Composition.Layout(c,box);
        else if (c.Kind == "Image")
        {
            layer.View = Composition.Layout(c,box,new Image { Source = c.GifPeriod>0?GifPreview.At(c,PreviewTime):PreviewStill(c), Stretch = Stretch.Fill });
        }
        else
        {
            var player = new MediaElement
            {
                LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close,
                ScrubbingEnabled = true, Stretch = Stretch.Uniform, Volume = 1, IsMuted = true
            };
            layer.Opening = true;
            layer.Player = player;
            layer.View = Composition.Layout(c,box,player);
            player.MediaOpened += (_, _) =>
            {
                if (!layer.Active) return;
                layer.Opening = false;
                player.SpeedRatio = c.Speed;
                if(!playing)player.Pause();
                Composition.Position(layer.View,box);
                if(layer.Warming){
                    player.Position=TimeSpan.FromSeconds(Math.Clamp(c.Start+(PreviewTime-c.At)*c.Speed,0,c.End));
                    return;
                }
                ApplyMotion(layer.View,c,PreviewTime,projectWidth);
                if (c.Kind=="Audio" || c.LayerHidden || tracks.Find(t=>t.Id==c.Track)?.Hidden==true)layer.View.Opacity=0;
                SyncPreview(true);
            };
            player.BufferingStarted += (_, _) =>
            {
                if (!layer.Active || layer.Warming) return;
                layer.Buffering = true;
                SyncPreview(false);
            };
            player.BufferingEnded += (_, _) =>
            {
                if (!layer.Active || layer.Warming) return;
                layer.Buffering = false;
                SyncPreview(true);
            };
            player.MediaFailed += (_, _) =>
            {
                if (!layer.Active) return;
                layer.Failed = true;
                Status.Text = $"Windows cannot preview {c.Name}. Check the source format.";
                SyncPreview(true);
            };
        }
        layer.View.IsHitTestVisible = false;
        layer.Host=FrameHost(layer.View);
        Panel.SetZIndex(layer.Host, c.Track);
        Stage.Children.Add(layer.Host);
        if (layer.Player is MediaElement media)
        {
            layer.Active = true;
            if(c.Kind=="Video" && c.Poster!=null){
                // Keep a decoded sample over the player while WPF starts presenting frames.
                var still=StillLayer(c);
                layer.Host.Children.Insert(1,still);
                media.MediaOpened+=async (_,_)=>{
                    await System.Threading.Tasks.Task.Delay(110);
                    if(layer.Active && !layer.Failed)layer.Host.Children.Remove(still);
                };
            }
            media.Source = new Uri(c.FilePath);
            media.Pause();
        }
    }

    void FreezePlayers()
    {
        frameTimer.Stop();
        playbackClock.Reset();
        foreach (var layer in layers.Values.Concat(upcoming.Values))
            if (!layer.Failed){
                if(layer.Player is {} video){video.IsMuted=true;video.Pause();}
                if(layer.AudioPlayer is {} audio){audio.IsMuted=true;audio.Pause();}
                layer.Running=false;
            }
    }

    void SyncPreview(bool seek)
    {
        // A pending sound decoder must never block the timeline. It joins at the current frame.
        ready = !layers.Values.Any(l => l.AudioPlayer==null && !l.Failed && (l.Opening || l.Buffering));
        if (!ready)
        {
            FreezePlayers();
            return;
        }
        bool start = playing && !playbackClock.IsRunning;
        bool checkDrift = Math.Abs(cursor - lastSync) >= .4;
        if (!seek && !start && !checkDrift) return;
        lastSync = cursor;
        foreach (var layer in layers.Values)
        {
            if (layer.Failed || layer.Opening) continue;
            var c = layer.Clip;
            double expected = Math.Clamp(c.Start + (PreviewTime - c.At) * c.Speed, c.Start, c.End);
            if(layer.AudioPlayer is MediaPlayer sound){
                if(seek || start || !layer.Running || Math.Abs(sound.Position.TotalSeconds-expected)>.1*c.Speed)
                    sound.Position=TimeSpan.FromSeconds(expected);
                if(playing && !layer.Running){
                    sound.SpeedRatio=c.Speed;
                    sound.IsMuted=false;
                    sound.Play();layer.Running=true;
                }else if(!playing){sound.IsMuted=true;sound.Pause();layer.Running=false;}
                continue;
            }
            if(layer.Player is not MediaElement player)continue;
            if (seek || start || Math.Abs(player.Position.TotalSeconds - expected) > .10 * c.Speed)
                player.Position = TimeSpan.FromSeconds(expected);
            player.IsMuted=!playing || !AudioMix.Audible(c) || TrackSilent(c.Track);
            if (playing && !layer.Running){player.Play();layer.Running=true;}
            else if(!playing){player.Pause();layer.Running=false;}
        }
        if (!start) return;
        playbackOrigin = cursor;
        playbackClock.Restart();
        frameTimer.Start();
    }

    void Pause()
    {
        bool wasPlaying=playing;
        playing = false;
        FreezePlayers();
        PlayButton.Content = "▶";
        Handles.Visibility=Visibility.Visible;
        if(wasPlaying && IsLoaded)UpdateCanvasTools();
    }

    void StartPlayback()
    {
        if (Duration <= 0 || playing) return;
        if (cursor >= Duration-Eps){
            cursor = 0;
            foreach(var layer in layers.Values)ReleaseLayer(layer);
            layers.Clear();
        }
        playing = true;
        RefreshContextBar();
        PlayButton.Content = "Ⅱ";
        RefreshPreview(true);
        ShowHead(true);
    }

    void Play(object sender, RoutedEventArgs e)
    {
        if (playing) Pause(); else StartPlayback();
    }

    void Fullscreen(object sender, RoutedEventArgs e)
    {
        if (fullPreview != null) { fullPreview.Close(); return; }
        // Mirror the existing stage so the players keep their source and clock.
        var display = new Window
        {
            Owner = this, Title = "DVideoEditor • Preview", WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Black, ShowInTaskbar = false,
            Content = new Grid { Background = new VisualBrush(Stage) { Stretch = Stretch.Uniform } }
        };
        fullPreview = display;
        display.PreviewKeyDown += (_, key) =>
        {
            if (key.Key is Key.Escape or Key.F11) display.Close();
            else if (key.Key == Key.Space) Play(display, key);
            else if (key.Key == Key.Home){SeekProject(0);StartPlayback();}
            else if (key.Key is Key.Left or Key.Right){
                bool resume=playing;
                SeekProject(cursor+(key.Key==Key.Left?-1:1)*(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)?5:1d/30));
                if(resume && cursor<Duration)StartPlayback();
            }
            else return;
            key.Handled = true;
        };
        display.MouseDoubleClick += (_, _) => display.Close();
        display.Closed += (_, _) => fullPreview = null;
        display.Loaded += (_, _) => display.WindowState = WindowState.Maximized;
        display.ShowDialog();
    }
}
