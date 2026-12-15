using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace PhasmoTimer;
public interface IReadMemory { byte[]? Read(long address,int count); }
public sealed class ProcessMemory : IReadMemory, IDisposable
{
    [DllImport("kernel32.dll",SetLastError=true)] static extern SafeProcessHandle OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool ReadProcessMemory(SafeProcessHandle handle,IntPtr address,byte[] buffer,UIntPtr size,out UIntPtr read);
    readonly SafeProcessHandle handle;
    public ProcessMemory(int pid)
    {
        handle=OpenProcess(0x1010,false,pid); // QueryLimitedInformation + VM_READ; never request write/operation access.
        if(handle.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    public byte[]? Read(long address,int count)
    {
        if(address<0x10000||count<=0||count>1048576)return null;
        var b=new byte[count];
        return ReadProcessMemory(handle,new IntPtr(address),b,(UIntPtr)count,out var read)&&read.ToUInt64()==(ulong)count?b:null;
    }
    public void Dispose()=>handle.Dispose();
}
public static class MemoryLayout
{
    public static long Ptr(this IReadMemory m,long address){var b=m.Read(address,8);return b==null?0:BitConverter.ToInt64(b,0);}
    public static int? Int(this IReadMemory m,long address){var b=m.Read(address,4);return b==null?null:BitConverter.ToInt32(b,0);}
    public static bool? Flag(this IReadMemory m,long address){var b=m.Read(address,1);return b==null?null:b[0]!=0;}
    // Hunting RPC (Build 25327237 RVA 0x205D020; Build 25777209 RVA 0x2172F10; Build 25811160 RVA 0x2022400; Build 27241650 RVA 0x12E2920) stores its bool argument at GhostAI+0xF3 on every client.
    // GhostAI+0x30 is the owner-only AI state and does not track hunts on a guest.
    public static bool? HuntActive(this IReadMemory m,long ghost)
    {
        var value=m.Read(ghost+0xF3,1);
        return value is null ? null : value[0]==0 ? false : value[0]==1 ? true : null;
    }
    public static string Ascii(this IReadMemory m,long address)
    {
        var b=m.Read(address,96);if(b==null)return "";
        int end=System.Array.IndexOf(b,(byte)0);return Encoding.ASCII.GetString(b,0,end<0?b.Length:end);
    }
    public static string ClassName(this IReadMemory m,long obj)=>m.Ascii(m.Ptr(m.Ptr(obj)+0x10));
    public static long[] Array(this IReadMemory m,long array,int maximum=4096)
    {
        if(array==0)return System.Array.Empty<long>();long count=m.Ptr(array+0x18);
        if(count<0||count>maximum)return System.Array.Empty<long>();if(count==0)return System.Array.Empty<long>();
        var b=m.Read(array+0x20,checked((int)count*8));if(b==null)return System.Array.Empty<long>();
        return Enumerable.Range(0,(int)count).Select(i=>BitConverter.ToInt64(b,i*8)).Where(p=>p>=0x10000).ToArray();
    }
    public static long[] List(this IReadMemory m,long list,int maximum=4096)
    {
        if(list==0)return System.Array.Empty<long>();int? n=m.Int(list+0x18);if(n is null or <0||n>maximum)return System.Array.Empty<long>();
        var arr=m.Ptr(list+0x10);long capacity=m.Ptr(arr+0x18);
        if(n>capacity||n==0)return System.Array.Empty<long>();var b=m.Read(arr+0x20,n.Value*8);if(b==null)return System.Array.Empty<long>();
        return Enumerable.Range(0,n.Value).Select(i=>BitConverter.ToInt64(b,i*8)).Where(p=>p>=0x10000).ToArray();
    }
    public static long StaticFields(this IReadMemory m,long module,long typeRva,string expected)
    {
        long klass=m.Ptr(module+typeRva);
        if(klass==0||m.Ascii(m.Ptr(klass+0x10))!=expected)return 0;
        return m.Ptr(klass+0xB8);
    }
    public static long[] PhotonViews(this IReadMemory m,long staticFields)
    {
        long dictionary=m.Ptr(staticFields+0xB0), nodes=m.Ptr(dictionary+0x28);
        if(nodes==0)return System.Array.Empty<long>();
        long arrayClass=m.Ptr(nodes),nodeClass=m.Ptr(arrayClass+0x40);
        int? objectSize=m.Int(nodeClass+0xF8); int? stride=objectSize is null ? null : objectSize-16; long count=m.Ptr(nodes+0x18);
        if(stride is null or <16 or >64||count<0||count>16384)return System.Array.Empty<long>();
        // Discover the concrete value-type field layout; generic Node<int,PhotonView> is not assumed to match Node<object,object>.
        long fields=m.Ptr(nodeClass+0x80);var offsets=new Dictionary<string,int>();
        for(int i=0;i<5;i++)
        {
            long field=fields+i*32;string name=m.Ascii(m.Ptr(field));int? offset=m.Int(field+24);
            if(offset is not null)offsets[name]=offset.Value;
        }
        if(!offsets.TryGetValue("Used",out int used)||!offsets.TryGetValue("Val",out int value))return System.Array.Empty<long>();
        int valueOffset=value-used;if(valueOffset<0||valueOffset+8>stride)return System.Array.Empty<long>();
        var bytes=m.Read(nodes+0x20,checked((int)count*stride.Value));if(bytes==null)return System.Array.Empty<long>();
        var views=new List<long>();
        for(int i=0;i<count;i++){int at=i*stride.Value;if(bytes[at]==0)continue;long view=BitConverter.ToInt64(bytes,at+valueOffset);if(view>=0x10000)views.Add(view);}
        return views.ToArray();
    }
}
public sealed class ObservationTracker
{
    readonly Dictionary<long,bool> lit=new();
    readonly Dictionary<long,int> crucifixUses=new();
    bool? hunt;
    public IEnumerable<string> Incense(long pointer,bool current)
    {
        if(lit.TryGetValue(pointer,out bool old)&&!old&&current)yield return "incense";
        lit[pointer]=current;
    }
    public IEnumerable<string> Crucifix(long pointer,int remaining)
    {
        if(crucifixUses.TryGetValue(pointer,out int old)&&remaining<old)yield return "crucifix";
        crucifixUses[pointer]=remaining;
    }
    public string? Hunt(bool? active)
    {
        if(active is null)return null;
        bool? previous=hunt;hunt=active;
        if(previous is null)return active.Value?"hunt_observed":null;
        if(!previous.Value&&active.Value)return "hunt_start";
        if(previous.Value&&!active.Value)return "hunt_end";
        return null;
    }
    public void Reset(){lit.Clear();crucifixUses.Clear();hunt=null;}
}
