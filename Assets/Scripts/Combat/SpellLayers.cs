using System.Collections.Generic;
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

    /// <summary>
    /// 法杖瞄准用的掩码：比 <see cref="ProjectileAimMask"/> 多了墙外的小镇（Arena 层）。
    /// 从墙洞往外打的法球落在镇上的地面和房子上，而不是飞到最远处在半空里炸开（用户 2026-11-12）。
    /// </summary>
    public static int WandAimMask => ProjectileAimMask | Bit(Arena);

    /// <summary>只有地板。</summary>
    public static int FloorMask => Bit(RoomFloor);

    /// <summary>Blast 找落地点的向下射线：要能打到地板，但不能停在墙、碎块或竞技场上。</summary>
    public static int GroundMask => ~(Bit(RoomSurface) | Bit(Debris) | Bit(Arena));

    /// <summary>粒子特效的碰撞掩码：只碰墙和天花板。</summary>
    public static int ParticleCollisionMask => Bit(RoomSurface);

    /// <summary>
    /// 家具顶面的碰撞体（桌面上那层薄板，MinionDirector.BuildTableTops 放的）。它们和地板在同一层，
    /// 为的是让金币、碎块、被扔出去的小人能落在桌面上；但法术和特效要直接穿过所有家具（用户 2026-11-12），
    /// 所以法术的射线用 <see cref="SpellRaycast"/>，会跳过这里登记的碰撞体。
    /// </summary>
    public static readonly HashSet<Collider> FurnitureTops = new();
    static readonly RaycastHit[] s_Hits = new RaycastHit[32];

    /// <summary>法术用的射线：和 Physics.Raycast 一样取最近的命中，但跳过家具顶面。</summary>
    public static bool SpellRaycast(Vector3 origin, Vector3 direction, out RaycastHit hit, float maxDistance, int mask)
    {
        hit = default;
        int n = Physics.RaycastNonAlloc(origin, direction, s_Hits, maxDistance, mask);
        float best = float.MaxValue;
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            if (s_Hits[i].distance >= best || FurnitureTops.Contains(s_Hits[i].collider))
                continue;
            best = s_Hits[i].distance;
            hit = s_Hits[i];
            found = true;
        }
        return found;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetFurniture() => FurnitureTops.Clear();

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
