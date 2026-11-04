using UnityEngine;

/// <summary>
/// 能被法术打到的非玩家物体（破墙、场景道具等）。
/// 网络玩家仍走 CombatTargeting.TryReportHit → CombatManager；这里是本地直接结算，不经过网络。
/// </summary>
public interface ISpellDamageable
{
    /// <param name="damage">伤害值</param>
    /// <param name="point">命中点（世界坐标），用来决定碎块往哪个方向飞</param>
    void TakeSpellDamage(int damage, Vector3 point);
}
