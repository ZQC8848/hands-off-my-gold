using System;
using UnityEngine;

/// <summary>
/// 能被法术打到的非玩家物体（破墙、场景道具等）。
/// 网络玩家仍走 CombatTargeting.TryReportHit → CombatManager；这里是本地直接结算，不经过网络。
/// </summary>
public interface ISpellDamageable
{
    void TakeSpellImpact(SpellImpact impact);
}

/// <summary>
/// 一次法术冲击：冲击中心加一个高斯面积伤害。距离中心 d 处的伤害是
/// <c>peakDamage · exp(−d² / 2σ²)</c>，在 <see cref="Range"/>（2.5σ，约为峰值的 4%）处截断。
/// </summary>
public struct SpellImpact
{
    /// <summary>冲击中心（世界坐标）：弹体命中点、爆炸中心、光束和墙的交点。</summary>
    public Vector3 Center;
    public float PeakDamage;
    public float Sigma;

    public const float RangeInSigmas = 2.5f;
    public float Range => Sigma * RangeInSigmas;

    public SpellImpact(Vector3 center, WallDamageProfile profile)
    {
        Center = center;
        PeakDamage = profile.peakDamage;
        Sigma = Mathf.Max(0.01f, profile.sigma);
    }

    /// <summary>距离冲击中心 d 米处的伤害，超出作用范围为 0。</summary>
    public float DamageAt(float d) =>
        d >= Range ? 0f : PeakDamage * Mathf.Exp(-d * d / (2f * Sigma * Sigma));
}

/// <summary>法术对墙这类场景物体的面积伤害参数，和打玩家的伤害分开配置。</summary>
[Serializable]
public struct WallDamageProfile
{
    [Tooltip("冲击中心的峰值伤害。碎块强度是 25，峰值超过它的范围会直接打穿。")]
    public float peakDamage;
    [Tooltip("高斯衰减的 σ（米）。作用范围（也是裂纹蔓延范围）是 2.5σ。")]
    public float sigma;

    public WallDamageProfile(float peakDamage, float sigma)
    {
        this.peakDamage = peakDamage;
        this.sigma = sigma;
    }
}
