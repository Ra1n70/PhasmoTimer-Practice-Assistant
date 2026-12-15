using System.Numerics;
namespace PhasmoTimer;

// Transform.get_position_Injected / world position: 0x110EF0 / 0x670D70 on the older player,
// 0xC4820 / 0x63F200 on Unity 6. The index follows the data pointer in both layouts.
public static class UnityPositionMemory
{
    static bool Valid(Vector3 p) => float.IsFinite(p.X) && float.IsFinite(p.Y) && float.IsFinite(p.Z) &&
        Math.Abs(p.X)<100000 && Math.Abs(p.Y)<100000 && Math.Abs(p.Z)<100000;
    static Vector3 Vector(byte[] b,int at) => new(BitConverter.ToSingle(b,at),BitConverter.ToSingle(b,at+4),BitConverter.ToSingle(b,at+8));
    public static Vector3? Read(IReadMemory m,long transform,int dataOffset)
    {
        if(m.ClassName(transform)!="Transform")return null;
        long native=m.Ptr(transform+0x10),data=m.Ptr(native+dataOffset);
        int? index=m.Int(native+dataOffset+8);
        if(native==0||data==0||index is null or <0 or >65535)return null;
        long matrices=m.Ptr(data+0x18),parents=m.Ptr(data+0x20);
        if(matrices==0||parents==0)return null;
        var element=m.Read(matrices+index.Value*48L,48);
        if(element==null)return null;
        var position=Vector(element,0);
        if(!Valid(position))return null;
        var seen=new HashSet<int>{index.Value};
        int current=index.Value;
        for(int depth=0;depth<64;depth++)
        {
            int? parent=m.Int(parents+current*4L);
            if(parent is null)return null;
            if(parent==-1)
            {
                // Reallocation/scene changes must not produce a position assembled from two hierarchies.
                return m.Ptr(native+dataOffset)==data && m.Int(native+dataOffset+8)==index &&
                    m.Ptr(data+0x18)==matrices && m.Ptr(data+0x20)==parents ? position : null;
            }
            if(parent is <0 or >65535 || !seen.Add(parent.Value))return null;
            element=m.Read(matrices+parent.Value*48L,48);
            if(element==null)return null;
            var translation=Vector(element,0);var scale=Vector(element,32);
            var rotation=new Quaternion(BitConverter.ToSingle(element,16),BitConverter.ToSingle(element,20),
                BitConverter.ToSingle(element,24),BitConverter.ToSingle(element,28));
            float rotationNorm=rotation.LengthSquared();
            if(!Valid(translation)||!Valid(scale)||!float.IsFinite(rotationNorm)||rotationNorm<0.9f||rotationNorm>1.1f)return null;
            position=translation+Vector3.Transform(position*scale,rotation);
            if(!Valid(position))return null;
            current=parent.Value;
        }
        return null;
    }
}

public sealed class MotionSpeedMeter
{
    readonly List<(double Time,Vector3 Position)> points=new();
    long identity;
    public void Reset(){points.Clear();identity=0;}
    public double? Observe(long ghost,Vector3? position,double now)
    {
        if(ghost==0||position is not {} p||!double.IsFinite(now) ||
           !float.IsFinite(p.X)||!float.IsFinite(p.Y)||!float.IsFinite(p.Z)){Reset();return null;}
        if(identity!=ghost){Reset();identity=ghost;}
        if(points.Count>0)
        {
            var previous=points[^1];double dt=now-previous.Time;
            if(dt<=0)return null;
            double distance=Vector3.Distance(previous.Position,p);
            // A long gap or implausible jump begins a new baseline, not a huge speed.
            if(dt>0.25||distance>15*dt+0.15){points.Clear();}
        }
        points.Add((now,p));
        while(points.Count>2&&points[1].Time<=now-1.0)points.RemoveAt(0);
        double duration=now-points[0].Time;
        if(duration<0.8||points.Count<5)return null;
        double travelled=0;
        for(int i=1;i<points.Count;i++)travelled+=Vector3.Distance(points[i-1].Position,points[i].Position);
        double speed=travelled/duration;
        if(!double.IsFinite(speed)||speed>15)return null;
        return speed<0.05?0:speed;
    }
}
