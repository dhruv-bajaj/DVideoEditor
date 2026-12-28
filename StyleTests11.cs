using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
public partial class Editor
{
    async Task CheckStyle11(string dir,Action<bool,string> check){
        var video=await Engine.Probe(Path.Combine(dir,"trim.mp4"));
        var styled=video with{Box=new(240,135,1440,810),Decor=new(180,42,"#00FF00",85,28)};
        ApplyProject([video],[styled]);
        Select(0,.25);
        var saved=SavedFrame.From("Lesson",styled,1920,1080);
        var path=Path.Combine(dir,"presets11.json");
        AtomicWrite(path,saved);
        var copy=JsonSerializer.Deserialize<SavedFrame>(File.ReadAllText(path))!;
        var changed=copy.Apply(video with{At=8,Start=.5},960,540);
        check(copy.Valid && changed.At==8 && changed.Start==.5 && changed.Box?.W==720 && changed.Decor==styled.Decor,"saved framing scales and preserves target timing");
        check(await CheckProjects(dir),"decorated video project roundtrip");
        foreach(int index in new[]{1,2,3}){
            socialGuide.SelectedIndex=index;
            check(Handles.Children.Count>=3,"preview overlay "+socialGuide.SelectedItem);
        }
        var file=Path.Combine(dir,"trim11.png");
        await WriteFrame(Snapshot() with{Background="#FFFFFF"},.25,file,default);
        socialGuide.SelectedIndex=0;
        await Engine.Render([styled with{End=.5}],Path.Combine(dir,"decorated11.mp4"),640,360,"#FFFFFF","High",default,1920,1080);
        using var input=File.OpenRead(file);
        var image=new FormatConvertedBitmap(BitmapFrame.Create(input,BitmapCreateOptions.None,BitmapCacheOption.OnLoad),PixelFormats.Bgra32,null,0);
        byte[] At(int x,int y){
            byte[] rgb=new byte[4];image.CopyPixels(new System.Windows.Int32Rect(x,y,1,1),rgb,4,0);return rgb;
        }
        check(At(20,20)[0]>245 && At(254,145)[0]>190 && At(900,150)[1]>170 && At(900,150)[2]<60 &&
            At(900,540)[2]>180 && At(900,540)[1]<60 && At(900,955)[0]<235,"rounded mask, green border, shadow, clean guide-free export");
    }
}
