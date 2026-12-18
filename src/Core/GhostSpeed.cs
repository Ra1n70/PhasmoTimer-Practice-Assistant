namespace PhasmoTimer;

// Interval = 1 / movement speed - 0.075 seconds.
// Formula cross-checked against the public Zero-Network metronome, independently implemented.
public sealed record FootstepEstimate(double MetresPerSecond, double Bpm, int Intervals, bool Stable);
public sealed class FootstepMeter
{
    readonly List<double> intervals = new();
    public double? LastTap { get; private set; }
    public int TapCount => LastTap.HasValue ? intervals.Count + 1 : 0;
    public void Reset() { intervals.Clear(); LastTap = null; }
    public bool Tap(double now)
    {
        if (!double.IsFinite(now) || now < 0) return false;
        if (LastTap is { } last)
        {
            double delta = now - last;
            if (delta < 0.10) return false; // Ignore duplicate/bounced presses without moving the time origin.
            double gap = intervals.Count >= 2 ? Math.Max(2.5, Median(intervals) * 2.5) : 6;
            if (delta > gap) intervals.Clear();
            else { intervals.Add(delta); if (intervals.Count > 8) intervals.RemoveAt(0); }
        }
        LastTap = now;
        return true;
    }
    static double Median(IEnumerable<double> values)
    {
        var a = values.OrderBy(x => x).ToArray();
        return (a[(a.Length - 1) / 2] + a[a.Length / 2]) / 2;
    }
    public FootstepEstimate? Estimate()
    {
        if (intervals.Count < 5) return null;
        double mean = intervals.Average();
        double deviation = Math.Sqrt(intervals.Average(x => (x - mean) * (x - mean)));
        return new(1 / (mean + 0.075), 60 / mean, intervals.Count, deviation / mean <= 0.15);
    }
}
public static class GhostSpeedMemory
{
    public const string UnityHash = "CD106E0F8A54C36EE741494EA2C557752890055220A825CE49B0FDF87D50C496";
    public const string Unity6Hash = "655A5322950387A3F394CA8D0FA0ED0350EE9AE9F8A9B9E6A501D192E1F8E0BD";
    public static bool Supported(GameBuild build, string unityHash)
    {
        string? expected = build.BuildId switch
        {
            "25777209" or "25811160" => UnityHash,
            "27241650" or "27442193" => Unity6Hash,
            _ => null
        };
        return expected != null && expected.Equals(unityHash, StringComparison.OrdinalIgnoreCase)
            && GameBuild.Find(build.Hash) == build;
    }
    public static System.Numerics.Vector3? ReadPosition(IReadMemory m,long ghost,GameBuild build) =>
        UnityPositionMemory.Read(m,m.Ptr(ghost+0xB0),build.TransformDataOffset);
    // Diagnostic only. A guest can leave this setting at the default; do not display it as measured speed.
    // Verified UnityPlayer get_speed RVA 0x6AF90 reads NavMeshAgent native cached pointer + 0x50.
    // This is the commanded movement speed, not displacement / time and not ghost identity.
    public static double? ReadSetting(IReadMemory m, long ghost)
    {
        long agent = m.Ptr(ghost + 0x40);
        if (agent == 0 || m.ClassName(agent) != "NavMeshAgent") return null;
        long native = m.Ptr(agent + 0x10);
        if (native == 0) return null;
        var bytes = m.Read(native + 0x50, 4);
        if (bytes == null) return null;
        float value = BitConverter.ToSingle(bytes, 0);
        return float.IsFinite(value) && value is >= 0.1f and <= 15f ? value : null;
    }
}

public enum SpeedBand { Slow, Normal, Fast }
public sealed record SpeedComparison(SpeedBand Band, double Normalized);
public static class SpeedReference
{
    public static SpeedComparison? Compare(double? metresPerSecond, int percent)
    {
        if(metresPerSecond is not {} speed || !double.IsFinite(speed) || speed<=0 ||
           !new[]{50,75,100,125,150}.Contains(percent))return null;
        // Match the two-decimal reference shown in the UI, avoiding native float boundary noise.
        double normalized=Math.Round(speed*100/percent,2,MidpointRounding.AwayFromZero);
        return new(normalized<1.6?SpeedBand.Slow:normalized>1.8?SpeedBand.Fast:SpeedBand.Normal,normalized);
    }
}
