using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>
/// Beam combat effect. Damages targets only when the live beam path intersects them.
/// </summary>
public class BeamDamageEffect : MonoBehaviour, ISpellEffect
{
    [Header("Combat")]
    [SerializeField] int damagePerTick = 5;
    [SerializeField] float tickInterval = 0.5f;
    [SerializeField] float beamRadius = 0.25f;
    [SerializeField] LayerMask hitMask = ~0;
    [Tooltip("每个 tick 对墙的面积伤害，以光束和墙的交点为中心高斯衰减。")]
    [SerializeField] WallDamageProfile wallDamagePerTick = new WallDamageProfile(6f, 0.16f);

    MyNetworkPlayer _casterPlayer;
    float _nextDamageTime;
    bool _isActive;

    public void OnSpellActivate(SpellPayload payload)
    {
        _casterPlayer = CombatTargeting.GetCasterPlayer(payload.HandInput);
        _nextDamageTime = Time.time;
        _isActive = true;

        TryApplyDamageTick(payload.Source, payload.Target);
    }

    public void OnSpellUpdate(SpellPayload payload)
    {
        if (!_isActive) return;
        if (Time.time < _nextDamageTime) return;

        TryApplyDamageTick(payload.Source, payload.Target);
    }

    public void OnSpellDeactivate()
    {
        _isActive = false;
        _casterPlayer = null;
    }

    void TryApplyDamageTick(Vector3 source, Vector3 target)
    {
        _nextDamageTime = Time.time + Mathf.Max(0.01f, tickInterval);

        var reportedTargets = new HashSet<NetworkObject>();
        var damagedLocal    = new HashSet<ISpellDamageable>();
        float radius = Mathf.Max(0.01f, beamRadius);
        Vector3 delta = target - source;

        if (delta.sqrMagnitude <= 0.000001f)
        {
            foreach (var hit in Physics.OverlapSphere(source, radius, hitMask & SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
                CombatTargeting.TryReportHit(hit, _casterPlayer, damagePerTick, reportedTargets);
            return;
        }

        var hits = Physics.SphereCastAll(
            source,
            radius,
            delta.normalized,
            delta.magnitude,
            hitMask & SpellLayers.SpellHitMask,
            QueryTriggerInteraction.Collide);

        foreach (var hit in hits)
        {
            CombatTargeting.TryReportHit(hit.collider, _casterPlayer, damagePerTick, reportedTargets);
            hit.collider.GetComponentInParent<NPCDummy>()?.TakeDamage(damagePerTick);
            CombatTargeting.TryDamageLocal(hit.collider, new SpellImpact(hit.distance > 0f ? hit.point : source, wallDamagePerTick), damagedLocal);
        }
    }
}
