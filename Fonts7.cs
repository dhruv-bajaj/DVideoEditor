using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace Luma;

public static partial class Artwork
{
    static readonly Dictionary<string,FontFamily> families=new(StringComparer.OrdinalIgnoreCase);
    internal static string FontDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"LumaStudio","Fonts");
    internal static string[] FontsAvailable {get;private set;}=[];
    static Artwork(){
        foreach(var family in Fonts.SystemFontFamilies)families.TryAdd(family.Source,family);
        if(Directory.Exists(FontDir)){
            try{
                foreach(var dir in Directory.GetDirectories(FontDir).Order()){
                    try{ReadFamilies(dir);}catch(Exception ex){System.Diagnostics.Debug.WriteLine(ex.Message);}
                }
            }catch(IOException){}
            catch(UnauthorizedAccessException){}
        }
        SortFonts();
    }
    static void SortFonts()=>FontsAvailable=families.Keys.OrderBy(n=>n,StringComparer.OrdinalIgnoreCase).ToArray();
    internal static int FontRevision {get;private set;}
    static string ReadFamilies(string dir){
        var fonts=Fonts.GetFontFamilies(new Uri(Path.GetFullPath(dir)+Path.DirectorySeparatorChar));
        string? added=null;
        foreach(var family in fonts){
            var name=family.Source.Split('#').Last();
            if(string.IsNullOrWhiteSpace(name))continue;
            string key=name+" (imported)";
            families[key]=family;
            FontRevision++;
            added??=key;
        }
        return added??throw new InvalidDataException("Windows could not read a font family from this file.");
    }
    internal static string ImportFont(string file){
        var ext=Path.GetExtension(file).ToLowerInvariant();
        if(ext is not (".otf" or ".ttf"))throw new InvalidDataException("Choose a TTF or OTF font file.");
        var dir=Path.Combine(FontDir,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var copy=Path.Combine(dir,"typeface"+ext);
        File.Copy(file,copy);
        try{
            var key=ReadFamilies(dir);
            SortFonts();
            return key;
        }catch{
            try{File.Delete(copy);Directory.Delete(dir);}catch(IOException){}
            throw;
        }
    }
    public static string Resolve(string family)=>family!=null && families.ContainsKey(family)?family:"Segoe UI";
    public static FontFamily Family(string name)=>families[Resolve(name)];
}

