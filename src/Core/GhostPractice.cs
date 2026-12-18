namespace PhasmoTimer;

public static class GhostPracticeMemory
{
    // Build 25811160 metadata: GhostController/GhostInfo embed the same ghost state at +0x28.
    // AttemptGhostTypeStateChange RVA 0x22AEFD0 checks +0x28 for Mimic (20), not +0x2C.
    // On a host +0x28 is original and +0x2C is imitated. Guest SyncValuesNetworked
    // RVA 0x206C500 writes the transmitted current kind into both GhostInfo slots.
    // Guest answers are therefore labelled as reference, never asserted as original Mimic identity.
    // Build 27241650 retains the same layout (state change 0x1C1A9D0, sync 0x1536990).
    // Build 27442193 also retains it (state change 0x1C0EE20, sync 0x15025C0).
    static readonly string?[] names = {
        "魂魄 Spirit", "魅影 Wraith", "幻影 Phantom", "捣蛋鬼 Poltergeist", "女妖 Banshee",
        "巨灵 Jinn", "梦魇 Mare", "亡魂 Revenant", "暗影 Shade", "恶魔 Demon",
        "幽灵 Yurei", "赤鬼 Oni", "妖怪 Yokai", "寒魔 Hantu", "御灵 Goryo",
        "鬼婴 Myling", "怨灵 Onryo", "孪魂 The Twins", "雷魂 Raiju", "幻妖 Obake",
        "拟魂 Mimic", "魔洛伊 Moroi", "雾影 Deogen", "刹耶 Thaye", null,
        "Gallu", "达彦 Dayan", "奥班博 Obambo", "盲灵 Kormos", "阿斯旺 Aswang", "界灵 Deildegast"
    };
    public static string? Name(int? id) => id is {} value && value >= 0 && value < names.Length ? names[value] : null;
    public static bool Supported(GameBuild? build) => (build?.BuildId is "25811160" or "27241650" or "27442193") && GameBuild.Find(build.Hash) == build;
    public static int? Read(IReadMemory memory, GameBuild? build, long controller, long ghost, bool enabled, bool inInvestigation, bool authoritative = true)
    {
        // Gate before any identity-related memory reads, not just before drawing the UI.
        if (!enabled || !inInvestigation || !Supported(build)) return null;
        if (memory.ClassName(controller) != "GhostController" || memory.ClassName(ghost) != "GhostAI" ||
            memory.Ptr(controller + 0x10) == 0 || memory.Ptr(ghost + 0x10) == 0 ||
            memory.Ptr(controller + 0x98) != ghost) return null;
        long info = memory.Ptr(ghost + 0x38);
        if (memory.ClassName(info) != "GhostInfo" || memory.Ptr(info + 0x10) == 0) return null;
        int? current = memory.Int(info + 0x28);
        int? identity = authoritative ? memory.Int(controller + 0x28) : current;
        if (Name(identity) == null || Name(current) == null) return null;
        // A host's Mimic keeps its original kind while the synchronized behavior changes.
        if (authoritative && identity != 20 && current != identity) return null;
        // Reject partially replaced scene objects or a torn state snapshot.
        if (memory.Ptr(ghost + 0x38) != info || memory.Ptr(controller + 0x98) != ghost ||
            (authoritative && memory.Int(controller + 0x28) != identity) || memory.Int(info + 0x28) != current) return null;
        return identity;
    }
}

public sealed class GhostPracticeState
{
    int? identity;
    double received = double.NegativeInfinity;
    public void Clear() { identity = null; received = double.NegativeInfinity; }
    public void Observe(int? id, bool inInvestigation, double now)
    {
        identity = inInvestigation && GhostPracticeMemory.Name(id) != null ? id : null;
        received = now;
    }
    public string? Current(bool enabled, string role, double now) =>
        enabled && role is "单人" or "主机" or "客机" && double.IsFinite(now) && now >= received && now - received < 2.5
        ? GhostPracticeMemory.Name(identity) : null;
}
