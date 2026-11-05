using UnityEngine;

/// <summary>
/// Projectile 的战斗效果组件。
/// 与 ProjectileVfxEffect 并列挂载，由 SpellBehaviour 自动驱动。
/// 负责：按 ProjectileBehaviour 计算出的 Source / Target / Duration 创建独立伤害触发体。
/// </summary>
public class ProjectileDamageEffect : MonoBehaviour, ISpellEffect
{
    [Header("战斗参数")]
    [SerializeField] int damage = 10;
    [SerializeField] float triggerRadius = 0.15f;
    [Tooltip("对墙的面积伤害：以命中点为中心高斯衰减。")]
    [SerializeField] WallDamageProfile wallDamage = new WallDamageProfile(30f, 0.36f);

    public void OnSpellActivate(SpellPayload payload)
    {
        // 伤害触发体按弹体特效的实际飞行时间走（等待 + 飞行），和视觉同时击中；拿不到特效时退回 payload.Duration。
        float delay = 0f, travel = payload.Duration;
        var vfx = GetComponent<ProjectileVfxEffect>();
        if (vfx != null && vfx.TryGetFlightTiming(payload.Element, out float vfxDelay, out float vfxFly) && vfxFly > 0f)
        {
            delay = vfxDelay;
            travel = vfxFly;
        }

        if (travel <= 0f)
        {
            Debug.LogWarning("[ProjectileDamageEffect] Projectile duration 非法，跳过伤害触发体创建。");
            return;
        }

        SpellTrigger.CreateProjectile(
            payload.Source,
            payload.Target,
            travel,
            damage,
            CombatTargeting.GetCasterPlayer(payload.HandInput),
            wallDamage,
            triggerRadius,
            delay);
    }

    public void OnSpellUpdate(SpellPayload payload) { }

    public void OnSpellDeactivate() { }
}
