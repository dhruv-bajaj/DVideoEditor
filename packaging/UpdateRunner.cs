// Build with the Windows .NET Framework compiler so Setup can replace the editor's .NET runtime.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Luma {
    internal static class UpdateRunner {
        static void Verify(string folder,Version version,Stream file){
            string metadata=Path.Combine(folder,"update.json");
            if(new FileInfo(metadata).Length>UpdateTrust.MaxManifest ||
               !UpdateTrust.Read(File.ReadAllBytes(metadata),version).Matches(file))
                throw new InvalidDataException("The update is incomplete or has changed.");
        }
        [STAThread]
        static int Main(string[] args){
            bool test=args.Length==3 && args[0]=="--verify";
            try{
                if(!test && args.Length!=4)return 2;
                Version version=new Version(args[1]);
                if(version.Build!=-1 || version.Major<1)return 2;
                string folder=test?args[2]:UpdateTrust.Folder(version);
                string setup=Path.Combine(folder,UpdateTrust.SetupName);
                using(var file=File.Open(setup,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    Verify(folder,version,file);
                    if(test)return 0;
                    string appDir=(string)Registry.GetValue(@"HKEY_CURRENT_USER\Software\DVideoEditor","InstallDir",null);
                    string editor=Path.Combine(appDir,"DVideoEditor.exe");
                    if(!File.Exists(editor) || new Version(FileVersionInfo.GetVersionInfo(editor).FileVersion.Trim())>=version)
                        throw new InvalidOperationException("No older installed copy was found.");
                    try{
                        using(var parent=Process.GetProcessById(int.Parse(args[0]))){
                            if(!parent.WaitForExit(60000))throw new TimeoutException("The editor is still open.");
                        }
                    }catch(ArgumentException){ /* Already closed. */ }
                    foreach(var other in Process.GetProcessesByName("DVideoEditor")){
                        using(other)if(!other.HasExited)throw new InvalidOperationException("Close all editor windows and retry.");
                    }
                    var start=new ProcessStartInfo(setup,"/SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /DIR=\""+appDir+"\""){
                        UseShellExecute=true,WorkingDirectory=folder
                    };
                    using(var process=Process.Start(start)){
                        if(process==null)throw new IOException("Windows did not start Setup.");
                        process.WaitForExit();
                        if(process.ExitCode!=0)throw new IOException("Setup returned code "+process.ExitCode+".");
                    }
                    var actual=new Version(FileVersionInfo.GetVersionInfo(editor).FileVersion.Trim());
                    if(actual.Major!=version.Major || actual.Minor!=version.Minor)
                        throw new IOException("Setup did not install the requested version.");
                    if(args[2]=="restart"){
                        string project=args[3];
                        string param=File.Exists(project) && project.EndsWith(".dvideo",StringComparison.OrdinalIgnoreCase)
                            && !project.Contains("\"")?"\""+project+"\"":"";
                        Process.Start(new ProcessStartInfo(editor,param){WorkingDirectory=appDir,UseShellExecute=true});
                    }
                }
                try{File.Delete(setup);}catch(IOException){}catch(UnauthorizedAccessException){}
                return 0;
            }catch(Exception ex){
                if(!test)MessageBox.Show(ex.Message+"\n\nReopen DVideoEditor and retry, or use the Windows installer from GitHub Releases. Your project files were not changed by Setup.",
                    "DVideoEditor update failed",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}
