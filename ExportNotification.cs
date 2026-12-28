using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Luma;
public partial class Editor
{
    // A temporary taskbar icon works for the portable build as well as Setup.
    // No registry changes, tray process or permanent notification subscription.
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct NotificationIcon {
        public uint Size;
        public IntPtr Window;
        public uint Id,Flags,Callback;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)]public string Tip;
        public uint State,StateMask;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=256)]public string Message;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=64)]public string Title;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll",EntryPoint="Shell_NotifyIconW",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool ShellNotify(uint action,ref NotificationIcon icon);
    [DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern IntPtr GetWindowIcon(IntPtr window,uint message,IntPtr kind,IntPtr dpi);
    DispatcherTimer? notificationTimeout;
    NotificationIcon exportIcon;
    void ClearExportNotice(object? sender,EventArgs args){
        notificationTimeout?.Stop();
        Closed-=ClearExportNotice;
        if(exportIcon.Window!=IntPtr.Zero)ShellNotify(2,ref exportIcon); // NIM_DELETE
        exportIcon=default;
    }
    void NotifyExport(ExportJob job){
        try{
            ClearExportNotice(null,EventArgs.Empty);
            var hwnd=new WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero)return;
            exportIcon=new NotificationIcon{
                Size=(uint)Marshal.SizeOf<NotificationIcon>(),Window=hwnd,Id=106,
                Icon=GetWindowIcon(hwnd,0x7F,IntPtr.Zero,IntPtr.Zero), // WM_GETICON, ICON_SMALL (borrowed)
                Flags=0x02|0x04|0x10, // NIF_ICON | NIF_TIP | NIF_INFO
                Tip="DVideoEditor",Title=job.State=="Complete"?"DVideoEditor · Export complete":"DVideoEditor · Export failed",
                Message=Path.GetFileName(job.Path),InfoFlags=(job.State=="Complete"?1u:3u)|0x80u // Respect quiet time.
            };
            if(!ShellNotify(0,ref exportIcon)){exportIcon=default;return;}
            Closed+=ClearExportNotice;
            notificationTimeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(35)};
            notificationTimeout.Tick+=ClearExportNotice;
            notificationTimeout.Start();
        }catch(ExternalException){
            // The export is already complete. History retains its result even if Explorer is unavailable.
        }
    }
}
