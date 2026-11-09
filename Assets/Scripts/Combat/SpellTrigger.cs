using Fusion;
using UnityEngine;

/// <summary>
/// 独立于 VFX 的 Projectile 伤害触发体。
/// 按 Source → Target 和 travelDuration 沿路径移动，命中玩家才通过 CombatManager 上报伤害。
/// 未命中目标时只会在飞行结束后销毁，不会提前结算伤害。
/// </summary>
[RequireComponent(typeof(SphereCollider))]
[RequireComponent(typeof(Rigidbody))]
public class SpellTrigger : MonoBehaviour
{
    Vector3 _source;
    Vector3 _target;
    Vector3 _previousPosition;

    float _travelDuration;
    float _startTime;
    float _startDelay;
    float _radius;

    int _damage;
    WallDamageProfile _wallDamage;
    MyNetworkPlayer _casterPlayer;
    bool _hasHit;
    Rigidbody _rb;

    /// <summary>
    /// 生成并初始化一个沿 projectile 轨迹移动的伤害触发体。
    /// </summary>
    /// <param name="source">Projectile 起点。</param>
    /// <param name="target">Projectile 终点。</param>
    /// <param name="travelDuration">Projectile 视觉飞行时间。</param>
    /// <param name="damage">命中伤害值</param>
    /// <param name="casterPlayer">施法者玩家，用于避免打到自己</param>
    /// <param name="colliderRadius">SphereCollider 半径</param>
    /// <param name="wallDamage">命中墙这类场景物体时的面积伤害</param>
    public static SpellTrigger CreateProjectile(
        Vector3 source,
        Vector3 target,
        float travelDuration,
        int damage,
        MyNetworkPlayer casterPlayer,
        WallDamageProfile wallDamage,
        float colliderRadius = 0.15f,
        float startDelay = 0f)
    {
        var go = new GameObject("ProjectileDamageTrigger");
        go.transform.position = source;

        var rb           = go.AddComponent<Rigidbody>();
        rb.isKinematic   = true;
        rb.useGravity    = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

        var col          = go.AddComponent<SphereCollider>();
        col.isTrigger    = true;
        col.radius       = colliderRadius;

        var trigger             = go.AddComponent<SpellTrigger>();
        trigger._source         = source;
        trigger._target         = target;
        trigger._previousPosition = source;
        trigger._travelDuration = Mathf.Max(0.01f, travelDuration);
        trigger._startTime      = Time.time;
        trigger._startDelay     = Mathf.Max(0f, startDelay);
        col.enabled             = startDelay <= 0f; // 等待出发期间不在手边触发
        trigger._radius         = colliderRadius;
        trigger._damage         = damage;
        trigger._wallDamage     = wallDamage;
        trigger._casterPlayer   = casterPlayer;
        trigger._rb             = rb;

        return trigger;
    }

    // ── Debug 可视化（Scene 视图可见）────────────────────────────────

    void OnDrawGizmos()
    {
        var col = GetComponent<SphereCollider>();
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, col != null ? col.radius : 0.15f);
    }

    SphereCollider _col;

    void Awake()
    {
        _rb = GetComponent<Rigidbody>();
        _col = GetComponent<SphereCollider>();
    }

    // ── 每个物理步按飞行时间推进，并沿本步路径做 Sweep 命中检测 ───────────────

    void FixedUpdate()
    {
        if (_hasHit) return;

        float elapsed = Time.time - _startTime - _startDelay;
        if (elapsed < 0f) return; // 和弹体特效一样先等待，再出发
        if (!_col.enabled) _col.enabled = true;
        float t = Mathf.Clamp01(elapsed / _travelDuration);
        Vector3 nextPosition = Vector3.Lerp(_source, _target, t);

        CheckSegmentForHit(_previousPosition, nextPosition);
        if (_rb != null)
            _rb.MovePosition(nextPosition);
        else
            transform.position = nextPosition;

        _previousPosition = nextPosition;

        if (!_hasHit && t >= 1f)
        {
            // 飞到终点（瞄准射线打到的地板、火车、门架，或者最远射程）没有直接命中任何目标：
            // 在落点炸开，范围内的可受击物体（站在旁边的小人、附近的墙）按距离受伤。
            Explode(_target);
            _hasHit = true;
            Destroy(gameObject);
        }
    }

    // ── 碰撞检测 ──────────────────────────────────────────────────────

    void CheckSegmentForHit(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        if (delta.sqrMagnitude <= 0.000001f)
        {
            foreach (var col in Physics.OverlapSphere(to, _radius, SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
            {
                if (TryHit(col)) return;
            }
            return;
        }

        var hits = Physics.SphereCastAll(
            from,
            _radius,
            delta.normalized,
            delta.magnitude,
            SpellLayers.SpellHitMask,
            QueryTriggerInteraction.Collide);

        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (var hit in hits)
        {
            if (TryHit(hit.collider)) return;
        }
    }

    void Explode(Vector3 point)
    {
        var impact = new SpellImpact(point, _wallDamage);
        var damaged = new System.Collections.Generic.HashSet<ISpellDamageable>();
        foreach (var col in Physics.OverlapSphere(point, impact.Range, SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
            CombatTargeting.TryDamageLocal(col, impact, damaged);
    }

    void OnTriggerEnter(Collider other)
    {
        if (SpellLayers.IsSpellHittable(other.gameObject))
            TryHit(other);
    }

    bool TryHit(Collider other)
    {
        if (_hasHit) return false;

        if (!CombatTargeting.TryGetDamageTarget(other, _casterPlayer, out var netObj))
        {
            // 不是玩家：可受击的场景物体（破墙等）同样算命中，弹体就此消失
            // 冲击中心取弹体在墙面上的最近点（弹体此时贴着或刚碰到墙）。
            if (!CombatTargeting.TryDamageLocal(other, new SpellImpact(other.ClosestPoint(transform.position), _wallDamage))) return false;
            _hasHit = true;
            Destroy(gameObject);
            return true;
        }

        _hasHit = true;
        CombatManager.ReportHit(netObj, _damage);
        Destroy(gameObject);
        return true;
    }
}
