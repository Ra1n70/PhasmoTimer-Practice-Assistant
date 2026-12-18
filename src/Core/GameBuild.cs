namespace PhasmoTimer;

// Each executable hash uses its own verified type entry addresses. Unknown builds stay manual.
public sealed record GameBuild(string Hash, string BuildId, long LevelRva, long PhotonRva, long GhostControllerRva,
    int IncenseLitOffset = 0x281, int CrucifixUsesOffset = 0x410, int TransformDataOffset = 0x38)
{
    static readonly GameBuild[] supported =
    {
        new("1785CE30C04666998E3C06A44C7E31F04B055796CF1163BFCFA9A03385A53463", "25327237", 0x63D7A88, 0x63FD938, 0x643A7E8),
        new("CBBFAFC1B7CBFDB8BA9495CD1E2689905781BE730013A710690FF5D7A78401D1", "25777209", 0x64FC960, 0x6522820, 0x655FD08),
        new("E300EDA993F2479922628F1B44F59E60C156C240F5A07C7289C4BD0FE4B790C8", "25811160", 0x6413350, 0x6439210, 0x6475E38),
        // Unity 6. WhiteSage.UseAnimationNetwork (0x78EC90), CrucifixUseNetworked (0x2176030).
        new("47FFA8851033A8575CD4DEC5831C3F6007BD66ECDE111B6E7576D76E0F86A4FA", "27241650", 0x6A28108, 0x69A5ED0, 0x69E3180,
            IncenseLitOffset: 0x28A, CrucifixUsesOffset: 0x418, TransformDataOffset: 0x28),
        // Same Unity 6 layout. WhiteSage 0x793F40, Crucifix 0x216E870, Hunting 0x12B0060.
        new("45A51A6E8AE592110BE68EB7DB43A1531E741BB116DE5F5AC48142B3B1DFE2B6", "27442193", 0x6977C40, 0x68F5208, 0x6932A58,
            IncenseLitOffset: 0x28A, CrucifixUsesOffset: 0x418, TransformDataOffset: 0x28)
    };
    public static GameBuild? Find(string hash) => supported.FirstOrDefault(b => string.Equals(b.Hash, hash, StringComparison.OrdinalIgnoreCase));
}