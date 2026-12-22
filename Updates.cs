using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Luma;

public partial class Editor
{
    const string ReleasePage="https://github.com/dhruv-bajaj/DVideoEditor/releases/latest";
    const string UpdateFeed="https://api.github.com/repos/dhruv-bajaj/DVideoEditor/releases/latest";
    const string SetupFile="DVideoEditor-Setup.exe", PortableFile="DVideoEditor-Portable.zip";
    static readonly HttpClient updateClient=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1024*1024
    };
    static Version InstalledRelease{
        get{var v=typeof(Editor).Assembly.GetName().Version!;return new(v.Major,v.Minor);}
    }
    // Only use release numbers and the presence of known filenames. Never launch a URL supplied by the response.
    sealed record ReleaseInfo(Version Number,bool Installer,bool Portable);
    static ReleaseInfo ReadRelease(string json){
        using var data=JsonDocument.Parse(json);
        var item=data.RootElement;
        if(item.ValueKind!=JsonValueKind.Object ||
           !item.TryGetProperty("draft",out var draft) || draft.ValueKind!=JsonValueKind.False ||
           !item.TryGetProperty("prerelease",out var preview) || preview.ValueKind!=JsonValueKind.False ||
           !item.TryGetProperty("tag_name",out var name) || name.ValueKind!=JsonValueKind.String ||
           name.GetString() is not {Length:>=2} tag || tag[0]!='R' ||
           !System.Text.RegularExpressions.Regex.IsMatch(tag,@"^R[1-9][0-9]*(\.[0-9]+)?\z") ||
           !Version.TryParse(tag[1..]+(tag.Contains('.')?"":".0"),out var number) ||
           !item.TryGetProperty("assets",out var assets) || assets.ValueKind!=JsonValueKind.Array)
            throw new JsonException();
        bool Published(string file)=>assets.EnumerateArray().Any(a=>a.ValueKind==JsonValueKind.Object &&
            a.TryGetProperty("name",out var key) && key.ValueKind==JsonValueKind.String && key.GetString()==file &&
            a.TryGetProperty("state",out var state) && state.ValueKind==JsonValueKind.String && state.GetString()=="uploaded");
        return new(number,Published(SetupFile),Published(PortableFile));
    }

    static bool CheckUpdates10(){
        const string sample="""{"tag_name":"R11","draft":false,"prerelease":false,"assets":[{"name":"DVideoEditor-Setup.exe","state":"uploaded"},{"name":"DVideoEditor-Portable.zip","state":"new"}]}""";
        if(ReadRelease(sample)!=new ReleaseInfo(new(11,0),true,false) || ReadRelease(sample.Replace("R11","R9")).Number>=new Version(10,0) ||
           ReadRelease(sample.Replace("R11","R10.10")).Number<=new Version(10,9))return false;
        foreach(var bad in new[]{sample.Replace("R11","R11-beta"),sample.Replace("false","true"),"{}", "invalid"}){
            try{ReadRelease(bad);return false;}catch(JsonException){}
        }
        return true;
    }

    void CheckForUpdates(object sender,RoutedEventArgs e){
        var dialog=PanelDialog("DVideoEditor updates",out var body,470);
        using var cancel=new CancellationTokenSource();
        var cards=new UniformGrid{Rows=1};
        body.Children.Add(cards);
        TextBlock VersionCard(string title,string value){
            var label=new TextBlock{Text=value,FontSize=23,FontWeight=FontWeights.SemiBold,Foreground=ColorOf("#9CEFD5")};
            cards.Children.Add(new Border{CornerRadius=new(8),Margin=new(3),Padding=new(13),Background=ColorOf("#10212B"),
                Child=new StackPanel{Children={new TextBlock{Text=title,Foreground=ColorOf("#ABC6D0")},label}}});
            return label;
        }
        VersionCard("Installed","R"+InstalledRelease);
        var latest=VersionCard("Latest stable","…");
        var message=new TextBlock{Text="Checking GitHub for updates…",TextWrapping=TextWrapping.Wrap,Margin=new(4,15,4,6)};
        body.Children.Add(message);
        var note=new TextBlock{Text="Only this check contacts GitHub. Your projects and media stay on this PC.",Style=(Style)FindResource("Note")};
        body.Children.Add(note);
        var buttons=new WrapPanel{Margin=new(0,9,0,0)};
        body.Children.Add(buttons);
        void Browse(string url){
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Win32Exception){message.Text="Open this address in your browser to continue. "+url;}
        }
        void Later(string label)=>AddAction(buttons,label,()=>dialog.Close()).IsCancel=true;
        Later("Cancel");
        dialog.Closed+=(_,_)=>cancel.Cancel();
        dialog.Loaded+=async (_,_)=>{
            try{
                using var request=new HttpRequestMessage(HttpMethod.Get,UpdateFeed);
                request.Headers.UserAgent.ParseAdd($"DVideoEditor/{InstalledRelease}");
                using var response=await updateClient.SendAsync(request,cancel.Token);
                response.EnsureSuccessStatusCode();
                var release=ReadRelease(await response.Content.ReadAsStringAsync(cancel.Token));
                if(cancel.IsCancellationRequested)return;
                latest.Text="R"+release.Number;
                bool newer=release.Number>InstalledRelease;
                message.Text=newer?"A new version of DVideoEditor is available.":"You’re up to date.";
                note.Text=newer?"Downloads open in your browser. Back up your projects and close the editor before installing.":"You can check again at any time. Updates are never installed automatically.";
                buttons.Children.Clear();
                if(newer && release.Installer)
                    AddAction(buttons,"Download update",()=>Browse(ReleasePage+"/download/"+SetupFile)).Style=(Style)FindResource("Primary");
                if(newer && release.Portable)
                    AddAction(buttons,"Portable ZIP",()=>Browse(ReleasePage+"/download/"+PortableFile));
                AddAction(buttons,"What’s new",()=>Browse(ReleasePage));
                Later(newer?"Later":"Close");
            }catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or JsonException){
                if(cancel.IsCancellationRequested)return;
                latest.Text="—";
                message.Text="Couldn’t check for updates. Try again later or visit GitHub directly.";
                buttons.Children.Clear();
                AddAction(buttons,"View releases",()=>Browse(ReleasePage));
                Later("Close");
            }
        };
        dialog.ShowDialog();
    }
}
