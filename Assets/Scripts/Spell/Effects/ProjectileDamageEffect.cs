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

    /// <summary>弹体命中时的面积伤害（小人、墙都按它算）。法杖的光束按它的一个比例结算。</summary>
    public WallDamageProfile WallDamage => wallDamage;
    public int Damage => damage;
    public float TriggerRadius => triggerRadius;

    public void OnSpellActivate(SpellPayload payload)
    {
        // 伤害触发体和弹体特效走同一条时间线：特效的出发等待，加上 payload.Duration（距离 / 速度）的匀速飞行。
        float delay = 0f, travel = payload.Duration;
        var vfx = GetComponent<ProjectileVfxEffect>();
        if (vfx != null && vfx.TryGetFlightDelay(payload.Element, out float vfxDelay))
            delay = vfxDelay;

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
