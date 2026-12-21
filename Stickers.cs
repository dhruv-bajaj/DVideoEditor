using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace Luma;
static class Stickers
{
    internal static readonly Dictionary<string,(string color,string path)> Items=new(){
        ["Heart"]=("#FF537A","M50 91 C40 81 4 59 4 30 C4 3 37 0 50 22 C63 0 96 3 96 30 C96 59 60 81 50 91 Z"),
        ["Sparkle"]=("#FFC94E","M42 4 Q45 45 80 49 Q45 53 42 96 Q38 53 4 49 Q38 45 42 4 Z M82 1 Q84 17 98 19 Q84 21 82 37 Q80 21 66 19 Q80 17 82 1 Z"),
        ["Bolt"]=("#FFB940","M55 2 L15 56 44 56 36 98 88 37 57 37 75 2 Z"),
        ["Star"]=("#FFA338","M50 1 L64 33 99 38 73 62 80 97 50 80 20 97 27 62 1 38 36 33 Z"),
        ["Check"]=("#4EE4BA","M2 49 L16 35 39 57 83 10 98 24 39 89 Z"),
        ["Arrow"]=("#6DCCFF","M3 39 L57 39 57 12 99 50 57 88 57 61 3 61 Z"),
        ["Curved arrow"]=("#9B99FF","M5 93 Q5 25 60 25 L60 4 97 37 60 69 60 48 Q21 48 5 93 Z"),
        ["Play"]=("#F34865","M16 4 L95 50 16 96 Z"),
        ["Bubble"]=("#83D7FF","M19 6 H81 Q98 6 98 23 V56 Q98 74 81 74 H51 L16 97 23 74 H19 Q2 74 2 56 V23 Q2 6 19 6 Z"),
        ["Crown"]=("#FFCA45","M3 18 L29 45 50 6 71 45 97 18 85 76 15 76 Z M15 82 H85 V94 H15 Z"),
        ["Cross"]=("#FF6048","M4 20 L20 4 50 34 80 4 96 20 66 50 96 80 80 96 50 66 20 96 4 80 34 50 Z"),
        ["Burst"]=("#FF8177","M50 0 L60 22 80 8 76 32 100 34 82 51 99 68 75 68 80 94 59 79 50 100 40 79 19 94 24 68 0 68 18 51 0 34 24 32 19 8 40 22 Z"),
        ["Music"]=("#BB96FF","M31 17 L87 4 87 68 C87 90 51 90 51 73 Q51 58 74 58 V26 L44 33 V81 C44 102 8 102 8 85 Q8 70 31 70 Z"),
        ["Moon"]=("#FFE38A","M71 4 A47 47 0 1 0 96 72 A40 40 0 0 1 71 4 Z"),
        ["Bookmark"]=("#69D6C5","M20 4 H80 V96 L50 73 20 96 Z")
    };
    internal static Shape Draw(string path)=>new Path{Data=Geometry.Parse(path),Stretch=Stretch.Uniform,StrokeLineJoin=PenLineJoin.Round};
}

public partial class Editor
{
    async void StickersClick(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("Stickers",out var body,562);
        var tiles=new UniformGrid{Columns=5};
        body.Children.Add(tiles);
        string? chosen=null;
        foreach(var (name,item) in Stickers.Items){
            var glyph=Stickers.Draw(item.path);
            glyph.Width=glyph.Height=42;glyph.Fill=Artwork.BrushFor(item.color);
            var button=AddAction(tiles,name,()=>{chosen=name;dialog.DialogResult=true;});
            button.Padding=new(1,9,1,6);
            button.Content=new StackPanel{Children={glyph,new TextBlock{Text=name,FontSize=11,Margin=new(0,6,0,0),HorizontalAlignment=HorizontalAlignment.Center}}};
        }
        body.Children.Add(new TextBlock{Text="Add a sticker above the video, then use Style to recolor it or Animate to add motion.",TextWrapping=TextWrapping.Wrap,Margin=new(4,12,4,6)});
        var actions=new WrapPanel();body.Children.Add(actions);
        AddAction(actions,"Import GIF or PNG…",()=>dialog.DialogResult=true).Style=(Style)FindResource("Primary");
        AddAction(actions,"Cancel",()=>dialog.DialogResult=false).IsCancel=true;
        if(dialog.ShowDialog()!=true)return;
        double side=Math.Min(projectWidth,projectHeight)*.26;
        var box=new TransformSpec((projectWidth-side)/2,(projectHeight-side)/2,side,side);
        if(chosen!=null){
            InsertGraphic("Shape",new ArtSpec(Shape:chosen,Color:Stickers.Items[chosen].color),box);
            return;
        }
        var open=new OpenFileDialog{Filter="Sticker files|*.png;*.gif"};
        if(open.ShowDialog(this)!=true)return;
        await Run(async ()=>{
            var file=assets.FirstOrDefault(a=>!a.Missing && a.FilePath.Equals(open.FileName,StringComparison.OrdinalIgnoreCase))??await Engine.Probe(open.FileName);
            if(file.Kind!="Image"){Status.Text="Choose a GIF or PNG image.";return;}
            var at=Frame(cursor);
            double duration=Math.Min(5,MaxSeconds-at);
            if(duration<1d/30-Eps || tracks.Count>=20){Status.Text="Leave space for a new track and at least one frame.";return;}
            Remember();
            if(!assets.Contains(file))assets.Add(file);
            int id=NewTrack(false);
            tracks[^1]=tracks[^1] with{Name="Sticker "+id};
            clips.Add(file with{Box=box,Track=id,At=at,Start=0,End=duration,Duration=Math.Max(duration,file.Duration)});
            RefreshMedia();Select(clips.Count-1);Rail.ScrollToTop();ProjectChanged();
        });
    }
}
