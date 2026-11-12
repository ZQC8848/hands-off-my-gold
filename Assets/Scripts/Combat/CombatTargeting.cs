using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Combat hit filtering shared by damage effects.
/// Keeps VFX scripts free of damage decisions and centralizes caster/self filtering.
/// </summary>
public static class CombatTargeting
{
    public static MyNetworkPlayer GetCasterPlayer(HandInput handInput)
    {
        return handInput != null ? handInput.GetComponentInParent<MyNetworkPlayer>() : null;
    }

    /// <summary>
    /// 对非玩家的可受击物体（ISpellDamageable，例如破墙）结算伤害。本地执行，不经过网络。
    /// <paramref name="damaged"/> 用来避免一次范围判定里同一个物体的多个碰撞体重复扣血。
    /// </summary>
    /// <summary>对场景物体（破墙等）结算一次面积冲击；同一次法术对同一个目标只结算一次。</summary>
    public static bool TryDamageLocal(Collider collider, SpellImpact impact, HashSet<ISpellDamageable> damaged = null)
    {
        if (collider == null) return false;
        var target = collider.GetComponentInParent<ISpellDamageable>();
        if (target == null) return false;
        if (damaged != null && !damaged.Add(target)) return false;
        target.TakeSpellImpact(impact);
        return true;
    }
}
