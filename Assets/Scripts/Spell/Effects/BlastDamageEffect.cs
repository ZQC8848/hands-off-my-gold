using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Blast combat effect. Players and dummies take one instant area hit at the blast center.
///
/// Walls are hit where and when the blast wave visually reaches them: the wave travels from Source
/// towards Target at wallWaveSpeed, a sphere probe along that path finds the first wall, and the
/// Gaussian wall impact is applied at that point after the travel time. With no wall on the path the
/// impact lands at Target (walls near the end of the wave still take falloff damage).
/// </summary>
public class BlastDamageEffect : MonoBehaviour, ISpellEffect
{
    [Header("Combat")]
    [SerializeField] int damage = 20;
    [SerializeField] float radius = 5f;
    [SerializeField] LayerMask hitMask = ~0;
    [Tooltip("对墙的面积伤害：以爆炸中心为圆心按 3D 距离高斯衰减，爆炸离墙越远伤害越小。")]
    [SerializeField] WallDamageProfile wallDamage = new WallDamageProfile(45f, 0.6f);
    [Tooltip("冲击波向前推进的速度（米/秒），决定打到墙的时刻。")]
    [SerializeField] float wallWaveSpeed = 6f;
    [Tooltip("沿冲击波路径找墙的球形探测半径（米）。")]
    [SerializeField] float wallProbeRadius = 0.35f;

    public void OnSpellActivate(SpellPayload payload)
    {
        var casterPlayer = CombatTargeting.GetCasterPlayer(payload.HandInput);
        var reportedTargets = new HashSet<NetworkObject>();

        var hits = Physics.OverlapSphere(
            payload.Source,
            Mathf.Max(0.01f, radius),
            hitMask & SpellLayers.SpellHitMask,
            QueryTriggerInteraction.Collide);

        foreach (var hit in hits)
        {
            CombatTargeting.TryReportHit(hit, casterPlayer, damage, reportedTargets);
            hit.GetComponentInParent<NPCDummy>()?.TakeDamage(damage);
        }

        StartCoroutine(HitWallsWhenWaveArrives(payload.Source, payload.Target));
    }

    IEnumerator HitWallsWhenWaveArrives(Vector3 source, Vector3 target)
    {
        Vector3 path = target - source;
        float length = path.magnitude;
        Vector3 dir = length > 1e-4f ? path / length : Vector3.forward;

        Vector3 center = target;
        float distance = length;
        int wallMask = SpellLayers.RoomSurface >= 0 ? 1 << SpellLayers.RoomSurface : 0;
        if (wallMask != 0 && Physics.SphereCast(source, wallProbeRadius, dir, out RaycastHit wallHit,
                length + wallProbeRadius, wallMask, QueryTriggerInteraction.Ignore))
        {
            center = wallHit.point;
            distance = wallHit.distance;
        }

        yield return new WaitForSeconds(distance / Mathf.Max(0.1f, wallWaveSpeed));

        var impact = new SpellImpact(center, wallDamage);
        var damagedLocal = new HashSet<ISpellDamageable>();
        foreach (var col in Physics.OverlapSphere(center, impact.Range, hitMask & SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
            CombatTargeting.TryDamageLocal(col, impact, damagedLocal);
    }

    public void OnSpellUpdate(SpellPayload payload) { }

    public void OnSpellDeactivate() { }
}
