using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人的共用部分：在地面网格上沿路径走、朝向、切动画、挨法术打（扣血、击退、压扁回弹、倒地消失）。
/// 具体做什么（偷金币、捡金币……）由子类的状态机决定，见 <see cref="Scavenger"/>。
/// 小人挂在房间根节点下，localPosition 就是房间坐标；位置用脚本直接设，不用刚体推。
/// 身上有一个胶囊碰撞体（Default 层），法术的射线和范围检测靠它找到小人。
/// </summary>
public class Minion : MonoBehaviour, ISpellDamageable
{
    [Header("数值")]
    public float maxHealth = 15f;
    [Tooltip("移动速度（米/秒，真实尺寸）。")]
    public float speed = 1.5f;
    [Tooltip("转身速度（度/秒）。")]
    public float turnSpeed = 720f;
    [Tooltip("跑步动画在最快速度下的播放倍率。")]
    public float runAnimSpeed = 1.5f;
    [Tooltip("被打中后站不稳的时间（秒），这段时间不移动。")]
    public float staggerTime = 0.35f;
    [Tooltip("每点伤害击退多远（米），上限 maxKnockback。")]
    public float knockbackPerDamage = 0.012f, maxKnockback = 0.35f;

    public float Health { get; protected set; }
    public bool Dead { get; private set; }
    public MinionDirector Director { get; private set; }
    public Animator Anim { get; private set; }
    public MinionFace Face { get; private set; }

    /// <summary>路径：房间坐标里的点（x、离地高度、z）。</summary>
    protected readonly List<Vector3> path = new();
    protected int pathIndex;
    protected float stagger;
    Vector2 _knock;          // 还没走完的击退位移
    float _squash;           // 压扁回弹的进度（1 → 0）
    float _deadTime;
    string _state;
    float _baseScale = 1f;

    /// <summary>离地板的高度：在地面上是 0，在坡道、桥或桌面上大于 0。</summary>
    public float Height { get; private set; }

    /// <summary>房间坐标里的水平位置。</summary>
    public Vector2 Pos
    {
        get => new(transform.localPosition.x, transform.localPosition.z);
        set => transform.localPosition = new Vector3(value.x, Director.FloorY + Height, value.y);
    }

    public bool HasPath => pathIndex < path.Count;
    /// <summary>上一次 Advance 时前面被火车挡住了。</summary>
    public bool Blocked { get; protected set; }

