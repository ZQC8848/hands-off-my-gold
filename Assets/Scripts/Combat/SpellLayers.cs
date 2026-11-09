using UnityEngine;

/// <summary>
/// 法术和房间物体的碰撞层约定。
///
/// - RoomSurface：墙和天花板上还没掉的碎块。法术会打到它。
/// - RoomFloor：地板碰撞体（扫描出的地板、场景里的 MRFloorCollider、墙下自动补的地板）。只给掉落的碎块落地用，
///   法术不碰它；唯一的例外是 Blast 找落地点的向下射线。
/// - Debris：已经脱落的碎块。只和地板、其他碎块碰撞，不挡法术，也不推玩家和敌人。
/// - Arena：墙洞后面的竞技场，只用来看，法术不碰它（ArenaPortal 激活时也会关掉它的碰撞体）。
///
/// 其他层（Default 上的玩家受击区、稻草人、敌人）照常是法术目标。层不存在时（例如别的场景没跑过搭建脚本）
/// 对应的位为 0，掩码退化成原来的"全部"。
/// </summary>
public static class SpellLayers
{
    public static readonly int RoomSurface = LayerMask.NameToLayer("RoomSurface");
    public static readonly int RoomFloor = LayerMask.NameToLayer("RoomFloor");
    public static readonly int Debris = LayerMask.NameToLayer("Debris");
    public static readonly int Arena = LayerMask.NameToLayer("Arena");

    static int Bit(int layer) => layer >= 0 ? 1 << layer : 0;

    /// <summary>法术命中检测（瞄准射线、弹道、光束、爆炸范围）用的掩码。</summary>
    public static int SpellHitMask => ~(Bit(RoomFloor) | Bit(Debris) | Bit(Arena));

    /// <summary>
    /// 弹体瞄准用的掩码：在 <see cref="SpellHitMask"/> 的基础上加上地板。
    /// 敌人是站在地上的小个子，朝地面打的弹体要落在地板上炸开，不能穿过地板飞走。
    /// </summary>
    public static int ProjectileAimMask => SpellHitMask | Bit(RoomFloor);

    /// <summary>只有地板。</summary>
    public static int FloorMask => Bit(RoomFloor);

    /// <summary>Blast 找落地点的向下射线：要能打到地板，但不能停在墙、碎块或竞技场上。</summary>
    public static int GroundMask => ~(Bit(RoomSurface) | Bit(Debris) | Bit(Arena));

    /// <summary>粒子特效的碰撞掩码：只碰墙和天花板。</summary>
    public static int ParticleCollisionMask => Bit(RoomSurface);

    public static bool IsSpellHittable(GameObject go) => (SpellHitMask & (1 << go.layer)) != 0;

    /// <summary>碎块只和地板、碎块碰撞。运行时设置，不改项目的碰撞矩阵。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void ConfigureDebrisCollisions()
    {
        if (Debris < 0)
            return;
        for (int i = 0; i < 32; i++)
            Physics.IgnoreLayerCollision(Debris, i, i != Debris && i != RoomFloor);
    }
}