public partial class Editor
{
    sealed record FontPrefs(List<string> Favorites,List<string> Recent);
    FontPrefs? fontPrefs;
    static string FontSettings=>Path.Combine(DataDir,"fonts.json");
    FontPrefs FontChoices(){
        if(fontPrefs!=null)return fontPrefs;
        try{
            if(!testing && File.Exists(FontSettings) && JsonSerializer.Deserialize<FontPrefs>(File.ReadAllText(FontSettings))
                is {Favorites:not null,Recent:not null} saved)return fontPrefs=saved;
        }catch(Exception ex){Status.Text=ex.Message;}
        return fontPrefs=new([],[]);
    }
    void SaveFontChoices(){
        if(testing)return;
        try{AtomicWrite(FontSettings,FontChoices());}
        catch(Exception ex){Status.Text="Could not save font preferences. "+ex.Message;}
    }
    void RecentFont(string font){
        var recent=FontChoices().Recent;
        recent.Remove(font);recent.Insert(0,font);
        if(recent.Count>12)recent.RemoveRange(12,recent.Count-12);
        SaveFontChoices();
    }
    void BrowseFonts(){
        if(!CanEdit(false) || !TextSelection || Current is not Clip {Art:ArtSpec a} c || c.Kind is not ("Text" or "Caption"))return;
        var dialog=PanelDialog("Browse fonts",out var body,630);
        var prefs=FontChoices();
        var head=new DockPanel();
        var filter=new ComboBox{ItemsSource=new[]{"All fonts","Favorites","Recent","Imported"},SelectedIndex=0,Width=130,Margin=new(3)};
        DockPanel.SetDock(filter,Dock.Right);head.Children.Add(filter);
        var search=new TextBox{Margin=new(3),ToolTip="Search font families"};
        head.Children.Add(search);body.Children.Add(head);
        var preview=new TextBlock{Text=a.Text.ReplaceLineEndings(" "),FontSize=28,Margin=new(10,10,10,12),
            TextTrimming=TextTrimming.CharacterEllipsis,Height=46,VerticalAlignment=VerticalAlignment.Center};
        body.Children.Add(preview);
        var list=new ListBox{Background=ColorOf("#10232E"),BorderThickness=new(0),Height=Math.Clamp(SystemParameters.WorkArea.Height-370,140,310)};
        ScrollViewer.SetHorizontalScrollBarVisibility(list,ScrollBarVisibility.Disabled);
        body.Children.Add(list);
        var actions=new WrapPanel{Margin=new(0,9,0,0)};body.Children.Add(actions);
        var use=AddAction(actions,"Apply font",()=>dialog.DialogResult=true);
        use.Style=(Style)FindResource("Primary");use.IsDefault=true;
        void Update(){
            use.IsEnabled=list.SelectedItem!=null;
            if(list.SelectedItem is ListBoxItem {Tag:string name})preview.FontFamily=Artwork.Family(name);
        }
        void Populate(string? chosen){
            list.Items.Clear();
            IEnumerable<string> source=filter.SelectedIndex switch{
                1=>prefs.Favorites,2=>prefs.Recent,3=>Artwork.FontsAvailable.Where(f=>f.EndsWith(" (imported)")),_=>Artwork.FontsAvailable};
            foreach(var name in source.Where(n=>n.Contains(search.Text.Trim(),StringComparison.OrdinalIgnoreCase))){
                var label=new TextBlock{Text=name,Foreground=Brushes.White,FontSize=13,Width=205,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center};
                var example=new TextBlock{FontFamily=Artwork.Family(name),Foreground=ColorOf("#B5EEDB"),
                    Text="Every moment  Aa 123",FontSize=19,VerticalAlignment=VerticalAlignment.Center};
                var row=new DockPanel{Margin=new(2)};
                var star=AddAction(row,prefs.Favorites.Contains(name)?"★":"☆",()=>{
                    if(!prefs.Favorites.Remove(name))prefs.Favorites.Add(name);
                    SaveFontChoices();Populate(name);
                });
                star.ToolTip="Toggle favorite";star.Padding=new(6,2,6,2);
                row.Children.Add(label);row.Children.Add(example);
                var item=new ListBoxItem{Tag=name,Content=row,Background=ColorOf("#193442")};
                list.Items.Add(item);
                if(name==chosen)list.SelectedItem=item;
            }
            if(list.SelectedIndex<0 && list.Items.Count>0)list.SelectedIndex=0;
            if(list.SelectedItem!=null)list.ScrollIntoView(list.SelectedItem);
            Update();
        }
        AddAction(actions,"Import TTF or OTF…",()=>{
            var open=new OpenFileDialog{Filter="Font files|*.ttf;*.otf"};
            if(open.ShowDialog(dialog)!=true)return;
            try{
                var name=Artwork.ImportFont(open.FileName);
                search.Clear();filter.SelectedIndex=3;Populate(name);
                styledClip=null;UpdateTitles();
            }catch(Exception ex){MessageBox.Show(dialog,ex.Message,"Import font");}
        });
        AddAction(actions,"Cancel",()=>dialog.Close()).IsCancel=true;
        body.Children.Add(new TextBlock{Text="Imported fonts stay in DVideoEditor on this PC. Use fonts you have permission to use.",Style=(Style)FindResource("Note")});
        list.SelectionChanged+=(_,_)=>Update();
        filter.SelectionChanged+=(_,_)=>Populate(a.FontFamily);
        search.TextChanged+=(_,_)=>Populate(a.FontFamily);
        Populate(a.FontFamily);dialog.Loaded+=(_,_)=>search.Focus();
        if(dialog.ShowDialog()==true && list.SelectedItem is ListBoxItem {Tag:string picked}){
            RecentFont(picked);
            if(selection.Count>1)EditGroup(item=>item with{Art=item.Art! with{FontFamily=picked},StyleOverride=item.Kind=="Caption"});
            else if(picked!=a.FontFamily)ChangeStyle(old=>old with{FontFamily=picked});
        }
    }
}