    public virtual void Init(MinionDirector director, Vector2 position, float scale)
    {
        Director = director;
        Anim = GetComponent<Animator>();
        Face = GetComponent<MinionFace>();
        _baseScale = scale;
        transform.localScale = Vector3.one * scale;
        if (GetComponent<Collider>() == null)
        {
            // 碰撞体用小人自己的尺寸（未缩放时高约 2.3、半径约 0.5）
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 1.2f, 0f);
            col.radius = 0.55f;
            col.height = 2.4f;
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
        }
        Health = maxHealth;
        Dead = false;
        _deadTime = 0f;
        stagger = 0f;
        _knock = Vector2.zero;
        _squash = 0f;
        _state = null;
        path.Clear();
        pathIndex = 0;
        Height = 0f;
        Pos = position;
        gameObject.SetActive(true);
        if (Anim != null)
        {
            Anim.applyRootMotion = false;
            Anim.Rebind();
        }
    }

    // ---------------------------------------------------------------- 移动

    /// <summary>规划一条到 target（房间坐标，targetHeight 是它离地板的高度）的路。走不到返回 false。</summary>
    public bool MoveTo(Vector2 target, float targetHeight = 0f)
    {
        pathIndex = 0;
        return Director.Grid.FindPath(Pos, Height, target, targetHeight, path);
    }

    public void Stop()
    {
        path.Clear();
        pathIndex = 0;
    }

    /// <summary>沿路径走一步。走到终点返回 true。</summary>
    protected bool Advance(float dt)
    {
        if (!HasPath)
            return true;
        float left = speed * dt;
        Vector2 p = Pos;
        float h = Height;
        while (left > 0f && pathIndex < path.Count)
        {
            Vector3 wp = path[pathIndex];
            Vector2 to = new Vector2(wp.x, wp.z) - p;
            float d = to.magnitude;
            if (d <= left)
            {
                p = new Vector2(wp.x, wp.z);
                h = wp.y;
                pathIndex++;
                left -= d;
            }
            else
            {
                // 高度跟着水平距离线性变化（上下坡道）
                h = Mathf.Lerp(h, wp.y, left / d);
                p += to / d * left;
                Face2D(to, dt);
                left = 0f;
            }
        }
        // 下一步被会动的障碍（火车）挡住了：不走，等子类重新规划
        if (Height < 0.03f && h < 0.03f && Director.Grid.DynamicBlocked(p) && !Director.Grid.DynamicBlocked(Pos))
        {
            Blocked = true;
            return false;
        }
        Blocked = false;
        Height = h;
        Pos = p;
        return !HasPath;
    }

    protected void Face2D(Vector2 dir, float dt)
    {
        if (dir.sqrMagnitude < 1e-6f)
            return;
        var want = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y), Vector3.up);
        transform.localRotation = Quaternion.RotateTowards(transform.localRotation, want, turnSpeed * dt);
    }

    /// <summary>切到某个动画状态（已经在这个状态就不重复切）。</summary>
    protected void Play(string state, float fade = 0.1f, float animSpeed = 1f)
    {
        if (Anim == null)
            return;
        Anim.speed = animSpeed;
        if (_state == state)
            return;
        _state = state;
        Anim.CrossFadeInFixedTime(state, fade, 0);
    }

    // ---------------------------------------------------------------- 每帧

    void Update()
    {
        float dt = Time.deltaTime;
        if (_squash > 0f)
        {
            // 压扁回弹：先扁后弹，1 → 0
            _squash = Mathf.Max(0f, _squash - dt / 0.3f);
            float k = Mathf.Sin(_squash * Mathf.PI * 2f) * _squash * 0.25f;
            transform.localScale = new Vector3(1f + k, 1f - k, 1f + k) * _baseScale;
        }
        if (_knock.sqrMagnitude > 1e-6f)
        {
            // 击退在 0.15 秒内走完，撞到家具或墙就停
            Vector2 step = Vector2.ClampMagnitude(_knock, maxKnockback / 0.15f * dt);
            Vector2 next = Pos + step;
            // 在坡道、桥或桌面上不击退（免得被推到半空）
            if (Height < 0.03f && Director.Grid.Walkable(next))
            {
                Pos = next;
                _knock -= step;
            }
            else
            {
                _knock = Vector2.zero;
            }
        }
        if (Dead)
        {
            _deadTime += dt;
            // 倒地 0.9 秒后缩小消失
            if (_deadTime > 0.9f)
            {
                float s = Mathf.Clamp01(1f - (_deadTime - 0.9f) / 0.35f);
                transform.localScale = Vector3.one * (_baseScale * s);
                if (s <= 0f)
                    Director.Despawn(this);
            }
            return;
        }
        if (stagger > 0f)
        {
            stagger -= dt;
            return;
        }
        Tick(dt);
    }

    /// <summary>子类的状态机（没死、没在硬直时每帧调用）。</summary>
    protected virtual void Tick(float dt) { }

    // ---------------------------------------------------------------- 受击

    public void TakeSpellImpact(SpellImpact impact)
    {
        if (Dead || Director == null)
            return;
        Vector3 center = transform.position + Vector3.up * (1.2f * _baseScale);
        float damage = impact.DamageAt(Vector3.Distance(impact.Center, center));
        if (damage <= 0.01f)
            return;
        Health -= damage;
        _squash = 1f;
        Vector3 away = Director.Room.InverseTransformVector(center - impact.Center);
        var away2 = new Vector2(away.x, away.z);
        if (away2.sqrMagnitude < 1e-6f)
            away2 = Random.insideUnitCircle;
        _knock = away2.normalized * Mathf.Min(damage * knockbackPerDamage, maxKnockback);
        stagger = staggerTime;
        if (Health <= 0f)
        {
            Dead = true;
            _deadTime = 0f;
            Stop();
            if (Face != null)
                Face.SetBase(MinionExpression.KnockedOut);
            Play("Fall", 0.05f);
            OnDied();
            Director.OnMinionDied(this);
        }
        else
        {
            if (Face != null)
                Face.Flash(MinionExpression.Hit, 0.45f);
            OnHit(damage);
        }
    }

    /// <summary>
    /// 被火车撞到：不扣血，但和被法术打中一样被撞开、站不稳、掉东西。
    /// to 是撞开后落脚的位置（车身外面）。
    /// </summary>
    public void BumpTo(Vector2 to, Vector2 pushDir)
    {
        if (Dead)
            return;
        Pos = to;
        _squash = 1f;
        _knock = pushDir.normalized * 0.2f;
        stagger = 0.6f;
        Stop();
        if (Face != null)
            Face.Flash(MinionExpression.Scared, 0.9f);
        OnHit(0f);
    }

    protected virtual void OnHit(float damage) { }
    protected virtual void OnDied() { }
    /// <summary>被回收时（离开房间或倒地消失后）。</summary>
    public virtual void OnDespawn() { }
}
