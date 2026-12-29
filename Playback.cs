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
        public Clip Clip { get; set; } = clip;
        public FrameworkElement? View;
        public Image? LiveImage;
        public GpuPreviewStream? Stream;
        public int SampleVersion,Edge,Divisor;
        public string Source="";
        public long LastStored=-1,StreamStart;
        public double SampleTime=-1;
        public MediaElement? Player;
        public PreviewAudio? AudioPlayer;
        public Canvas? Host;
        public bool Warming,Running;
        public bool Opening, Buffering, Failed, Opened;
        public bool Active;
        public int SeekGeneration;
        public FrameworkElement? SeekStill;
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
            if(!playing)return;
            if(!playbackClock.IsRunning){RefreshPreview();return;}
            // Follow only while the playhead is in view, so manual scrolling sticks.
            double previous=X(cursor)-Rail.HorizontalOffset;
            cursor = Math.Min(Duration, playbackOrigin + playbackClock.Elapsed.TotalSeconds);
            if (cursor >= Duration) Pause();
            RefreshPreview();
            MeasurePlayback();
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

    // A split creates two timeline records but can leave one continuous decode.
    // The incoming clip still supplies its own gain, fades, mute and motion.
    static bool ContinuousSource(Clip left,Clip right)=>
        left.Track==right.Track && left.Kind==right.Kind && !left.Missing && !right.Missing &&
        left.FilePath==right.FilePath && left.Speed==right.Speed &&
        Math.Abs(left.Until-right.At)<Eps && Math.Abs(left.End-right.Start)<Eps &&
        (left.Kind=="Audio" || (left.Kind=="Video" && left.Transition=="None" &&
            left.Decor==right.Decor && left.Frame==right.Frame && left.Box==right.Box && left.Look==right.Look && left.CircleCrop==right.CircleCrop &&
            left.FrameShape==right.FrameShape));

    void RefreshPreview(bool force = false)
    {
        double time = PreviewTime;
        lateFrame=false;
        showingSection=TrySection(time);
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
            layers.TryGetValue(c.Track, out var layer);
            if(playing && !force && layer is {Running:true,Failed:false} &&
                !ReferenceEquals(c,layer.Clip) && ContinuousSource(layer.Clip,c)){
                layer.Clip=c;
                if(layer.View is Canvas canvas)canvas.Tag=c;
            }
            if (layer==null || !ReferenceEquals(c, layer.Clip))
            {
                if (layer != null) ReleaseLayer(layer);
                bool warmed=upcoming.TryGetValue(c.Track,out var next) && !next.Failed && ReferenceEquals(next.Clip,c);
                layer = warmed ? next! : new PreviewLayer(c);
                layers[c.Track] = layer;
                if(warmed){
                    upcoming.Remove(c.Track);
                    layer.Warming=false;
                    ResetHost(layer.Host!);
                    if(layer.Player!=null && !layer.Opening && !layer.Failed && playing && !layer.Running){
                        GuardTrimSeek(layer,c.Start);
                        layer.Player.Play();layer.Running=true;
                        layer.Player.Position=TimeSpan.FromSeconds(Math.Clamp(c.Start+(time-c.At)*c.Speed,c.Start,c.End));
                    }
                }else OpenLayer(layer);
            }
            layer.Active = true;
            if(layer.AudioPlayer is PreviewAudio sound){
                sound.Volume=playing ? AudioMix.Level(c,time,activeClips,TrackSilent) : 0;
                if(layer.View==null)continue;
            }
            if (layer.View == null) continue;
            if(layer.Host!=null)layer.Host.Visibility=showingSection?Visibility.Hidden:Visibility.Visible;
            if(showingSection){
                if(layer.Stream!=null)StopVideo(layer);
                layer.Opening=false;continue;
            }
            ApplyMediaScale(layer);
            RefreshVideoImage(layer,time);
            visualRank+=2;
            if(layer.Host!=null && Panel.GetZIndex(layer.Host)!=visualRank)Panel.SetZIndex(layer.Host,visualRank);
            if(c.GifPeriod>0 && layer.View is Canvas host && Composition.Source(host) is Image gif){
                gif.Source=GifPreview.At(c,time);
            }
            if(c.Portrait is {} path)
                Composition.Position(layer.View,path.At(c.Bounds(projectWidth,projectHeight),c.Start+(time-c.At)*c.Speed));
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
        if(!showingSection)UpdateTransitions(force);
        else if(upcoming.Count>0){
            foreach(var l in upcoming.Values)ReleaseLayer(l);
            upcoming.Clear();
        }
        SyncPreview(force || !playing);
        Handles.Visibility=playing?Visibility.Hidden:Visibility.Visible;
        if(!playing)UpdateCanvasTools();
    }

    void ReleaseLayer(PreviewLayer layer)
    {
        layer.Active = false;
        StopVideo(layer);
        layer.AudioPlayer?.Close();
        if(layer.Player is MediaElement player){
            player.IsMuted=true;
            if(IsLoaded && !layer.Opening && !layer.Failed){
                player.Pause();
                player.UnloadedBehavior=MediaState.Manual;
                RetireVideo(player);
            }else player.Close();
        }
        if (layer.Host != null) Stage.Children.Remove(layer.Host);
    }

    // Allow the old video to release after the next player is ready.
    async void RetireVideo(MediaElement player){
        await WaitForPreviewOpen(200);
        player.Close();
    }
    async System.Threading.Tasks.Task WaitForPreviewOpen(int delay){
        await System.Threading.Tasks.Task.Delay(delay);
        for(int i=0;i<20 && IsLoaded && layers.Values.Any(l=>l.Opening && !l.Failed);i++)
            await System.Threading.Tasks.Task.Delay(100);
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
            layer.Active=true;
            layer.AudioPlayer=new PreviewAudio(c.FilePath,error=>{
                if(!layer.Active)return;
                layer.Failed=true;layer.Running=false;
                Status.Text=$"Cannot preview audio for {c.Name}. {error}";
            });
            return;
        }
        if(c.Kind=="Video" && !Perf.Compatibility && !useWindowsPlayer.Contains(c.FilePath)){
            OpenVideoImage(layer,box);return;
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
                if (!layer.Active || layer.Failed) return;
                layer.Opened=true;
                layer.Opening = false;
                player.SpeedRatio = c.Speed;
                if(!playing)player.Pause();
                Composition.Position(layer.View,c.Portrait?.At(box,c.Start+Math.Max(0,PreviewTime-c.At)*c.Speed)??box);
                if(layer.Warming){
                    player.Pause();
                    player.Position=TimeSpan.FromSeconds(c.Start);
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
                if(RejectProxy(c,layer.Source)){
                    layer.Source=c.FilePath;player.Source=new Uri(c.FilePath);player.Pause();return;
                }
                layer.Opening=false;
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
            if(c.Kind=="Video"){
                double sample=layer.Warming?c.Start:Math.Clamp(c.Start+(PreviewTime-c.At)*c.Speed,c.Start,Math.Max(c.Start,c.End-c.Speed/30));
                if(sample>0)media.Visibility=Visibility.Hidden;
                // Keep a decoded sample over the player while WPF starts presenting frames.
                var still=StillLayer(c with{Start=sample});
                layer.Host.Children.Insert(1,still);
                media.MediaOpened+=async (_,_)=>{
                    // MediaOpened can precede the backend's initial position reset.
                    // Keep the sample visible while the decoder settles at the in-point.
                    await System.Threading.Tasks.Task.Delay(80);
                    for(int retry=0;layer.Active && !layer.Failed && media.Position.TotalSeconds+.001<layer.Clip.Start;retry++){
                        if(retry>=12){
                            Status.Text=$"Cannot seek to the trimmed start of {c.Name}. Showing its retained still.";
                            media.IsMuted=true;
                            layer.Failed=true;
                            media.Pause();
                            SyncPreview(true);
                            return;
                        }
                        var active=layer.Clip;
                        double target=layer.Warming?active.Start:Math.Clamp(active.Start+(PreviewTime-active.At)*active.Speed,active.Start,active.End);
                        media.Position=TimeSpan.FromSeconds(target);
                        await System.Threading.Tasks.Task.Delay(80);
                    }
                    await System.Threading.Tasks.Task.Delay(35);
                    if(layer.Active && !layer.Failed){
                        if(layer.SeekGeneration==0)media.Visibility=Visibility.Visible;
                        layer.Host.Children.Remove(still);
                    }
                };
            }
            WatchOpening(layer);
            layer.Source=PreviewSource(c);
            media.Source = new Uri(layer.Source);
            media.Pause();
        }
    }

    // A local WPF open occasionally returns no callback when replacing simultaneous
    // audio and video. Retry once, then let other tracks continue on failure.
    async void WatchOpening(PreviewLayer layer){
        await System.Threading.Tasks.Task.Delay(1250);
        bool Pending()=>layer.Active && !layer.Opened && layer.Opening && !layer.Failed && IsLoaded;
        if(!Pending())return;
        try{
            var uri=new Uri(layer.Source);
            if(layer.Player is {} player){
                player.IsMuted=true;player.Source=null;player.Source=uri;player.Pause();
            }
            await System.Threading.Tasks.Task.Delay(8000);
        }catch(Exception ex) when(ex is InvalidOperationException or System.Runtime.InteropServices.COMException or IOException){
            Debug.WriteLine(ex);
        }
        if(!Pending())return;
        layer.Opening=false;layer.Failed=true;
        Status.Text="Preview timed out for "+layer.Clip.Name+". Other tracks will continue.";
        SyncPreview(true);
    }

    // WPF can briefly present the source keyframe during a seek, even after Position changes.
    // Cover the decoder with a sample from the retained range until playback has settled.
    async void GuardTrimSeek(PreviewLayer layer,double target){
        if(layer.Player is not {} media || layer.Host is not {} host || layer.Clip.Start<=0 || layer.Failed)return;
        int generation=++layer.SeekGeneration;
        var clip=layer.Clip;
        var sample=clip with{Start=Math.Clamp(target,clip.Start,Math.Max(clip.Start,clip.End-clip.Speed/30))};
        media.Visibility=Visibility.Hidden;
        if(!playing)await System.Threading.Tasks.Task.Delay(45);
        if(!layer.Active || generation!=layer.SeekGeneration)return;
        if(!playing){
            var picture=await PictureAtStart(sample);
            if(!layer.Active || generation!=layer.SeekGeneration || layer.Failed)return;
            if(picture==null){
                if(layer.SeekStill==null && media.Position.TotalSeconds>=clip.Start)media.Visibility=Visibility.Visible;
                return;
            }
        }
        if(layer.SeekStill!=null)host.Children.Remove(layer.SeekStill);
        var still=layer.SeekStill=StillLayer(sample);
        host.Children.Insert(1,still);
        if(!playing)return;
        for(int frames=0,retries=0;frames<3;){
            await System.Threading.Tasks.Task.Delay(33);
            if(!layer.Active || layer.Failed || generation!=layer.SeekGeneration)return;
            if(media.Position.TotalSeconds+.001<clip.Start){
                if(++retries>30)return;
                media.Position=TimeSpan.FromSeconds(Math.Clamp(clip.Start+(PreviewTime-clip.At)*clip.Speed,clip.Start,clip.End));
                frames=0;
            }else frames++;
            if(!playing)return;
        }
        host.Children.Remove(still);
        layer.SeekStill=null;
        media.Visibility=Visibility.Visible;
    }

    void FreezePlayers()
    {
        frameTimer.Stop();
        playbackClock.Reset();
        foreach (var layer in layers.Values.Concat(upcoming.Values))
            if (!layer.Failed){
                if(layer.Player is {} video){
                    video.IsMuted=true;if(!layer.Opening)video.Pause();
                    if(!layer.Opening){
                        var c=layer.Clip;
                        video.Position=TimeSpan.FromSeconds(layer.Warming?c.Start:Math.Clamp(c.Start+(PreviewTime-c.At)*c.Speed,c.Start,c.End));
                    }
                }
                if(layer.AudioPlayer is {} audio){audio.IsMuted=true;if(!layer.Opening)audio.Pause();}
                layer.Running=false;
            }
    }

    void SyncAudio(PreviewLayer layer,PreviewAudio sound,bool seek)
    {
        var c=layer.Clip;
        double expected=Math.Clamp(c.Start+(PreviewTime-c.At)*c.Speed,c.Start,c.End);
        if(!layer.Running || (!sound.Starting && Math.Abs(sound.Position.TotalSeconds-expected)>(seek ? .045 : .1)*c.Speed))
            sound.Position=TimeSpan.FromSeconds(expected);
        if(playing && !layer.Running){
            sound.SpeedRatio=c.Speed;
            sound.IsMuted=false;
            sound.Play();layer.Running=true;
        }else if(!playing){sound.IsMuted=true;sound.Pause();layer.Running=false;}
    }

    void SyncPreview(bool seek)
    {
        // A pending sound decoder must never block the timeline. It joins at the current frame.
        ready = !layers.Values.Any(l => l.View!=null && !l.Failed && (l.Opening || l.Buffering));
        if (!ready)
        {
            FreezePlayers();
            if(playing && layers.Values.Any(l=>l.LiveImage!=null && l.Opening))frameTimer.Start();
            return;
        }
        bool start = playing && !playbackClock.IsRunning;
        bool checkDrift = Math.Abs(cursor - lastSync) >= .4;
        if (!seek && !start && !checkDrift) return;
        lastSync = cursor;
        foreach (var layer in layers.Values)
        {
            if (layer.Failed || layer.Opening) continue;
            if(layer.AudioPlayer is PreviewAudio sound){
                SyncAudio(layer,sound,seek || start);
                continue;
            }
            if(layer.LiveImage!=null){layer.Running=playing;continue;}
            if(layer.Player is not MediaElement player)continue;
            var c = layer.Clip;
            double expected = Math.Clamp(c.Start + (PreviewTime - c.At) * c.Speed, c.Start, c.End);
            bool startingLayer=playing && !layer.Running;
            if(!layer.Warming && (seek || startingLayer || start))GuardTrimSeek(layer,expected);
            if(!playing){player.Pause();layer.Running=false;}
            else if(startingLayer){player.Play();layer.Running=true;}
            if (seek || start || startingLayer || Math.Abs(player.Position.TotalSeconds - expected) > .10 * c.Speed)
                player.Position = TimeSpan.FromSeconds(expected);
            player.IsMuted=!playing || !AudioMix.Audible(c) || TrackSilent(c.Track);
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
        PlayButton.Content = "Play";
        Handles.Visibility=Visibility.Visible;
        if(wasPlaying && IsLoaded){
            if(!Perf.Compatibility && performanceReady)RefreshPreview(true);
            else UpdateCanvasTools();
            DisplayPerformance();
        }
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
        ResetMetrics();
        RefreshContextBar();
        PlayButton.Content = "Pause";
        RefreshPreview(true);
        ShowHead(true);
    }

    void Play(object sender, RoutedEventArgs e)
    {
        if (playing) Pause(); else StartPlayback();
    }

    void SwitchPreviewTab(object sender,RoutedEventArgs e){
        bool clean=sender==CleanView;
        CleanPreview.Visibility=clean?Visibility.Visible:Visibility.Collapsed;
        foreach(var tab in new[]{CleanView,EditView}){
            if((tab==CleanView)==clean)tab.SetResourceReference(BackgroundProperty,"Selected");
            else tab.Background=Brushes.Transparent;
        }
        Rail.Focus();
    }
    Window? floatingPreview;
    void TogglePreview(object sender,RoutedEventArgs e){
        if(floatingPreview!=null){floatingPreview.Close();return;}
        ShowPreview(false);
    }
    void Fullscreen(object sender, RoutedEventArgs e)
    {
        if (fullPreview != null) { fullPreview.Close(); return; }
        ShowPreview(true);
    }

    void ShowPreview(bool fullscreen){
        // Mirror the existing stage so the players keep their source and clock.
        var display = new Window
        {
            Owner = this, Title = "DVideoEditor • Preview", WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
            Background = Brushes.Black, ShowInTaskbar = false,
            Content = new Grid { Background = new VisualBrush(Stage) { Stretch = Stretch.Uniform } }
        };
        if(fullscreen)fullPreview=display;
        else{
            floatingPreview=display;
            display.WindowStyle=WindowStyle.SingleBorderWindow;
            display.ResizeMode=ResizeMode.CanResize;
            display.ShowInTaskbar=true;
            display.Width=Math.Min(900,SystemParameters.WorkArea.Width*.8);
            display.Height=Math.Min(560,SystemParameters.WorkArea.Height*.8);
            display.MinWidth=360;display.MinHeight=240;
            var screen=(Grid)display.Content;
            display.Content=null;
            var root=new DockPanel();
            var bar=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center,Margin=new(6)};
            DockPanel.SetDock(bar,Dock.Bottom);
            var time=new TextBlock{Foreground=Brushes.White,VerticalAlignment=VerticalAlignment.Center,Margin=new(8)};
            time.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding("Text"){Source=Time});
            bar.Children.Add(time);
            AddAction(bar,"−1f",()=>SeekProject(cursor-1d/30));
            var play=AddAction(bar,"Play",()=>Play(display,new RoutedEventArgs()));
            play.SetBinding(ContentControl.ContentProperty,new System.Windows.Data.Binding("Content"){Source=PlayButton});
            play.ContentTemplate=PlayButton.ContentTemplate;
            play.Width=52;
            AddAction(bar,"+1f",()=>SeekProject(cursor+1d/30));
            AddAction(bar,"Close",display.Close);
            root.Children.Add(bar);root.Children.Add(screen);
            display.Content=root;
            PopPreview.Content="Close";
        }
        display.PreviewKeyDown += (_, key) =>
        {
            if (key.Key==Key.Escape || key.Key==(fullscreen?Key.F11:Key.F10))display.Close();
            else if(!fullscreen && key.Key==Key.F11)display.WindowState=display.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
            else if(!Workspace.IsEnabled)return;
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
        if(fullscreen){
            display.MouseDoubleClick += (_, _) => display.Close();
            display.Closed += (_, _) => fullPreview = null;
            display.Loaded += (_, _) => display.WindowState = WindowState.Maximized;
            display.ShowDialog();
        }else{
            display.Closed+=(_,_)=>{floatingPreview=null;PopPreview.Content="PopOut";};
            display.SetBinding(IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=Workspace});
            display.Show();
        }
    }
}
