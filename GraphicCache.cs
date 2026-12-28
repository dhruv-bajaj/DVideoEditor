using System.Collections.Generic;
namespace Luma;

static partial class Engine
{
    // Keep only compressed graphics in memory. The cache never stores source footage.
    readonly record struct GraphicKey(string Kind,ArtSpec? Art,double W,double H,int ProjectW,int ProjectH,int OutputW,int OutputH,int Fonts);
    static readonly Dictionary<GraphicKey,byte[]> graphics=new();
    static readonly Queue<GraphicKey> order=new();
    static int graphicBytes;
    const int GraphicLimit=32*1024*1024;
    static bool TryGraphic(GraphicKey key,out byte[] data){
        lock(graphics)return graphics.TryGetValue(key,out data!);
    }
    static void RememberGraphic(GraphicKey key,byte[] data){
        if(data.Length>GraphicLimit)return;
        lock(graphics){
            if(graphics.ContainsKey(key))return;
            while(graphics.Count>=256 || graphicBytes+data.Length>GraphicLimit){
                var oldest=order.Dequeue();
                graphicBytes-=graphics[oldest].Length;
                graphics.Remove(oldest);
            }
            order.Enqueue(key);
            graphicBytes+=data.Length;
            graphics[key]=data;
        }
    }
}
