using UnityEngine;

/// <summary>
/// 手里拿着的工具（修复枪、石之锤、雷电弓……法杖不算；拉着弓弦的手也算）：握着工具的手不拿法杖、不抓小人、不捡金币、不点商品。
/// 加新工具时只改这里。
/// </summary>
public static class HandTools
{
    /// <summary>这只手正握着某件工具。</summary>
    public static bool Holding(bool left) => RepairGun.HeldIn(left) != null || StoneHammer.HeldIn(left) != null
        || ThunderBow.HeldIn(left) != null || ThunderBow.PulledBy(left) != null || LaserVisor.HeldIn(left) != null || CoinMagnet.HeldIn(left) != null;

    /// <summary>这只手不空（握着法杖或工具，或者抓着小人、捏着金币）：不能再拿别的。</summary>
    public static bool Busy(bool left)
    {
        var h = left ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
        return Wand.HeldIn(left) != null || Holding(left) || MinionGrabber.IsHolding(h) || CoinGrabber.IsHolding(h);
    }

    /// <summary>拳心正靠在某件悬着的工具的握把上（这时按握键拿的是工具，不是旁边的法杖）。</summary>
    public static bool NearGrip(Vector3 palm) => RepairGun.NearGrip(palm) || StoneHammer.NearGrip(palm) || ThunderBow.NearGrip(palm) || LaserVisor.NearGrip(palm) || CoinMagnet.NearGrip(palm);
}
