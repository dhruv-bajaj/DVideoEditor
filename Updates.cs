using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Threading;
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
    sealed record ReleaseInfo(Version Number,bool Installer,bool Portable,bool Manifest=false);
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
        return new(number,Published(SetupFile),Published(PortableFile),Published("update.json"));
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

    sealed record UpdateOptions(bool Check=true,bool Download=true,bool OnExit=false,
        string Skip="",string Snoozed="",DateTime RemindUtc=default){
        public bool Hidden(Version v)=>Skip==v.ToString() || (Snoozed==v.ToString() && DateTime.UtcNow<RemindUtc);
    }
    static string OptionsPath=>Path.Combine(DataDir,"update-settings.json");
    UpdateOptions options=new();
    ReleaseInfo? available;
    string? verifiedSetup;
    string updateError="";
    bool checking,installWhenReady;
    double fraction;
    CancellationTokenSource? downloading;
    readonly CancellationTokenSource updateLifetime=new();
    Action? repaintUpdates;
    Window? updateWindow;

    void InitUpdates(){
        if(testing)return;
        try{
            if(File.Exists(OptionsPath))options=JsonSerializer.Deserialize<UpdateOptions>(File.ReadAllText(OptionsPath))??new();
        }catch(Exception){Status.Text="Could not load update preferences. Review Check for updates.";options=new(false,false);}
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(12)};
        timer.Tick+=(_,_)=>{
            timer.Interval=TimeSpan.FromHours(12);
            if(options.Check && updateWindow==null)_=QueryUpdates();
        };
        Closed+=(_,_)=>{timer.Stop();updateLifetime.Cancel();};
        timer.Start();
    }
    void SaveOptions(UpdateOptions next){
        options=next;
        try{if(!testing)AtomicWrite(OptionsPath,options);}
        catch(Exception){Status.Text="Update preferences could only be saved for this session.";}
        ScheduleInstall();
        ShowUpdateState();
    }
    bool NewRelease=>available!=null && available.Number>InstalledRelease;
    bool CanFetch=>NewRelease && available is {Installer:true,Manifest:true} && CanAutoInstall;
    void ScheduleInstall(){
        if(available==null)return;
        bool queue=options.OnExit && verifiedSetup!=null && !options.Hidden(available.Number);
        if(!InstallUpdate(available.Number,queue?verifiedSetup!:"",true))
            updateError="Could not schedule the update. Check again to retry.";
    }
    void ShowUpdateState(){
        if(updateLifetime.IsCancellationRequested)return;
        bool show=NewRelease && !options.Hidden(available!.Number);
        UpdatesButton.Visibility=show || downloading!=null?Visibility.Visible:Visibility.Collapsed;
        UpdatesButton.Content=downloading!=null?$"Downloading update · {fraction:P0}":
            show?verifiedSetup!=null?$"Update ready · R{available!.Number}":$"Update available · R{available!.Number}":"Check for updates";
        repaintUpdates?.Invoke();
    }
    async Task QueryUpdates(){
        if(checking || downloading!=null || testing)return;
        checking=true;updateError="";ShowUpdateState();
        var token=updateLifetime.Token;
        bool fetch=false;
        try{
            using var request=new HttpRequestMessage(HttpMethod.Get,UpdateFeed);
            request.Headers.UserAgent.ParseAdd($"DVideoEditor/{InstalledRelease}");
            using var response=await updateClient.SendAsync(request,token);
            response.EnsureSuccessStatusCode();
            var result=ReadRelease(await response.Content.ReadAsStringAsync(token));
            if(token.IsCancellationRequested)return;
            if(available!=result || !File.Exists(verifiedSetup)){
                verifiedSetup=null;
                InstallUpdate(result.Number,"",true);
            }
            available=result;
            fetch=CanFetch && options.Check && options.Download && verifiedSetup==null && !options.Hidden(result.Number);
            ScheduleInstall();
        }catch(Exception ex) when(ex is HttpRequestException or OperationCanceledException or JsonException){
            updateError="Couldn’t check GitHub. Check your connection and try again.";
        }finally{checking=false;ShowUpdateState();}
        if(fetch)await FetchUpdate();
    }
    async Task FetchUpdate(){
        if(!CanFetch || checking || downloading!=null || available==null)return;
        var version=available.Number;
        using var source=CancellationTokenSource.CreateLinkedTokenSource(updateLifetime.Token);
        downloading=source;fraction=0;updateError="";ShowUpdateState();
        try{
            var progress=new Progress<double>(p=>{
                if(downloading!=source)return;
                fraction=Math.Clamp(p,0,1);
                UpdatesButton.Content=$"Downloading update · {fraction:P0}";
                repaintUpdates?.Invoke();
            });
            string path=await DownloadUpdateAsync(version,progress,source.Token);
            source.Token.ThrowIfCancellationRequested();
            verifiedSetup=path;
            ScheduleInstall();
        }catch(OperationCanceledException) when(source.IsCancellationRequested){
            updateError="Download canceled.";
        }catch(Exception){
            updateError="Could not download or verify this update. No installation was started. Check your connection and free space, then retry.";
        }finally{
            downloading=null;
            bool install=installWhenReady && updateWindow?.IsVisible==true && !source.IsCancellationRequested;
            installWhenReady=false;
            ShowUpdateState();
            if(install && verifiedSetup!=null)RequestInstall();
        }
    }
    void RequestInstall(){
        if(available==null)return;
        if(options.Hidden(available.Number))SaveOptions(options with{Skip="",Snoozed=""});
        if(verifiedSetup==null){
            installWhenReady=true;
            if(downloading==null)_=FetchUpdate();
            else ShowUpdateState();
            return;
        }
        if(InstallUpdate(available.Number,verifiedSetup,false))updateWindow?.Close();
        else{
            updateError="Couldn’t start the update. Finish active tasks and check again.";
            ShowUpdateState();
        }
    }
    void CheckForUpdates(object sender,RoutedEventArgs e){
        if(updateWindow!=null){updateWindow.Activate();return;}
        var dialog=PanelDialog("DVideoEditor updates",out var body,520);
        updateWindow=dialog;
        var cards=new UniformGrid{Rows=1};
        body.Children.Add(cards);
        TextBlock Card(string title,string value){
            var label=new TextBlock{Text=value,FontSize=23,FontWeight=FontWeights.SemiBold,Foreground=(System.Windows.Media.Brush)FindResource("Accent")};
            cards.Children.Add(new Border{CornerRadius=new(8),Margin=new(3),Padding=new(13),Background=(System.Windows.Media.Brush)FindResource("Field"),
                Child=new StackPanel{Children={new TextBlock{Text=title,Foreground=(System.Windows.Media.Brush)FindResource("Muted")},label}}});
            return label;
        }
        Card("Installed","R"+InstalledRelease);
        var latest=Card("Latest stable","…");
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new(4,12,4,6)};
        var bar=new ProgressBar{Minimum=0,Maximum=1,Height=6,Margin=new(4),Foreground=(System.Windows.Media.Brush)FindResource("Accent")};
        var note=new TextBlock{Style=(Style)FindResource("Note")};
        var actions=new WrapPanel{Margin=new(0,5,0,10)};
        body.Children.Add(message);body.Children.Add(bar);body.Children.Add(note);body.Children.Add(actions);
        void Browse(string url){
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Win32Exception){message.Text="Open this address in your browser to continue. "+url;}
        }
        var now=AddAction(actions,"Update now",RequestInstall);
        now.Style=(Style)FindResource("Primary");
        var stop=AddAction(actions,"Cancel download",()=>downloading?.Cancel());
        var portable=AddAction(actions,"Portable ZIP",()=>Browse(ReleasePage+"/download/"+PortableFile));
        AddAction(actions,"Release notes",()=>Browse(ReleasePage));
        var later=AddAction(actions,"Remind me tomorrow",()=>{
            SaveOptions(options with{Skip="",Snoozed=available!.Number.ToString(),RemindUtc=DateTime.UtcNow.AddDays(1)});
            dialog.Close();
        });
        var skip=AddAction(actions,"Skip this version",()=>{
            downloading?.Cancel();
            SaveOptions(options with{Skip=available!.Number.ToString()});
            dialog.Close();
        });
        CheckBox Option(string label,bool value){
            var box=new CheckBox{Content=label,IsChecked=value,Margin=new(4,4,4,5),Foreground=dialog.Foreground};
            body.Children.Add(box);return box;
        }
        var check=Option("Check GitHub at startup and every 12 hours",options.Check);
        var download=Option("Download updates in the background",options.Download && CanAutoInstall);
        var exit=Option("Install verified updates when I close the editor",options.OnExit && CanAutoInstall);
        void Changed(object sender,RoutedEventArgs e){
            bool auto=check.IsChecked==true;
            SaveOptions(options with{Check=auto,Download=download.IsChecked==true,OnExit=exit.IsChecked==true});
            if(!auto || !options.Download){
                if(!installWhenReady)downloading?.Cancel();
            }else if(available!=null && !options.Hidden(available.Number) && verifiedSetup==null)_=FetchUpdate();
        }
        check.Click+=Changed;download.Click+=Changed;exit.Click+=Changed;
        var footer=new WrapPanel{Margin=new(0,10,0,0)};
        body.Children.Add(footer);
        var retry=AddAction(footer,"Check again",()=>_=QueryUpdates());
        var close=AddAction(footer,"Close",dialog.Close);close.IsCancel=true;
        void Show(UIElement element,bool visible)=>element.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
        repaintUpdates=()=>{
            bool busy=downloading!=null;
            bool newer=NewRelease && !checking;
            bool canFetch=CanFetch;
            bool hidden=newer && options.Hidden(available!.Number);
            latest.Text=checking?"…":available==null?"—":"R"+available.Number;
            message.Text=checking?"Checking GitHub…":updateError!=""?updateError:
                busy?$"Downloading R{available!.Number} · {fraction:P0}":!newer?"You’re up to date.":
                hidden?"Notifications are paused for this version.":verifiedSetup!=null?
                options.OnExit?"Verified and scheduled for installation on exit.":"Update verified and ready to install.":
                "A new release is available.";
            bar.Value=fraction;Show(bar,busy);
            note.Text=!CanAutoInstall?"This copy uses manual updates. Extract the portable ZIP into a fresh folder or install the Windows edition for automatic updates.":
                newer && !canFetch?"This release has no signed update package. Check the release notes.":
                installWhenReady?"The editor will restart after verification. Choose Keep editing to postpone installation.":
                newer?"Update now verifies the download and restarts the editor. You’ll be prompted about unsaved changes.":
                "Only update requests go to GitHub. Your projects and media stay on this PC.";
            Show(now,newer && canFetch && !installWhenReady);
            Show(portable,newer && !CanAutoInstall && available!.Portable);
            Show(later,newer && !hidden);Show(skip,newer && !hidden);Show(stop,busy);
            retry.IsEnabled=!busy && !checking;
            close.Content=busy?"Keep editing":"Close";
            download.IsEnabled=CanAutoInstall && check.IsChecked==true;
            exit.IsEnabled=CanAutoInstall;
        };
        dialog.Closed+=(_,_)=>{installWhenReady=false;repaintUpdates=null;updateWindow=null;};
        repaintUpdates();
        if(!NewRelease && !testing)_=QueryUpdates();
        dialog.ShowDialog();
    }
}