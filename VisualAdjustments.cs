using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace Luma;

public sealed record VisualAdjustments(double Brightness=0,double Contrast=0,double Saturation=0,double Warmth=0,double Tint=0,double Sepia=0,double Blur=0)
{
    internal bool Valid=>Brightness is >=-100 and <=100 && Contrast is >=-100 and <=100 &&
        Saturation is >=-100 and <=100 && Warmth is >=-100 and <=100 && Tint is >=-100 and <=100 &&
        Sepia is >=0 and <=100 && Blur is >=0 and <=60;
    // Each row is a dot product against RGB. Work in the same encoded color space in both paths.
    Point3D Row(int i){
        double s=Saturation/100,k=Sepia/100;
        var gray=new Vector3D(.299,.587,.114);
        var primary=i switch{0=>new Vector3D(1,0,0),1=>new Vector3D(0,1,0),_=>new Vector3D(0,0,1)};
        var brown=i switch{0=>new Vector3D(.393,.769,.189),1=>new Vector3D(.349,.686,.168),_=>new Vector3D(.272,.534,.131)};
        var rgb=primary*(1+s)-gray*s;
        var sep=brown*(1+s)-gray*(s*(brown.X+brown.Y+brown.Z));
        return (Point3D)(rgb*(1-k)+sep*k);
    }
    Point3D Offsets(){
        double level=Brightness/100-Contrast/200;
        return new(level+Warmth/350,level-Tint/350,level-Warmth/350);
    }
    internal void Apply(FrameworkElement source,FrameworkElement container){
        if(this with{Blur=0}!=new VisualAdjustments())source.Effect=new GradeEffect(Row(0),Row(1),Row(2),Offsets(),1+Contrast/100);
        if(Blur>0)container.Effect=new BlurEffect{Radius=Blur,RenderingBias=RenderingBias.Quality};
    }
    internal string Filter(double scale){
        static string N(double x)=>x.ToString("0.########",CultureInfo.InvariantCulture);
        string Coefficients(Point3D row,string key)=>$"{key}r={N(row.X)}:{key}g={N(row.Y)}:{key}b={N(row.Z)}";
        var matrix=Saturation==0 && Sepia==0?"":",colorchannelmixer="+Coefficients(Row(0),"r")+":"+Coefficients(Row(1),"g")+":"+Coefficients(Row(2),"b");
        string Gain(double offset)=>$"'val*{N(1+Contrast/100)}+({N(offset*255)})'";
        var o=Offsets();
        var lut=Brightness==0 && Contrast==0 && Warmth==0 && Tint==0?"":$",lutrgb=r={Gain(o.X)}:g={Gain(o.Y)}:b={Gain(o.Z)}";
        var blur=Blur==0?"":$",format=gbrap,gblur=sigma={N(Math.Max(.1,Blur*scale/3))}:steps=2,format=rgba";
        return matrix+lut+blur;
    }
}

// Windows ships the Direct3D compiler. Compile this fixed shader once, with no SDK needed at install time.
sealed class GradeEffect:ShaderEffect
{
    static readonly DependencyProperty Input=RegisterPixelShaderSamplerProperty("Input",typeof(GradeEffect),0);
    static DependencyProperty Constant(string name,int slot)=>DependencyProperty.Register(name,typeof(Point3D),typeof(GradeEffect),
        new UIPropertyMetadata(new Point3D(),PixelShaderConstantCallback(slot)));
    static readonly DependencyProperty Red=Constant("Red",0),Green=Constant("Green",1),Blue=Constant("Blue",2),Offset=Constant("Offset",3),Gain=Constant("Gain",4);
    static readonly Lazy<PixelShader> Shader=new(Compile);
    public GradeEffect(Point3D r,Point3D g,Point3D b,Point3D offset,double gain){
        PixelShader=Shader.Value;
        UpdateShaderValue(Input);
        SetValue(Red,r);SetValue(Green,g);SetValue(Blue,b);SetValue(Offset,offset);SetValue(Gain,new Point3D(gain,0,0));
        foreach(var dp in new[]{Red,Green,Blue,Offset,Gain})UpdateShaderValue(dp);
    }
    [ComImport,Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Blob{
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] nuint GetBufferSize();
    }
    [DllImport("d3dcompiler_47.dll",CharSet=CharSet.Ansi,ExactSpelling=true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int D3DCompile(string src,nuint length,IntPtr file,IntPtr macros,IntPtr include,string entry,string target,uint flags,uint flags2,out Blob code,IntPtr errors);
    static PixelShader Compile(){
        const string src=@"sampler2D image : register(s0);
            float3 r:register(c0),g:register(c1),b:register(c2),offset:register(c3),gain:register(c4);
            float4 main(float2 uv:TEXCOORD0):COLOR0 {
                float4 p=tex2D(image,uv);
                float3 v=float3(dot(r,p.rgb),dot(g,p.rgb),dot(b,p.rgb));
                v=clamp(v,0,p.a)*gain.x+offset*p.a;
                return float4(clamp(v,0,p.a),p.a);
            }";
        Marshal.ThrowExceptionForHR(D3DCompile(src,(nuint)src.Length,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,"main","ps_2_0",0,0,out var blob,IntPtr.Zero));
        try{
            var bytes=new byte[(int)blob.GetBufferSize()];
            Marshal.Copy(blob.GetBufferPointer(),bytes,0,bytes.Length);
            var shader=new PixelShader();
            using var stream=new MemoryStream(bytes);
            shader.SetStreamSource(stream);shader.Freeze();return shader;
        }finally{Marshal.ReleaseComObject(blob);}
    }
}
