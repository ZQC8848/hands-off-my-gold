using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Blast combat effect. Players and dummies take one instant area hit at the blast center.
///
/// Walls are hit where and when the blast wave visually reaches them: a sphere probe from Source towards
/// Target finds the first wall, and the Gaussian wall impact is applied there once the VFX front has
/// travelled that far. With no wall on the path the impact lands at Target (walls near the end of the
/// wave still take falloff damage).
///
/// The VFX front is not a constant speed: the PixPlays blasts burst most of their reach in the first
/// 0.1 s and then slow down. The arrival tables below were measured by simulating each element's blast
/// prefab at the in-game VFX radius (BlastVfxEffect.radius = 5) and taking the farthest visible
/// particle along the blast direction (2026-11-05). Remeasure them if the prefabs or that radius change.
/// </summary>
public class BlastDamageEffect : MonoBehaviour, ISpellEffect
{
    [Header("Combat")]
    [SerializeField] int damage = 20;
    [SerializeField] float radius = 5f;
    [SerializeField] LayerMask hitMask = ~0;
    [Tooltip("对墙的面积伤害：以爆炸中心为圆心按 3D 距离高斯衰减，爆炸离墙越远伤害越小。")]
    [SerializeField] WallDamageProfile wallDamage = new WallDamageProfile(45f, 0.6f);
    [Tooltip("特效推进曲线之外的补充延迟（秒），整体微调用。")]
    [SerializeField] float wallHitExtraDelay = 0f;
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

        StartCoroutine(HitWallsWhenWaveArrives(payload.Source, payload.Target, payload.Element));
    }

    // (distance from Source in meters, time in seconds) of the visible VFX front, per element.
    static readonly Vector2[] k_EarthFront = { new(0f, 0f), new(1.8f, 0.02f), new(4.12f, 0.06f), new(4.49f, 0.10f), new(4.99f, 0.16f), new(5.52f, 0.25f), new(6.14f, 0.40f), new(6.47f, 0.50f) };
    static readonly Vector2[] k_FireFront = { new(0f, 0f), new(1.06f, 0.04f), new(1.73f, 0.08f), new(2.24f, 0.10f), new(2.66f, 0.16f), new(3.15f, 0.20f), new(3.78f, 0.30f), new(4.22f, 0.40f), new(4.57f, 0.50f) };
    static readonly Vector2[] k_WaterFront = { new(0f, 0.06f), new(4.68f, 0.08f), new(5.38f, 0.16f), new(6.06f, 0.25f), new(7.03f, 0.40f), new(7.60f, 0.50f) };
    static readonly Vector2[] k_WindFront = { new(0f, 0f), new(0.73f, 0.04f), new(1.25f, 0.08f), new(3.72f, 0.10f) };

    /// <summary>VFX front arrival time at the given distance; past the measured reach it holds the last time.</summary>
    static float FrontArrivalTime(MagicElement element, float distance)
    {
        var table = element switch
        {
            MagicElement.Earth => k_EarthFront,
            MagicElement.Fire => k_FireFront,
            MagicElement.Water => k_WaterFront,
            MagicElement.Wind => k_WindFront,
            _ => k_FireFront,
        };
        if (distance <= table[0].x)
            return table[0].y;
        for (int i = 1; i < table.Length; i++)
        {
            if (distance <= table[i].x)
            {
                float t = Mathf.InverseLerp(table[i - 1].x, table[i].x, distance);
                return Mathf.Lerp(table[i - 1].y, table[i].y, t);
            }
        }
        return table[table.Length - 1].y;
    }

    IEnumerator HitWallsWhenWaveArrives(Vector3 source, Vector3 target, MagicElement element)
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

        float delay = FrontArrivalTime(element, distance) + wallHitExtraDelay;
        if (delay > 0f)
            yield return new WaitForSeconds(delay);

        var impact = new SpellImpact(center, wallDamage);
        var damagedLocal = new HashSet<ISpellDamageable>();
        foreach (var col in Physics.OverlapSphere(center, impact.Range, hitMask & SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
            CombatTargeting.TryDamageLocal(col, impact, damagedLocal);
    }

    public void OnSpellUpdate(SpellPayload payload) { }

    public void OnSpellDeactivate() { }
}
