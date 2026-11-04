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

    public static bool TryGetDamageTarget(
        Collider collider,
        MyNetworkPlayer casterPlayer,
        out NetworkObject target)
    {
        target = null;
        if (collider == null) return false;

        var player = collider.GetComponentInParent<MyNetworkPlayer>();
        if (player == null) return false;
        if (player == casterPlayer) return false;

        target = GetNetworkObject(player);
        return target != null;
    }

    public static bool TryReportHit(
        Collider collider,
        MyNetworkPlayer casterPlayer,
        int damage,
        HashSet<NetworkObject> reportedTargets)
    {
        if (!TryGetDamageTarget(collider, casterPlayer, out var target)) return false;
        if (reportedTargets != null && !reportedTargets.Add(target)) return false;

        CombatManager.ReportHit(target, damage);
        return true;
    }

    /// <summary>
    /// 对非玩家的可受击物体（ISpellDamageable，例如破墙）结算伤害。本地执行，不经过网络。
    /// <paramref name="damaged"/> 用来避免一次范围判定里同一个物体的多个碰撞体重复扣血。
    /// </summary>
    public static bool TryDamageLocal(Collider collider, int damage, Vector3 point, HashSet<ISpellDamageable> damaged = null)
    {
        if (collider == null) return false;
        var target = collider.GetComponentInParent<ISpellDamageable>();
        if (target == null) return false;
        if (damaged != null && !damaged.Add(target)) return false;
        target.TakeSpellDamage(damage, point);
        return true;
    }

    static NetworkObject GetNetworkObject(MyNetworkPlayer player)
    {
        if (player == null) return null;
        if (player.Object != null && player.Object.IsValid) return player.Object;
        return player.GetComponent<NetworkObject>();
    }
}
