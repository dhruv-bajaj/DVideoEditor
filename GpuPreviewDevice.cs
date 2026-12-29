using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Luma;

// DXGI and FFmpeg d3d11va/d3d12va use the same adapter ordinals. Do not
// implicitly select adapter zero when an explicit vendor is unavailable.
internal static class GpuPreviewDevice
{
    [DllImport("dxgi.dll",ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int CreateDXGIFactory1(in Guid id,out IntPtr factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int EnumAdapters1(IntPtr factory,uint ordinal,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetDesc1(IntPtr adapter,out AdapterDescription description);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct AdapterDescription {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint VendorId,DeviceId,SubsystemId,Revision;
        public nuint VideoMemory,SystemMemory,SharedMemory;
        public long Luid;
        public uint Flags;
    }
    internal sealed record Device(int Index,string Vendor,string Name);
    static readonly Lazy<List<Device>> devices=new(Find);
    internal static IReadOnlyList<Device> Devices=>devices.Value;
    static T Slot<T>(IntPtr instance,int index) where T:Delegate=>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance),index*IntPtr.Size));
    static List<Device> Find(){
        var result=new List<Device>();
        try{
            Guid id=new("770aae78-f26f-4dba-a829-253c83d1b387");
            if(CreateDXGIFactory1(id,out var factory)<0)return result;
            try{
                // IDXGIFactory1::EnumAdapters1 / IDXGIAdapter1::GetDesc1.
                var next=Slot<EnumAdapters1>(factory,12);
                for(uint i=0;next(factory,i,out var adapter)==0;i++){
                    try{
                        if(Slot<GetDesc1>(adapter,10)(adapter,out var desc)<0 || (desc.Flags&2)!=0)continue;
                        var vendor=desc.VendorId switch{0x10de=>"NVIDIA",0x1002=>"AMD",0x8086=>"Intel",_=>"Other"};
                        result.Add(new((int)i,vendor,desc.Name));
                    }finally{Marshal.Release(adapter);}
                }
            }finally{Marshal.Release(factory);}
        }catch(Exception e) when(e is DllNotFoundException or EntryPointNotFoundException or COMException){}
        return result;
    }
    internal sealed record Pipeline(Device? Adapter,int DirectX){
        internal bool Hardware=>Adapter!=null;
        internal string Description=>Adapter==null?"CPU":Adapter.Vendor+(DirectX==12?" D3D12 decode + scale":" D3D11 decode");
        internal string[] Input=>Adapter==null?[]:[
            "-init_hw_device",$"d3d{DirectX}va=preview:{Adapter.Index}",
            "-hwaccel",$"d3d{DirectX}va","-hwaccel_device","preview","-hwaccel_output_format",$"d3d{DirectX}"];
        internal string Filter(string dimensions){
            if(DirectX==12)return $"scale_d3d12={dimensions}:format=nv12,hwdownload,format=nv12";
            return (Hardware?"hwdownload,format=nv12,":"")+$"scale={dimensions}:flags=fast_bilinear";
        }
    }
    internal static IEnumerable<Pipeline> Candidates(string graphics,bool hardware){
        if(hardware && graphics!="CPU"){
            var chosen=Devices.FirstOrDefault(d=>graphics=="Auto" || graphics==d.Vendor);
            if(chosen!=null){
                yield return new(chosen,12);
                yield return new(chosen,11);
            }
        }
        yield return new(null,0);
    }
}
