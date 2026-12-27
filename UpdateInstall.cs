using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Luma;
public partial class Editor
{
    static readonly HttpClient assetClient=new(new HttpClientHandler{UseCookies=false,MaxAutomaticRedirections=5}){
        Timeout=TimeSpan.FromSeconds(45)
    };
    static string UpdateHelper=>Path.Combine(AppContext.BaseDirectory,"DVideoEditor.Update.exe");
    bool CanAutoInstall{
        get{
            try{
                return !testing && File.Exists(UpdateHelper) &&
                    Registry.GetValue(@"HKEY_CURRENT_USER\Software\DVideoEditor","InstallDir",null) is string installed &&
                    string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installed)),
                        Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),StringComparison.OrdinalIgnoreCase);
            }catch(Exception){return false;}
        }
    }

    // Use version-specific URLs. Never execute an arbitrary URL from the release feed.
    static async Task FetchAsset(string tag,string name,Stream output,long limit,IProgress<double>? progress,CancellationToken token){
        var uri=new Uri($"https://github.com/dhruv-bajaj/DVideoEditor/releases/download/{tag}/{name}");
        using var response=await assetClient.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,token);
        response.EnsureSuccessStatusCode();
        if(response.Content.Headers.ContentLength>limit)throw new InvalidDataException("Unexpected update size.");
        await using var input=await response.Content.ReadAsStreamAsync(token);
        byte[] buffer=new byte[131072];
        long total=0,reported=0;
        using var stall=CancellationTokenSource.CreateLinkedTokenSource(token);
        while(true){
            stall.CancelAfter(TimeSpan.FromSeconds(60));
            int count=await input.ReadAsync(buffer,stall.Token);
            if(count==0)break;
            total+=count;
            if(total>limit)throw new InvalidDataException("Unexpected update size.");
            await output.WriteAsync(buffer.AsMemory(0,count),token);
            if(total-reported>512*1024){progress?.Report(.99*total/limit);reported=total;}
        }
    }

    static async Task<string> DownloadUpdateAsync(Version version,IProgress<double> progress,CancellationToken token){
        if(version<=InstalledRelease)throw new InvalidOperationException("This update is already installed.");
        string folder=UpdateTrust.Folder(version);
        string setup=Path.Combine(folder,UpdateTrust.SetupName);
        string temp=Path.Combine(folder,Guid.NewGuid()+".part");
        string manifest=Path.Combine(folder,"update.json");
        Directory.CreateDirectory(folder);
        try{
            using var bytes=new MemoryStream();
            await FetchAsset(UpdateTrust.Tag(version),"update.json",bytes,UpdateTrust.MaxManifest,null,token);
            var raw=bytes.ToArray();
            var trust=UpdateTrust.Read(raw,version);
            bool Valid(string path){
                using var file=File.OpenRead(path);
                return trust.Matches(file);
            }
            if(!File.Exists(setup) || !await Task.Run(()=>Valid(setup),token)){
                await using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,131072,true))
                    await FetchAsset(UpdateTrust.Tag(version),UpdateTrust.SetupName,file,trust.Size,progress,token);
                if(!await Task.Run(()=>Valid(temp),token))throw new InvalidDataException("The download did not match the signed update.");
                token.ThrowIfCancellationRequested();
                File.WriteAllText(temp+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
                File.Move(temp,setup,true);
            }
            await File.WriteAllBytesAsync(temp,raw,token);
            File.Move(temp,manifest,true);
            progress.Report(1);
            return setup;
        }finally{
            try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    (Version Version,bool Restart)? pendingInstall;
    bool InstallUpdate(Version version,string path,bool onExit){
        if(string.IsNullOrEmpty(path)){pendingInstall=null;return true;}
        if(!CanAutoInstall || version<=InstalledRelease || !File.Exists(path) ||
            !string.Equals(path,Path.Combine(UpdateTrust.Folder(version),UpdateTrust.SetupName),StringComparison.OrdinalIgnoreCase))
            return false;
        if(onExit){pendingInstall=(version,false);return true;}
        if(!Workspace.IsEnabled || exporting!=null || importing!=null || recordingVoice){
            MessageBox.Show("Finish recording, importing or exporting before updating.","DVideoEditor");
            return false;
        }
        pendingInstall=(version,true);
        Dispatcher.InvokeAsync(()=>{
            if(pendingInstall is not {Restart:true} || !IsLoaded)return;
            if(!Workspace.IsEnabled || exporting!=null || importing!=null || recordingVoice){
                pendingInstall=null;Status.Text="Update postponed until the editor is idle. Choose Update now to retry.";return;
            }
            Pause();
            Close();
        },DispatcherPriority.Background);
        return true;
    }

    // Called only after the user has accepted any save prompt, immediately before close.
    bool StartPendingInstall(){
        if(pendingInstall is not {} update)return true;
        pendingInstall=null;
        try{
            if(!CanAutoInstall || recordingVoice || exporting!=null || importing!=null)
                throw new InvalidOperationException("Finish active tasks and try again.");
            var folder=UpdateTrust.Folder(update.Version);
            var runner=Path.Combine(folder,"DVideoEditor.Update.exe");
            File.Copy(UpdateHelper,runner,true);
            var info=new ProcessStartInfo(runner){UseShellExecute=false,WorkingDirectory=folder};
            info.ArgumentList.Add(Environment.ProcessId.ToString());
            info.ArgumentList.Add(update.Version.ToString(2));
            info.ArgumentList.Add(update.Restart?"restart":"exit");
            info.ArgumentList.Add(projectPath??"");
            using var process=Process.Start(info)??throw new IOException("Windows could not start the updater.");
            return true;
        }catch(Exception ex){
            MessageBox.Show(this,ex.Message,"Could not start the update");
            return !update.Restart;
        }
    }
}
