namespace PhasmoTimer;

// Each executable hash uses its own verified type entry addresses. Unknown builds stay manual.
public sealed record GameBuild(string Hash, string BuildId, long LevelRva, long PhotonRva, long GhostControllerRva)
{
    static readonly GameBuild[] supported =
    {
        new("1785CE30C04666998E3C06A44C7E31F04B055796CF1163BFCFA9A03385A53463", "25327237", 0x63D7A88, 0x63FD938, 0x643A7E8),
        new("CBBFAFC1B7CBFDB8BA9495CD1E2689905781BE730013A710690FF5D7A78401D1", "25777209", 0x64FC960, 0x6522820, 0x655FD08),
        new("E300EDA993F2479922628F1B44F59E60C156C240F5A07C7289C4BD0FE4B790C8", "25811160", 0x6413350, 0x6439210, 0x6475E38)
    };
    public static GameBuild? Find(string hash) => supported.FirstOrDefault(b => string.Equals(b.Hash, hash, StringComparison.OrdinalIgnoreCase));
}