namespace PhasmoTimer;

public enum TimerKind { Incense, Hunt, Crucifix }
public sealed class TimerState
{
    public bool Active { get; internal set; }
    public bool Hunting { get; internal set; }
    public double Started { get; internal set; }
    public double LastHuntDuration { get; internal set; }
    public string Source { get; internal set; } = "等待事件";
    public double Elapsed(double now) => Active ? Math.Max(0, now - Started) : 0;
}

// Keep ignition timestamps, deriving elapsed time from the caller's monotonic clock.
public sealed record IncenseRecord(long Id, double Started, DateTimeOffset IgnitedUtc, string Source)
{
    public double Elapsed(double now) => Math.Max(0, now - Started);
}
public sealed record IncenseInterval(long Id, DateTimeOffset IgnitedUtc, double Seconds);
public sealed record AttemptIntervals(TimerKind Kind, double Started, double? SinceHuntEnd,
    double? SinceCrucifixUse, IReadOnlyList<IncenseInterval> Incense);

// Frozen per-hunt observations, independent of crucifix attempts and the live incense list.
public sealed record HuntTimingRecord(double Started, DateTimeOffset StartedUtc, string Source,
    double? SinceHuntEnd, IncenseInterval? Incense);

public sealed class TimerEngine
{
    public const double IncenseRetentionSeconds = 180;
    readonly Dictionary<TimerKind, TimerState> states = Enum.GetValues<TimerKind>().ToDictionary(k => k, _ => new TimerState());
    readonly Dictionary<TimerKind, string> lastAuto = new();
    readonly List<IncenseRecord> incense = new();
    readonly IReadOnlyList<IncenseRecord> incenseView;
    readonly List<IncenseRecord> ignitionHistory = new();
    readonly List<HuntTimingRecord> huntHistory = new();
    readonly IReadOnlyList<HuntTimingRecord> huntHistoryView;
    long incenseSequence;
    public TimerEngine()
    {
        incenseView = incense.AsReadOnly();
        huntHistoryView = huntHistory.AsReadOnly();
    }
    public IReadOnlyList<HuntTimingRecord> HuntHistory => huntHistoryView;
    public IncenseRecord? LatestIgnition => ignitionHistory.LastOrDefault();
    public TimerState this[TimerKind kind] => states[kind];
    public IReadOnlyList<IncenseRecord> IncenseRecords => incenseView;
    public AttemptIntervals? LastAttempt { get; private set; }
    public bool AutomaticEnabled { get; set; } = true;
    public void Start(TimerKind kind, double now, string source = "手动", DateTimeOffset? ignitedUtc = null, bool baseline = false)
    {
        PruneIncense(now);
        if (kind is TimerKind.Hunt or TimerKind.Crucifix)
            LastAttempt = baseline ? null : CaptureIntervals(kind, now);
        if (kind == TimerKind.Incense)
        {
            var record = new IncenseRecord(++incenseSequence, now, (ignitedUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(), source);
            incense.Add(record); ignitionHistory.Add(record);
        }
        if (kind == TimerKind.Hunt && !baseline)
        {
            huntHistory.Add(new HuntTimingRecord(now, (ignitedUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(),
                source, LastAttempt!.SinceHuntEnd, IgnitionBefore(now)));
            if (huntHistory.Count > 5) huntHistory.RemoveAt(0);
        }
        var s = states[kind]; s.Active = true; s.Started = now; s.Source = source;
        if (kind == TimerKind.Hunt) { s.Hunting = true; s.LastHuntDuration = 0; }
    }
    AttemptIntervals CaptureIntervals(TimerKind kind, double now)
    {
        var hunt = states[TimerKind.Hunt]; var crucifix = states[TimerKind.Crucifix];
        return new(kind, now, hunt.Active && !hunt.Hunting && now >= hunt.Started ? now - hunt.Started : null,
            crucifix.Active && now >= crucifix.Started ? now - crucifix.Started : null,
            Array.AsReadOnly(incense.Where(r => r.Started <= now).Select(r => new IncenseInterval(r.Id, r.IgnitedUtc, r.Elapsed(now))).ToArray()));
    }
    IncenseInterval? IgnitionBefore(double now)
    {
        var record = ignitionHistory.LastOrDefault(r => r.Started <= now);
        return record == null ? null : new IncenseInterval(record.Id, record.IgnitedUtc, record.Elapsed(now));
    }
    public IReadOnlyList<IncenseRecord> PruneIncense(double now)
    {
        var expired = incense.Where(r => r.Elapsed(now) >= IncenseRetentionSeconds).ToArray();
        if (expired.Length > 0)
        {
            incense.RemoveAll(r => r.Elapsed(now) >= IncenseRetentionSeconds);
            RefreshIncense();
        }
        return expired;
    }
    void RefreshIncense()
    {
        var s = states[TimerKind.Incense]; var latest = incense.LastOrDefault();
        s.Active = latest != null; s.Started = latest?.Started ?? 0; s.Source = latest?.Source ?? "等待点燃";
    }
    public bool CancelIncense(long id)
    {
        if (ignitionHistory.RemoveAll(r => r.Id == id) == 0) return false;
        incense.RemoveAll(r => r.Id == id);
        RefreshIncense();
        for (int i = 0; i < huntHistory.Count; i++)
            if (huntHistory[i].Incense?.Id == id)
                huntHistory[i] = huntHistory[i] with { Incense = IgnitionBefore(huntHistory[i].Started) };
        if (LastAttempt != null)
            LastAttempt = LastAttempt with { Incense = Array.AsReadOnly(LastAttempt.Incense.Where(r => r.Id != id).ToArray()) };
        return true;
    }
    public void EndHunt(double now, string source = "手动")
    {
        var s = states[TimerKind.Hunt];
        if (s.Active && s.Hunting) s.LastHuntDuration = s.Elapsed(now);
        s.Active = true; s.Hunting = false; s.Started = now; s.Source = source;
    }
    public void ToggleHunt(double now)
    {
        if (states[TimerKind.Hunt].Active && states[TimerKind.Hunt].Hunting) EndHunt(now); else Start(TimerKind.Hunt, now);
    }
    public void Cancel(TimerKind kind)
    {
        if (kind == TimerKind.Incense)
        {
            if (LatestIgnition is { } latest) CancelIncense(latest.Id);
            return;
        }
        if (kind == TimerKind.Hunt) huntHistory.Clear();
        var s = states[kind]; s.Active = false; s.Hunting = false; s.LastHuntDuration = 0; s.Source = "已取消";
        // Preserve event identities so reconnect snapshots cannot revive cancelled timers.
        if (LastAttempt != null)
            LastAttempt = LastAttempt.Kind == kind ? null : kind == TimerKind.Hunt
                ? LastAttempt with { SinceHuntEnd = null } : LastAttempt with { SinceCrucifixUse = null };
    }
    public void Reset()
    {
        incense.Clear(); ignitionHistory.Clear(); huntHistory.Clear(); RefreshIncense();
        foreach (var kind in states.Keys.Where(k => k != TimerKind.Incense)) Cancel(kind);
        LastAttempt = null;
    }
    public bool ApplyAutomatic(TimerKind kind, string eventId, bool hunting, double started, double now,
        bool baseline = false, DateTimeOffset? ignitedUtc = null)
    {
        if (lastAuto.GetValueOrDefault(kind) == eventId) return false;
        lastAuto[kind] = eventId;
        if (!AutomaticEnabled) return false;
        if (kind == TimerKind.Hunt && !hunting)
        {
            if (baseline && !states[kind].Active) return false;
            EndHunt(started, "自动");
        }
        else
        {
            if (kind == TimerKind.Incense && now - started >= IncenseRetentionSeconds) return false;
            Start(kind, started, baseline ? "自动 · 接入后" : "自动", ignitedUtc, baseline);
            PruneIncense(now);
        }
        return true;
    }
}
public sealed class BridgeEvent
{
    public string Session { get; set; } = "";
    public long Sequence { get; set; }
    public string Kind { get; set; } = "";
    public long UtcTicks { get; set; }
    public string Role { get; set; } = "未知";
    public string Detail { get; set; } = "";
    public string AutomaticError { get; set; } = "";
    public bool IncenseReady { get; set; }
    public bool HuntReady { get; set; }
    public bool CrucifixReady { get; set; }
    public double? GhostSpeed { get; set; }
    public string SpeedDetail { get; set; } = "";
    public bool Baseline { get; set; }
    public double PreviousHuntSeconds { get; set; }
    public int? TrainingGhostId { get; set; }
    public bool SinglePlayer { get; set; }
    public bool InInvestigation { get; set; }
}
