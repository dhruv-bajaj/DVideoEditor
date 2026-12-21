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
        frameTimer.Tick += (_, _) =>
        {
            if (!playing || !playbackClock.IsRunning) return;
            cursor = Math.Min(Duration, playbackOrigin + playbackClock.Elapsed.TotalSeconds);
            if (cursor >= Duration) Pause();
            RefreshPreview();
            ShowHead(true);
        };
        Closed += (_, _) =>
        {
            waveStop.Cancel();
            Pause();
            foreach (var layer in layers.Values) ReleaseLayer(layer);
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
        foreach (var c in clips)
        {
            if (time < c.At || time >= c.At + c.Length || c.Kind == "Background") continue;
            var track = tracks.Find(t => t.Id == c.Track);
            bool visible = c.Track >= 0 && c.Kind != "Audio" && track?.Hidden != true;
            bool audible = AudioMix.Audible(c) && !TrackSilent(c.Track);
            if (!visible && !audible) continue;
            if (!layers.TryGetValue(c.Track, out var layer) || !ReferenceEquals(c, layer.Clip))
            {
                if (layer != null) ReleaseLayer(layer);
                layer = new PreviewLayer(c);
                layers[c.Track] = layer;
                OpenLayer(layer);
            }
            layer.Active = true;
            if (layer.View == null) continue;
            ApplyMotion(layer.View,c,time,projectWidth);
            if(!visible)layer.View.Opacity=0;
            if (layer.Player is MediaElement player && !layer.Failed)
            {
                player.IsMuted = !audible;
                player.Volume = audible ? AudioMix.Level(c,time,clips,TrackSilent) : 0;
            }
        }
        foreach (var pair in layers.Where(x => !x.Value.Active).ToArray())
        {
            layers.Remove(pair.Key);
            ReleaseLayer(pair.Value);
        }
        UpdateTransitions();
        SyncPreview(force || !playing);
        Handles.Visibility=playing?Visibility.Hidden:Visibility.Visible;
        if(!playing)UpdateCanvasTools();
    }

    void ReleaseLayer(PreviewLayer layer)
    {
        layer.Active = false;
        if (layer.Player is MediaElement player) player.Close();
        if (layer.View != null) Stage.Children.Remove(layer.View);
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
        if(c.Graphic)layer.View=Composition.Layout(c,box);
        else if (c.Kind == "Image")
        {
            layer.View = Composition.Layout(c,box,new Image { Source = PreviewStill(c), Stretch = Stretch.Fill });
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
                Composition.Position(layer.View,box);
                ApplyMotion(layer.View,c,PreviewTime,projectWidth);
                if (c.Kind=="Audio" || tracks.Find(t=>t.Id==c.Track)?.Hidden==true)layer.View.Opacity=0;
                SyncPreview(true);
            };
            player.BufferingStarted += (_, _) =>
            {
                if (!layer.Active) return;
                layer.Buffering = true;
                SyncPreview(false);
            };
            player.BufferingEnded += (_, _) =>
            {
                if (!layer.Active) return;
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
        Panel.SetZIndex(layer.View, c.Track);
        Stage.Children.Add(layer.View);
        if (layer.Player is MediaElement media)
        {
            layer.Active = true;
            media.Source = new Uri(c.FilePath);
            media.Pause();
        }
    }

    void FreezePlayers()
    {
        frameTimer.Stop();
        playbackClock.Reset();
        foreach (var layer in layers.Values)
            if (!layer.Failed && !layer.Opening) layer.Player?.Pause();
    }

    void SyncPreview(bool seek)
    {
        // A slow source stalls all tracks at the same cursor, including audio.
        ready = !layers.Values.Any(l => !l.Failed && (l.Opening || l.Buffering));
        if (!ready)
        {
            if (playbackClock.IsRunning) FreezePlayers();
            return;
        }
        bool start = playing && !playbackClock.IsRunning;
        bool checkDrift = Math.Abs(cursor - lastSync) >= .4;
        if (!seek && !start && !checkDrift) return;
        lastSync = cursor;
        foreach (var layer in layers.Values)
        {
            if (layer.Player is not MediaElement player || layer.Failed) continue;
            var c = layer.Clip;
            double expected = Math.Clamp(c.Start + (PreviewTime - c.At) * c.Speed, c.Start, c.End);
            if (seek || start || Math.Abs(player.Position.TotalSeconds - expected) > .10 * c.Speed)
                player.Position = TimeSpan.FromSeconds(expected);
            if (start) player.Play();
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
        if (cursor >= Duration) cursor = 0;
        playing = true;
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
            Owner = this, Title = "Luma Studio • Preview", WindowStyle = WindowStyle.None,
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
