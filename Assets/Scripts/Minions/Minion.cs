using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人的共用部分：在地面网格上沿路径走、朝向、切动画、挨法术打（扣血、击退、压扁回弹、倒地消失）。
/// 具体做什么（偷金币、捡金币……）由子类的状态机决定，见 <see cref="Scavenger"/>。
/// 小人挂在房间根节点下，localPosition 就是房间坐标；位置用脚本直接设，不用刚体推。
/// 身上有一个胶囊碰撞体（Default 层），法术的射线和范围检测靠它找到小人。
/// </summary>
public class Minion : MonoBehaviour, ISpellDamageable, IHandGrabbable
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
    // 被玩家的手抓住、被扔出去（或被打飞）
    [Header("被手抓、被扔")]
    [Tooltip("松手时手速低于它算轻轻放下：慢慢落到下面的地面或桌面，不受伤（米/秒）。")]
    public float gentleSpeed = 0.8f;
    [Tooltip("落地速度超过它才受伤（米/秒），以及每超过 1 米/秒扣多少血。")]
    public float safeImpactSpeed = 2.5f, damagePerSpeed = 5f;
    [Tooltip("落地后晕多久再爬起来（秒）。")]
    public float landedDaze = 1.1f;
    [Tooltip("有多重：被扔出去、被打飞时的速度乘以它（大块头很重，小于 1）。")]
    public float throwFactor = 1f;
    [Tooltip("体型：在总管给的缩放上再乘它。")]
    public float sizeMultiplier = 1f;
    [Tooltip("受伤后在头顶显示几秒血条。")]
    public bool showHealthBar;
    MinionHealthBar _bar;

    Transform _holdAnchor;
    bool _held, _thrown, _gentle;
    Vector3 _velocity, _spinAxis;
    float _spinSpeed, _heldTime, _flightTime;
    Collider _collider;
    readonly HashSet<Minion> _bumped = new();
    static readonly MinionExpression[] HeldFaces = { MinionExpression.Hit, MinionExpression.Crying, MinionExpression.Scared };

    /// <summary>正被玩家的手抓着。</summary>
    public bool Held => _held;
    /// <summary>被扔出去或被打飞，还在半空。</summary>
    public bool Thrown => _thrown;
    public bool CanBeGrabbed => !Dead && !_held && _passage == Passage.None && gameObject.activeInHierarchy;
    /// <summary>正挂在笨鹅脚下。</summary>
    public bool Carried => _held && _carried;
    bool _carried;
    float _dropFromY = float.NaN;   // 从鹅脚上掉下来时的高度（世界坐标）；NaN 表示这次不是从鹅上掉的
    /// <summary>从鹅脚上掉下来：低于 safeDropHeight 不受伤，到 lethalDropHeight 是 lethalDropDamage，中间线性（更高按同样的斜率继续加）。</summary>
    public const float SafeDropHeight = 0.3f, LethalDropHeight = 1.5f, LethalDropDamage = 20f;
    public static float DropDamage(float height) =>
        Mathf.Max(0f, height - SafeDropHeight) / (LethalDropHeight - SafeDropHeight) * LethalDropDamage;
    /// <summary>身体中心的世界坐标（抓取、拳击判定用）。</summary>
    public Vector3 BodyCenter => transform.position + transform.up * (1.2f * _baseScale);
    Vector3 IHandGrabbable.GrabCenter => BodyCenter;

    bool _hopping;           // 正在跳上或跳下桌子
    float _hopT, _hopTime, _hopApex;
    Vector3 _hopFrom, _hopTo;
    Vector2 _knock;          // 还没走完的击退位移
    float _knockSpeed;       // 击退走多快（米/秒）
    float _squash;           // 压扁回弹的进度（1 → 0）
    // 元素的控制效果（现在只有友军法师会用）
    float _slowFactor = 1f, _slowLeft, _burnDps, _burnLeft, _burnTick;

    /// <summary>友军（商店里买的雇佣兵）：不会被法术、炸药、别的小人打到，也不算在敌人里。</summary>
    public virtual bool Friendly => false;
    /// <summary>友军被玩家打到的反应（不掉血）：法术和一阵风把它打倒 FriendlyDown 秒、推开 FriendlyKnock 米；手或杖身敲到晕 FriendlyStun 秒。</summary>
    public const float FriendlyDown = 1.2f, FriendlyKnock = 0.4f, FriendlyStun = 1.5f;

    /// <summary>友军的编号（第几个雇的）。跟车时按它错开站位，免得几个友军叠在一起。</summary>
    [System.NonSerialized] public int allySlot;

    /// <summary>
    /// 友军跟车时该站在哪（房间坐标）：矿车侧面 distance 米处，偶数号站一侧、奇数号站另一侧，同一侧的沿车身前后错开。
    /// other 是另一侧的对应位置（这一侧站不了时用）。
    /// </summary>
    protected Vector2 WagonSide(float distance, out Vector2 other)
    {
        var wagon = Director.Wagon;
        Vector2 cart = Director.ToRoom(wagon.transform.position);
        Vector3 r = Director.Room.InverseTransformDirection(wagon.transform.right);
        Vector3 f = Director.Room.InverseTransformDirection(wagon.transform.forward);
        Vector2 side = new Vector2(r.x, r.z).normalized, along = new Vector2(f.x, f.z).normalized;
        float sign = allySlot % 2 == 0 ? 1f : -1f;
        Vector2 shift = along * (0.4f * ((allySlot / 2 + 1) / 2) * ((allySlot / 2) % 2 == 0 ? 1f : -1f));
        other = cart - side * (sign * distance) + shift;
        return cart + side * (sign * distance) + shift;
    }

    float _followRepath, _followGoalSpeed;
    bool _following, _followOther, _followHasLast;
    Vector2 _followLast;

    /// <summary>这段时间里跟车的"走/站"切换了几次（测试用：以前每秒切一两次，看起来像抽搐）。</summary>
    public int FollowFlips { get; private set; }

    /// <summary>
    /// 友军跟车：走到矿车侧面自己的位置，车停着就站着，车在走就用和车差不多的速度一直跟着走。
    /// 以前是"离开 0.3 米就全速跑过去、到了就站住"，车以 0.25 米/秒慢慢走的时候变成每秒一次的小冲刺加急停，
    /// 看起来像抽搐（2026-11-12 真机）。现在：
    ///  - 离得远快走，贴近了慢下来，不再冲刺急停；跑步动画的快慢按实际速度配（见 StrideAnimSpeed），脚不打滑；
    ///  - 开始走和停下来用不同的距离（落后 0.35–0.5 米开始走，走到 0.12 米以内才停）；
    ///  - 这一侧站不了才换到另一侧，换了就留在那边，不来回跑。
    /// </summary>
    protected void FollowWagonSide(float dt, float distance, float maxSpeed)
    {
        if (Director.Wagon == null)
        {
            Play("Idle", 0.15f);
            return;
        }
        Vector2 goal = WagonSide(distance, out Vector2 other);
        bool goalOk = Director.Grid.Walkable(goal), otherOk = Director.Grid.Walkable(other);
        if (_followOther ? !otherOk && goalOk : !goalOk && otherOk)
            _followOther = !_followOther;
        if (!goalOk && !otherOk)
        {
            SetFollowing(false);
            Play("Idle", 0.2f);
            return;
        }
        Vector2 target = _followOther ? other : goal;
        // 目标点（跟着车）现在走多快，平滑一下
        float goalSpeed = _followHasLast && dt > 1e-5f ? Mathf.Min((target - _followLast).magnitude / dt, maxSpeed) : 0f;
        _followLast = target;
        _followHasLast = true;
        _followGoalSpeed = Mathf.Lerp(_followGoalSpeed, goalSpeed, 1f - Mathf.Exp(-dt * 4f));

        float dist = Vector2.Distance(Pos, target);
        // 车走得很慢（这一关的车速常常只有每秒几厘米）时没法"一直跟着走"：跑步动画放得再慢脚也比地面快，看着像踩滑板。
        // 这时候改成站着等，落后半米了再用正常的步子走几步跟上；车够快才一直跟着走。
        bool slowGoal = _followGoalSpeed < SlowGoalSpeed;
        if (!_following && dist > (slowGoal ? 0.5f : 0.35f))
            SetFollowing(true);
        else if (_following && dist < 0.12f && slowGoal)
            SetFollowing(false);
        if (!_following)
        {
            Play("Idle", 0.2f);
            return;
        }
        float want = Mathf.Clamp(_followGoalSpeed + (dist - 0.1f) * 2.5f, MinWalkSpeed, maxSpeed);
        _followRepath -= dt;
        if (_followRepath <= 0f || ((Blocked || !HasPath) && _followRepath < 0.15f))
        {
            _followRepath = 0.25f;
            if (dist > 0.03f && !MoveTo(target))
                Stop();
        }
        if (HasPath)
        {
            Play("Run", 0.15f, StrideAnimSpeed(want));
            float keep = speed;
            speed = want;
            Advance(dt);
            speed = keep;
        }
        // 没有路的这一两帧（等下一次规划）保持原来的动作，不切到站立
    }

    /// <summary>
    /// 跑步动画（running default）按原速播放时，脚在地上往后蹬的速度：模型不缩放时 3.26 米/秒（编辑器里按左脚的位置量的）。
    /// </summary>
    const float RunStrideSpeed = 3.26f;

    /// <summary>跟车时最慢走多快（再慢动画就对不上步子了），以及车慢于多少算"很慢"（米/秒）。</summary>
    const float MinWalkSpeed = 0.3f, SlowGoalSpeed = 0.2f;

    /// <summary>以 moveSpeed（米/秒）移动时跑步动画该放多快，脚才不打滑。</summary>
    protected float StrideAnimSpeed(float moveSpeed)
        => Mathf.Clamp(moveSpeed / (RunStrideSpeed * Mathf.Max(0.01f, transform.lossyScale.y)), 0.35f, 3.2f);

    void SetFollowing(bool on)
    {
        if (_following == on)
            return;
        _following = on;
        FollowFlips++;
        _followRepath = 0f;
        if (!on)
            Stop();
    }

    /// <summary>能不能被打到、被手抓到（友军关掉碰撞体）。在 Init 之后调用。</summary>
    protected void SetHittable(bool on)
    {
        if (_collider != null)
            _collider.enabled = on;
    }

    /// <summary>身体弹一下（发法术、抛金币时的小动作）。</summary>
    protected void Pop() => _squash = 1f;

    /// <summary>减速：移动速度乘 factor，持续 seconds 秒。重复施加取更慢的、更久的。</summary>
    public void Slow(float factor, float seconds)
    {
        if (Dead || Friendly)
            return;
        _slowFactor = _slowLeft > 0f ? Mathf.Min(_slowFactor, factor) : factor;
        _slowLeft = Mathf.Max(_slowLeft, seconds);
        if (Face != null)
            Face.Flash(MinionExpression.Strained, Mathf.Min(seconds, 1.2f));
    }

    /// <summary>眩晕：原地站不稳 seconds 秒（不移动、不偷、不扔），醒来后回到正常状态。被抓着、在半空、在墙外的不受影响。</summary>
    public void Stun(float seconds)
    {
        if (Dead || Director == null || _held || _thrown || _passage != Passage.None)
            return;
        FinishHop();
        Stop();
        stagger = Mathf.Max(stagger, seconds);
        _state = null;
        Play("Dizzy", 0.1f);
        if (Face != null)
            Face.SetBase(MinionExpression.Dizzy);
        _pendingLanded = true;   // 醒来时走 OnLanded，和摔晕之后一样
    }

    /// <summary>燃烧：每秒烧 dps 点血，烧 seconds 秒。烧的过程不打断它的动作，血烧光了才倒。</summary>
    public void Burn(float dps, float seconds)
    {
        if (Dead || Friendly)
            return;
        _burnDps = Mathf.Max(_burnLeft > 0f ? _burnDps : 0f, dps);
        _burnLeft = Mathf.Max(_burnLeft, seconds);
    }

    void EffectsTick(float dt)
    {
        if (_slowLeft > 0f)
        {
            _slowLeft -= dt;
            if (_slowLeft <= 0f)
                _slowFactor = 1f;
        }
        if (_burnLeft > 0f && !Dead)
        {
            _burnLeft -= dt;
            _burnTick += dt;
            if (_burnTick >= 0.5f)
            {
                _burnTick -= 0.5f;
                Sfx.Play("minion_burn", transform.position);
                float damage = _burnDps * 0.5f;
                if (Health - damage <= 0f)
                    ApplyHit(damage, lastHitDir);   // 最后一下按正常受击倒地
                else
                {
                    Health -= damage;
                    if (_bar != null)
                        _bar.Show(Health / maxHealth);
                    if (Face != null)
                        Face.Flash(MinionExpression.Scared, 0.3f);
                }
            }
        }
    }
    float _deadTime;
    string _state;
    float _baseScale = 1f;

    /// <summary>离地板的高度：在地面上是 0，在坡道、桥或桌面上大于 0。</summary>
    public float Height { get; protected set; }
    /// <summary>
    /// 不在寻路图上（正在跳、站在矿车上、被打飞在半空）。这时位置由子类直接设世界坐标，
    /// 击退和火车的碰撞都不管它。
    /// </summary>
    public bool OffGrid { get; protected set; }
    /// <summary>现在不会被火车撞开（例如正要上车的小偷）。</summary>
    /// <summary>站在地面上、别的小人要让开的（包括倒在地上的、站着不动的）。被抓着、在半空、在车上、在墙外、在桌面上的不算。</summary>
    public bool BlocksOthers => !Dead && !_held && !_thrown && _passage == Passage.None && !OffGrid && !_hopping && Height < 0.03f
                                && gameObject.activeInHierarchy;
    /// <summary>可以被挤开一点的：没倒在地上、这会儿不是非走直线不可。</summary>
    public bool CanBeNudged => BlocksOthers && stagger <= 0f && !HoldsLine;
    /// <summary>正沿着路走。走着的碰上站着的，只挪走着的那个；两个都站着（目的地相同、叠在一起了）才两个都挪。</summary>
    public bool Walking => HasPath;
    /// <summary>这会儿不让路（冲锋手冲锋时：让了就撞不到目标）。别的小人照样让开它。</summary>
    protected virtual bool HoldsLine => false;

    /// <summary>被别的小人挤开一点（房间坐标）。挤过去的地方不能站就不动。</summary>
    public void Nudge(Vector2 delta)
    {
        Vector2 next = Pos + delta;
        if (Director.Grid.Walkable(next))
            Pos = next;
    }

    public virtual bool IgnoresTrain => OffGrid || _hopping || _held || _thrown;
    /// <summary>正在跳上或跳下桌子。</summary>
    public bool Hopping => _hopping;
    /// <summary>正站不稳或躺在地上（被打中、被吹倒、摔晕之后的那一会儿）。</summary>
    public bool Down => stagger > 0f;
    /// <summary>最近一次被打中时，从冲击中心指向自己的水平方向（房间坐标）。</summary>
    protected Vector2 lastHitDir = Vector2.up;

    /// <summary>房间坐标里的水平位置。</summary>
    public Vector2 Pos
    {
        get => new(transform.localPosition.x, transform.localPosition.z);
        set => transform.localPosition = new Vector3(value.x, Director.FloorY + Height, value.y);
    }

    /// <summary>直接放到寻路图的一个节点上（地面或者桌面）；exact 离节点很近时就站在 exact。商店里买下的雇佣兵用。</summary>
    public void PlaceOn(int node, Vector2 exact)
    {
        Height = Director.Grid.NodeHeight(node);
        Vector2 at = Director.Grid.NodePos(node);
        Pos = (at - exact).sqrMagnitude < 0.2f * 0.2f ? exact : at;
    }

    public bool HasPath => pathIndex < path.Count;
    /// <summary>上一次 Advance 时前面被火车挡住了。</summary>
    public bool Blocked { get; protected set; }

    public virtual void Init(MinionDirector director, Vector2 position, float scale)
    {
        Director = director;
        _idleOffset = Random.Range(0f, 10f);
        Anim = GetComponent<Animator>();
        Face = GetComponent<MinionFace>();
        _baseScale = scale * sizeMultiplier;
        transform.localScale = Vector3.one * _baseScale;
        if (showHealthBar && _bar == null)
            _bar = MinionHealthBar.Create(this);
        if (_bar != null)
            _bar.Hide();
        _collider = GetComponent<Collider>();
        if (_collider == null)
        {
            // 碰撞体用小人自己的尺寸（未缩放时高约 2.3、半径约 0.5）
            var col = gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 1.2f, 0f);
            col.radius = 0.55f;
            col.height = 2.4f;
            var rb = gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            _collider = col;
        }
        _collider.enabled = true;
        Health = maxHealth;
        Dead = false;
        OffGrid = false;
        _hopping = false;
        _held = _thrown = false;
        _carried = false;
        _dropFromY = float.NaN;
        _holdAnchor = null;
        _pendingLanded = false;
        _passage = Passage.None;
        _passDone = null;
        _slowFactor = 1f;
        _slowLeft = _burnLeft = _burnTick = 0f;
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
    // ---------------------------------------------------------------- 逃跑时的出口（用户 2026-11-24）
    // 出口只在入口表变了的时候重新选（墙被补上、又被撞开、被玩家打穿）；一个能出去的洞都没有时困在屋里乱跑，
    // 等下一个洞开了再逃。平时每半秒的重新寻路照旧，只是目标换成新的出口。

    int _exitVersion;
    float _trapRetry, _trapWait;
    /// <summary>想逃但是没有出口，正困在屋里乱跑。</summary>
    public bool Trapped { get; private set; }

    /// <summary>开始逃：选一个出口并朝它走。没有出口时：有墙洞的玩法里困在屋里（返回 true），否则返回 false（调用的地方直接回收）。</summary>
    protected bool StartFlee(out Vector2 exit)
    {
        _exitVersion = Director.ExitVersion;
        Trapped = false;
        if (Director.TryGetExit(Pos, Height, out exit))
        {
            MoveTo(exit);
            return true;
        }
        if (!Director.UsesHoles)
            return false;
        BeginTrapped();
        return true;
    }

    void BeginTrapped()
    {
        Trapped = true;
        _trapRetry = 1f;
        _trapWait = 0f;
        Stop();
        Debug.Log($"[Minion] {name} 想逃但是没有出口，困在屋里");
    }

    /// <summary>
    /// 逃跑的每一帧先调：入口表变了就重新选出口（换了才重新寻路）；没有出口就乱跑。
    /// 返回 true 表示这一帧已经处理完了（正困着），调用的地方直接 break。
    /// </summary>
    protected bool FleeTrapped(float dt, ref Vector2 exit, float runSpeed)
    {
        _trapRetry -= dt;
        if (Director.ExitVersion != _exitVersion || (Trapped && _trapRetry <= 0f))
        {
            _exitVersion = Director.ExitVersion;
            _trapRetry = 1f;
            if (Director.TryGetExit(Pos, Height, out var e))
            {
                if (Trapped || (e - exit).sqrMagnitude > 0.01f)
                {
                    exit = e;
                    Trapped = false;
                    speed = runSpeed;
                    MoveTo(exit);
                }
            }
            else if (Director.UsesHoles && !Trapped)
                BeginTrapped();
        }
        if (!Trapped)
            return false;
        // 乱跑：在同一连通块里随机挑一个不太远的格子跑过去，到了喘一口气再挑下一个
        speed = runSpeed * 0.85f;
        if (HasPath && !Blocked)
        {
            Play("Run", 0.1f, runAnimSpeed * 0.85f);
            if (Advance(dt))
                _trapWait = Random.Range(0.15f, 0.5f);
            return true;
        }
        if (Blocked)
            Stop();
        Play("Idle", 0.15f);
        _trapWait -= dt;
        if (_trapWait > 0f)
            return true;
        _trapWait = 0.4f;
        var g = Director.Grid;
        int me = g.NearestNode(Pos, Height);
        for (int attempt = 0; attempt < 10 && me >= 0; attempt++)
        {
            int k = Random.Range(0, g.CellCount);
            if (!g.walkable[k] || g.region[k] != g.region[me])
                continue;
            float d = (g.Center(k) - Pos).magnitude;
            if (d < 0.6f || d > 2.5f)
                continue;
            if (MoveTo(g.Center(k)))
                break;
        }
        return true;
    }

    /// <summary>跑到了出口：洞还在不在。不在（刚被补上）就返回 true，下一帧重新选出口，不能当成逃掉了。</summary>
    protected bool ExitGone()
    {
        if (!Director.UsesHoles || Director.HasExitAt(Pos))
            return false;
        _exitVersion = -1;
        return true;
    }

    public bool MoveTo(Vector2 target, float targetHeight = 0f)
    {
        if (_hopping)
            return true;   // 正在跳上或跳下桌子：先跳完，下一次再重新规划
        pathIndex = 0;
        return Director.Grid.FindPath(Pos, Height, target, targetHeight, path);
    }

    public void Stop()
    {
        if (_hopping)
            return;   // 跳到一半不能停在半空，跳完再说
        path.Clear();
        pathIndex = 0;
    }

    /// <summary>沿路径走一步。走到终点返回 true。</summary>
    protected bool Advance(float dt)
    {
        if (_hopping)
        {
            // 跳上或跳下桌子：水平匀速，高度是抛物线
            _hopT = Mathf.Min(1f, _hopT + dt / _hopTime);
            Height = Mathf.Lerp(_hopFrom.y, _hopTo.y, _hopT) + _hopApex * 4f * _hopT * (1f - _hopT);
            Pos = Vector2.Lerp(new Vector2(_hopFrom.x, _hopFrom.z), new Vector2(_hopTo.x, _hopTo.z), _hopT);
            if (_hopT >= 1f)
            {
                _hopping = false;
                _state = null;          // 让子类下一次 Play 重新切回跑步
                Height = _hopTo.y;
                pathIndex++;
            }
            return !_hopping && !HasPath;
        }
        if (!HasPath)
            return true;
        float left = speed * _slowFactor * dt;
        Vector2 p = Pos;
        float h = Height;
        // 下一个路点和现在不在一个高度、又离得很近：这是一条跳跃边（桌沿 ↔ 地面）
        {
            Vector3 next = path[pathIndex];
            float dh = next.y - h, dd = Vector2.Distance(new Vector2(next.x, next.z), p);
            if (Mathf.Abs(dh) > 0.12f && dd < 0.8f)
            {
                _hopping = true;
                _hopT = 0f;
                _hopFrom = new Vector3(p.x, h, p.y);
                _hopTo = next;
                _hopTime = 0.35f + 0.3f * Mathf.Abs(dh);
                _hopApex = 0.1f + 0.15f * Mathf.Abs(dh);
                Face2D(new Vector2(next.x, next.z) - p, 1f);
                _state = null;
                Play("Jump", 0.05f, 1f / _hopTime);
                return false;
            }
        }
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
        if (_hopping && state != "Jump")
            return;   // 跳的时候不让子类把动画切回去
        Anim.speed = animSpeed;
        if (_state == state)
            return;
        // 正在欢呼：站着不动的话接着欢呼，要跑要跳就不欢呼了
        if (_cheer > 0f)
        {
            if (state == "Idle")
                return;
            _cheer = 0f;
        }
        _state = state;
        // 待机动画有好几个（Idle、Idle2……），每次随机挑一个，站久了隔一阵再换；
        // 并且从各自随机的位置开始放，几个小人站在一起时动作不会整齐划一
        if (state == "Idle")
        {
            _idleName = MinionAnims.Pick(Anim, MinionAnims.IdleStates, null) ?? "Idle";
            _idleSwitch = Time.time + Random.Range(4f, 9f);
            Anim.CrossFadeInFixedTime(_idleName, fade, 0, _idleOffset);
        }
        else
            Anim.CrossFadeInFixedTime(state, fade, 0);
    }
    float _idleOffset;
    string _idleName = "Idle";
    float _idleSwitch, _cheer;

    /// <summary>欢呼一阵（这一关赢了）：随机放一个胜利动作。之后站着就接着放，一动就停。</summary>
    public void Cheer(float seconds)
    {
        Sfx.Play("vox_cheer", transform.position);
        if (Anim == null || Dead)
            return;
        string win = MinionAnims.Pick(Anim, MinionAnims.WinStates, null);
        if (win == null)
            return;
        Anim.speed = 1f;
        Anim.CrossFadeInFixedTime(win, 0.15f);
        _state = win;
        _cheer = seconds;
        if (Face != null) Face.Flash(MinionExpression.Happy, seconds);
    }

    /// <summary>每帧：欢呼到时间了回到待机；待机久了换一个待机动作。</summary>
    void AnimVarietyTick(float dt)
    {
        if (Anim == null)
            return;
        if (_cheer > 0f)
        {
            _cheer -= dt;
            if (_cheer <= 0f)
            {
                _state = null;
                Play("Idle", 0.25f);
            }
        }
        else if (_state == "Idle" && Time.time >= _idleSwitch)
        {
            _idleSwitch = Time.time + Random.Range(4f, 9f);
            string next = MinionAnims.Pick(Anim, MinionAnims.IdleStates, _idleName);
            if (next != null && next != _idleName)
            {
                _idleName = next;
                Anim.CrossFadeInFixedTime(next, 0.35f);
            }
        }
    }

    // ---------------------------------------------------------------- 每帧

    void Update()
    {
        float dt = Time.deltaTime;
        AnimVarietyTick(dt);
        if (_held)
        {
            HeldTick(dt);
            return;
        }
        if (_thrown)
        {
            ThrownTick(dt);
            return;
        }
        EffectsTick(dt);
        if (_squash > 0f)
        {
            // 压扁回弹：先扁后弹，1 → 0
            _squash = Mathf.Max(0f, _squash - dt / 0.3f);
            float k = Mathf.Sin(_squash * Mathf.PI * 2f) * _squash * 0.25f;
            transform.localScale = new Vector3(1f + k, 1f - k, 1f + k) * _baseScale;
        }
        if (OffGrid)
            _knock = Vector2.zero;
        if (_knock.sqrMagnitude > 1e-6f)
        {
            // 击退在 0.15 秒内走完，撞到家具或墙就停
            Vector2 step = Vector2.ClampMagnitude(_knock, (_knockSpeed > 0f ? _knockSpeed : maxKnockback / 0.15f) * dt);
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
            OnDeadTick(dt);
            if (OutsideRoom)
            {
                // 在墙外被打倒（可能正跳在半空）：落到镇上的地面
                var lp = transform.localPosition;
                float floor = Director.FloorY + Director.OutsideY;
                if (lp.y > floor)
                    transform.localPosition = new Vector3(lp.x, Mathf.Max(floor, lp.y - 4f * dt), lp.z);
            }
            _deadTime += dt;
            // 倒地 0.9 秒后缩小消失
            if (_deadTime > 0.9f)
            {
                float s = Mathf.Clamp01(1f - (_deadTime - 0.9f) / 0.35f);
                transform.localScale = Vector3.one * (_baseScale * s);
                if (s <= 0f)
                {
                    Sfx.Play("minion_poof", transform.position);
                    Director.Despawn(this);
                }
            }
            return;
        }
        if (_passage != Passage.None)
        {
            PassageTick(dt);
            return;
        }
        if (stagger > 0f)
        {
            stagger -= dt;
            return;
        }
        if (_pendingLanded)
        {
            _pendingLanded = false;
            OnLanded();
        }
        Tick(dt);
    }

    /// <summary>子类的状态机（没死、没在硬直时每帧调用）。</summary>
    protected virtual void Tick(float dt) { }

    // ---------------------------------------------------------------- 穿墙洞进出场

    enum Passage { None, Wait, DropIn, RunIn, LeapIn, LeapOut, RunOut, LeapUp }
    // 离场：跳出墙洞之后跑到镇上的一个窗户或屋顶下面（_outGround），再跳上去（经过 _outApex 到 _outInside）才消失
    bool _outTown, _outClimb;
    Vector3 _outGround, _outApex, _outInside;
    Passage _passage;
    Vector3 _passFrom, _passVia, _passTo, _passLand;   // 房间坐标：x、离地板的高度、z
    float _passT, _passTime, _passSpeed;
    System.Action _passDone;
    Vector3 _passFoot, _passGround, _passApex, _passHoleVia;
    float _passDelay, _passGateWait;
    bool _passDrop, _passWalk;

    /// <summary>正从墙外赶往的那个入口（MinionDirector 记的，途中可能改道）。</summary>
    public object EntryHole;
    /// <summary>还在墙外、没开始穿墙（在刷新点等着、正跳下来、正跑向洞口），而且不是在等某个洞撞开：这时候可以改去别的入口。</summary>
    public bool CanReroute => (_passage == Passage.Wait || _passage == Passage.DropIn || _passage == Passage.RunIn) && _passGate == null;
    /// <summary>在墙外时脚下的位置（房间坐标）。</summary>
    public Vector2 OutsidePos => new Vector2(transform.localPosition.x, transform.localPosition.z);

    // 墙外跑向洞口时各走各的线：_lane 是沿墙方向偏开多少米（每个小人随机一个）；
    // 等洞撞开的小队在洞外围成半圆：_slotRadius > 0 时站在以起跳点为圆心、朝外鼓的半圆上，_slotAngle 是它在半圆上的角度（弧度，0 = 正对洞口）。
    // 以前所有人都跑向同一个起跳点，等着的时候叠成一个（用户 2026-11-12）。
    float _lane, _slotRadius, _slotAngle;
    bool _atGate;
    Vector3 _passOutward;

    /// <summary>正赶往的那个洞朝墙外的水平方向（房间坐标）。进场、改道之后由 MinionDirector 设。</summary>
    public void SetEntryOutward(Vector3 outward)
    {
        outward.y = 0f;
        _passOutward = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.zero;
        if (_passage == Passage.RunIn && !_atGate)
            _passTo = ApproachPoint();
    }

    /// <summary>等洞撞开的小队：第 index 个（共 count 个）在洞外半圆上的位置。在 EnterFromTown / EnterThroughHole 之后调用。</summary>
    public void SetWaitSlot(int index, int count, float radius = 0.45f)
    {
        _slotRadius = radius;
        _slotAngle = count <= 1 ? 0f : Mathf.Lerp(-75f, 75f, index / (float)(count - 1)) * Mathf.Deg2Rad;
        if (_passage == Passage.RunIn)
            _passTo = ApproachPoint();
    }

    /// <summary>在洞外该跑到哪（房间坐标）：起跳点沿墙偏开一点，或者半圆上自己的位置。</summary>
    Vector3 ApproachPoint()
    {
        // 朝外的方向用墙的法线（MinionDirector 告诉的）；没告诉就用"起跳点 − 洞心"凑合（这两点不一定正对，会歪）
        Vector3 outward = _passOutward.sqrMagnitude > 1e-6f ? _passOutward : _passFoot - _passHoleVia;
        outward.y = 0f;
        if (outward.sqrMagnitude < 1e-6f)
            return _passFoot;
        outward.Normalize();
        Vector3 side = new Vector3(outward.z, 0f, -outward.x);
        Vector3 p = _slotRadius > 0f
            ? _passFoot + outward * (_slotRadius * Mathf.Cos(_slotAngle)) + side * (_slotRadius * Mathf.Sin(_slotAngle))
            : _passFoot + side * _lane;
        p.y = _passFoot.y;
        return p;
    }

    /// <summary>在墙外的地面上跑着或站着（跑向洞口、在洞外等、离场时跑向窗户）：这时候和别的墙外小人互相让开。</summary>
    public bool OnOutsideGround => !Dead && (_passage == Passage.RunIn || _passage == Passage.RunOut);
    /// <summary>在洞外等着洞撞开（站着不动）。</summary>
    public bool WaitingAtGate => _passage == Passage.RunIn && _atGate;

    /// <summary>在墙外被别的小人挤开一点（房间坐标的水平位移）。墙外不寻路，直接挪；之后接着朝原来的目标跑。</summary>
    public void NudgeOutside(Vector2 delta)
    {
        if (!OnOutsideGround)
            return;
        var lp = transform.localPosition;
        transform.localPosition = new Vector3(lp.x + delta.x, lp.y, lp.z + delta.y);
    }

    /// <summary>还在墙外时改去另一个入口。</summary>
    public void RetargetEntry(Vector3 foot, Vector3 via, Vector3 land, bool walk)
    {
        if (!CanReroute)
            return;
        _passFoot = foot;
        _passHoleVia = via;
        _passLand = land;
        _passWalk = walk;
        if (_passage == Passage.RunIn)
        {
            _passTo = ApproachPoint();
            _passVia = via;
        }
    }
    System.Func<bool> _passGate;

    /// <summary>在墙外的镇上（等着、跳下来、跑向洞口，或者离场时跑向窗户、跳上去），不含正在穿墙洞的那一下。</summary>
    public bool OutsideRoom => _passage == Passage.Wait || _passage == Passage.DropIn || _passage == Passage.RunIn
                               || _passage == Passage.RunOut || _passage == Passage.LeapUp;

    /// <summary>正在墙外跑向墙洞、或者正在跳过墙洞（进或出）。这段时间子类的状态机不运行。</summary>
    public bool Passing => _passage != Passage.None;

    void SetRoomPosition(Vector3 p) => transform.localPosition = new Vector3(p.x, Director.FloorY + p.y, p.z);

    /// <summary>
    /// 从墙外进场：在 start 出现，跑到洞外面的 foot，再穿过洞心 via 跳到房间里的 land（都是房间坐标：x、离地高度、z）。
    /// 跳过墙洞不受跳跃高度限制。要在 Init 之后调用（Init 把小人放在 land 并规划好了路，落地后接着走）。
    /// </summary>
    /// <param name="walk">洞开到了地面：不跳，直接跑进来。</param>
    public void EnterThroughHole(Vector3 start, Vector3 foot, Vector3 via, Vector3 land, float runSpeed, bool walk = false)
    {
        _passWalk = walk;
        _passFoot = foot;
        _passHoleVia = via;
        _passage = Passage.RunIn;
        _lane = Random.Range(-0.35f, 0.35f);
        _slotRadius = 0f;
        _passOutward = Vector3.zero;
        _atGate = false;
        _passFrom = start;
        _passTo = ApproachPoint();
        _passVia = via;
        _passLand = land;
        _passSpeed = Mathf.Max(0.3f, runSpeed);
        _passDone = null;
        _passGate = null;
        OffGrid = true;
        SetRoomPosition(start);
        FacePassage(foot - start);
        _state = null;
    }

    /// <summary>
    /// 从墙外小镇的刷新点进场：在 inside（窗户或屋檐后面）等 delay 秒，越过 apex 跳到地上的 ground，跑到洞外面的 foot，
    /// 再穿过洞心 via 跳到房间里的 land。drop 为 false（街口）时没有跳下来那一步，直接从 ground 跑。
    /// gate 不为空时，跑到 foot 之后要等它返回 true 才跳（洞还没撞开）。返回从现在到跑到 foot 大约要多少秒。
    /// </summary>
    public float EnterFromTown(Vector3 inside, Vector3 apex, Vector3 ground, bool drop, Vector3 foot, Vector3 via, Vector3 land,
                               float runSpeed, float delay, System.Func<bool> gate, bool walk = false)
    {
        EnterThroughHole(drop ? inside : ground, foot, via, land, runSpeed, walk);
        ground.y = Director.OutsideY;
        _passage = Passage.Wait;
        _passFoot = foot;
        _passHoleVia = via;
        _passGround = ground;
        _passApex = apex;
        _passDrop = drop;
        _passDelay = delay;
        _passGate = gate;
        _passGateWait = 0f;
        FacePassage(ground - inside);
        float dropTime = drop ? LeapSeconds(inside, apex, ground) : 0f;
        Vector3 run = foot - ground;
        run.y = 0f;
        return delay + dropTime + run.magnitude / _passSpeed;
    }

    /// <summary>从现在的位置穿过洞心 via 跳到墙外的 outside，落地后调用 done（一般是回收）。跳的过程中打不到它。</summary>
    public void LeaveThroughHole(Vector3 via, Vector3 outside, System.Action done, bool walk = false)
    {
        _passWalk = walk;
        FinishHop();
        Stop();
        _passage = Passage.LeapOut;
        _passFrom = new Vector3(Pos.x, Height, Pos.y);
        _passVia = via;
        {
            // 落在洞外时沿墙偏开一点，不和正往洞口跑的人落在同一个点上
            Vector3 outward = outside - via;
            outward.y = 0f;
            if (outward.sqrMagnitude > 1e-6f)
            {
                outward.Normalize();
                outside += new Vector3(outward.z, 0f, -outward.x) * Random.Range(-0.35f, 0.35f);
            }
        }
        _passTo = new Vector3(outside.x, Director.OutsideY, outside.z);
        outside = _passTo;
        _passT = 0f;
        _passTime = walk ? Mathf.Max(0.15f, Vector3.Distance(_passFrom, outside) / Mathf.Max(0.5f, speed)) : LeapSeconds(_passFrom, via, outside);
        _passDone = done;
        _outTown = false;
        OffGrid = true;
        if (_collider != null)
            _collider.enabled = false;
        FacePassage(outside - _passFrom);
        _state = null;
        if (walk) Play("Run", 0.1f, 1.4f);
        else Play("Jump", 0.05f, 1f / _passTime);
    }

    /// <summary>
    /// 紧跟在 LeaveThroughHole 之后调用：跳出墙洞后不直接消失，而是跑到镇上的 ground，
    /// climb 为 true 时再经过 apex 跳进窗户或跳上屋顶（inside），然后才回收。坐标都是房间坐标（x、离地高度、z）。
    /// </summary>
    public void ThenLeaveToTown(Vector3 ground, Vector3 apex, Vector3 inside, bool climb, float runSpeed)
    {
        if (_passage != Passage.LeapOut)
            return;
        _outTown = true;
        _outClimb = climb;
        _outGround = new Vector3(ground.x, Director.OutsideY, ground.z);
        _outApex = apex;
        _outInside = inside;
        _passSpeed = runSpeed;
    }

    static float LeapSeconds(Vector3 a, Vector3 via, Vector3 b) =>
        0.5f + 0.12f * Mathf.Max(0f, via.y - Mathf.Min(a.y, b.y));

    void FacePassage(Vector3 dir)
    {
        dir.y = 0f;
        if (dir.sqrMagnitude > 1e-6f)
            transform.localRotation = Quaternion.LookRotation(dir, Vector3.up);
    }

    void PassageTick(float dt)
    {
        if (_passage == Passage.Wait)
        {
            Play("Idle", 0.1f);
            _passDelay -= dt;
            if (_passDelay > 0f)
                return;
            if (!_passDrop)
            {
                _passage = Passage.RunIn;
                return;
            }
            _passage = Passage.DropIn;
            _passVia = _passApex;
            _passTo = _passGround;
            _passT = 0f;
            _passTime = LeapSeconds(_passFrom, _passVia, _passTo);
            _state = null;
            Play("Jump", 0.05f, 1f / _passTime);
            return;
        }
        if (_passage == Passage.RunIn)
        {
            // 墙外踩在镇上的地面上（不是房间地板的高度）
            Vector3 p = new Vector3(transform.localPosition.x, Director.OutsideY, transform.localPosition.z);
            Vector3 to = _passTo - p;
            to.y = 0f;
            float d = to.magnitude, step = _passSpeed * dt;
            Play("Run", 0.1f, 1.4f);
            if (d > step)
            {
                SetRoomPosition(p + to / d * step);
                FacePassage(to);
                return;
            }
            // 洞还没撞开：在洞外面等着。等太久（洞位作废了）就回收
            if (_passGate != null && !_passGate())
            {
                _atGate = true;
                Play("Idle", 0.15f);
                _passGateWait += dt;
                if (_passGateWait > 12f)
                {
                    _passage = Passage.None;
                    Director.Despawn(this);
                }
                return;
            }
            _atGate = false;
            _passage = Passage.LeapIn;
            // 从现在站的地方起跳（可能被别人挤开了一点）
            _passFrom = new Vector3(transform.localPosition.x, Director.OutsideY, transform.localPosition.z);
            _passTo = _passLand;
            if (!_passWalk)
                Sfx.Play("minion_leap", transform.position);
            _passT = 0f;
            _passTime = _passWalk ? Mathf.Max(0.15f, Vector3.Distance(_passFrom, _passTo) / _passSpeed) : LeapSeconds(_passFrom, _passVia, _passTo);
            FacePassage(_passTo - _passFrom);
            _state = null;
            if (!_passWalk)
                Play("Jump", 0.05f, 1f / _passTime);
            return;
        }
        if (_passage == Passage.RunOut)
        {
            Vector3 p = new Vector3(transform.localPosition.x, Director.OutsideY, transform.localPosition.z);
            Vector3 to = _passTo - p;
            to.y = 0f;
            float d = to.magnitude, step = _passSpeed * dt;
            Play("Run", 0.1f, 1.4f);
            if (d > step)
            {
                SetRoomPosition(p + to / d * step);
                FacePassage(to);
                return;
            }
            if (!_outClimb)
            {
                FinishLeaving();
                return;
            }
            _passage = Passage.LeapUp;
            _passFrom = new Vector3(_passTo.x, Director.OutsideY, _passTo.z);
            _passVia = _outApex;
            _passTo = _outInside;
            _passT = 0f;
            _passTime = LeapSeconds(_passFrom, _passVia, _passTo);
            FacePassage(_passTo - _passFrom);
            _state = null;
            Play("Jump", 0.05f, 1f / _passTime);
            return;
        }
        // 二次曲线，t = 0.5 时正好经过洞心
        _passT = Mathf.Min(1f, _passT + dt / _passTime);
        float t = _passT, u = 1f - t;
        if (_passWalk && _passage != Passage.DropIn && _passage != Passage.LeapUp)
        {
            // 洞开到了地面：贴着地直接跑过去
            SetRoomPosition(Vector3.Lerp(_passFrom, _passTo, t));
            Play("Run", 0.1f, 1.4f);
        }
        else
        {
            Vector3 c = 2f * _passVia - 0.5f * (_passFrom + _passTo);
            SetRoomPosition(u * u * _passFrom + 2f * u * t * c + t * t * _passTo);
        }
        if (_passT < 1f)
            return;
        if (_passage == Passage.DropIn)
        {
            // 从窗户或屋顶跳到了地上：接着跑向洞口
            _passage = Passage.RunIn;
            _passTo = ApproachPoint();
            _passVia = _passHoleVia;
            _squash = 1f;
            _state = null;
            return;
        }
        if (_passage == Passage.LeapOut && _outTown)
        {
            // 跳出了墙洞：接着跑向镇上的窗户或屋顶。这一段可以被打到（用户 2026-11-12：离场途中能被打倒，金币掉在墙外就掉在墙外）
            _passage = Passage.RunOut;
            _passTo = _outGround;
            if (_collider != null)
                _collider.enabled = true;
            if (!_passWalk)
                _squash = 1f;
            _state = null;
            return;
        }
        bool entering = _passage == Passage.LeapIn;
        _passage = Passage.None;
        _state = null;
        if (entering)
        {
            OffGrid = false;
            Height = _passTo.y;
            Pos = new Vector2(_passTo.x, _passTo.z);
            EntryHole = null;
            if (!_passWalk)
            {
                _squash = 1f;
                Sfx.Play("minion_land", transform.position);
            }
        }
        else
            FinishLeaving();
    }

    void FinishLeaving()
    {
        _passage = Passage.None;
        _outTown = false;
        _state = null;
        var done = _passDone;
        _passDone = null;
        done?.Invoke();
    }

    // ---------------------------------------------------------------- 受击

    /// <summary>跳到一半被打断（被打中、被回收）：直接落到这一跳的终点，不留在半空。</summary>
    void FinishHop()
    {
        if (!_hopping)
            return;
        _hopping = false;
        _state = null;
        Height = _hopTo.y;
        Pos = new Vector2(_hopTo.x, _hopTo.z);
        pathIndex++;
    }

    public void TakeSpellImpact(SpellImpact impact)
    {
        if (Dead || Director == null)
            return;
        FinishHop();
        Vector3 center = transform.position + Vector3.up * (1.2f * _baseScale);
        float damage = impact.DamageAt(Vector3.Distance(impact.Center, center));
        if (damage <= 0.01f)
            return;
        Vector3 away = Director.Room.InverseTransformVector(center - impact.Center);
        if (Friendly)
        {
            // 友军被玩家的法术打中：不掉血，但被打倒在地一会儿
            Knockdown(0f, new Vector2(away.x, away.z), FriendlyKnock, FriendlyDown);
            return;
        }
        ApplyHit(damage, new Vector2(away.x, away.z));
    }

    /// <summary>
    /// 受到一次伤害（法术、摔在地上、被别的小人砸到）：扣血、压扁、击退、站不稳；血没了就倒地。
    /// away 是把它推开的水平方向（房间坐标）。被抓着或在半空时会先脱手、落到地上。
    /// </summary>
    public void ApplyHit(float damage, Vector2 away)
    {
        if (Dead || Director == null)
            return;
        if (Friendly)
            damage = 0f;   // 友军不掉血，但照样被打得一歪、站不稳
        Health -= damage;
        if (_bar != null && !Friendly)
            _bar.Show(Health / maxHealth);
        _squash = 1f;
        if (away.sqrMagnitude < 1e-6f)
            away = Random.insideUnitCircle;
        lastHitDir = away.normalized;
        if (_passage != Passage.None)
        {
            // 还在墙外或正在跳过墙洞（玩家隔着洞打中了它）：只扣血，不击退、不打断；血没了就倒在原地
            if (Health > 0f)
            {
                if (Face != null)
                    Face.Flash(MinionExpression.Hit, 0.45f);
                return;
            }
        }
        else
        {
            _knock = lastHitDir * Mathf.Min(damage * knockbackPerDamage, maxKnockback);
            _knockSpeed = maxKnockback / 0.15f;
            stagger = staggerTime;
        }
        if (Health <= 0f)
        {
            Dead = true;
            _deadTime = 0f;
            Stop();
            if (Face != null)
                Face.SetBase(MinionExpression.KnockedOut);
            Play("Fall", 0.05f);
            Sfx.Play("minion_death", transform.position);
            OnDied();
            Director.OnMinionDied(this);
        }
        else
        {
            if (Face != null)
                Face.Flash(MinionExpression.Hit, 0.45f);
            Sfx.Play("minion_hit", transform.position);
            OnHit(damage);
        }
    }

    /// <summary>
    /// 被一阵风吹倒（风杖的蓄力）：受一次伤害，被猛地推出去 distance 米（0.2 秒内滑完，撞到家具或墙就停），
    /// 然后倒在地上 downTime 秒才爬起来。被抓着或在半空的不受影响。
    /// </summary>
    public void Knockdown(float damage, Vector2 away, float distance, float downTime)
    {
        Sfx.Play("minion_knockdown", transform.position);
        if (Dead || Director == null || _held || _thrown)
            return;
        if (_passage != Passage.None)
        {
            ApplyHit(damage, away);
            return;
        }
        FinishHop();
        ApplyHit(damage, away);
        if (Dead)
            return;
        Stop();
        _knock = lastHitDir * distance;
        _knockSpeed = distance / 0.2f;
        stagger = downTime;
        _state = null;
        Play("Fall", 0.05f);
        if (Face != null)
            Face.SetBase(MinionExpression.Dizzy);
        _pendingLanded = true;   // 爬起来时和摔晕之后一样走 OnLanded，回到正常状态
    }

    /// <summary>
    /// 被火车撞到：不扣血，但和被法术打中一样被撞开、站不稳、掉东西。
    /// to 是撞开后落脚的位置（车身外面）。
    /// </summary>
    public void BumpTo(Vector2 to, Vector2 pushDir)
    {
        if (Dead)
            return;
        lastHitDir = pushDir.normalized;
        Pos = to;
        _squash = 1f;
        _knock = pushDir.normalized * 0.2f;
        stagger = 0.6f;
        Stop();
        if (Face != null)
            Face.Flash(MinionExpression.Scared, 0.9f);
        OnHit(0f);
    }

    // ---------------------------------------------------------------- 被手抓、被扔、被拳头打

    /// <summary>被玩家的手抓住：跟着 anchor 走，腿乱蹬、身体扭动，AI 暂停。</summary>
    public void Grab(Transform anchor)
    {
        if (!CanBeGrabbed)
            return;
        Sfx.Play("vox_yelp", transform.position);
        FinishHop();
        Stop();
        OnGrabbed();
        _held = true;
        _thrown = false;
        _holdAnchor = anchor;
        _heldTime = 0f;
        OffGrid = true;
        stagger = 0f;
        _knock = Vector2.zero;
        if (_collider != null)
            _collider.enabled = false;
        if (Face != null)
            Face.SetBase(HeldFaces[Random.Range(0, HeldFaces.Length)]);
        _state = null;
        Play("Run", 0.05f, 2.4f);   // 腿乱蹬
    }

    void HeldTick(float dt)
    {
        if (_holdAnchor == null)
        {
            Release(Vector3.zero);
            return;
        }
        _heldTime += dt;
        Sfx.Hold(ref _struggleSfx, !_carried && !Dead, "vox_struggle", transform);
        if (_carried)
        {
            // 挂在鹅脚下：手举过头抓着鹅脚，身体垂在下面，轻轻前后左右晃
            float sx = Mathf.Sin(_heldTime * 6f) * 9f, sz = Mathf.Cos(_heldTime * 4.3f) * 7f;
            Vector3 cf = _holdAnchor.forward;
            cf.y = 0f;
            Quaternion cyaw = cf.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(cf.normalized) : transform.rotation;
            transform.rotation = cyaw * Quaternion.Euler(sx, 0f, sz);
            transform.position = _holdAnchor.position - transform.up * (HangLength * _baseScale);
            transform.localScale = Vector3.one * _baseScale;
            return;
        }
        // 抓的是身体中间；身体左右前后扭动
        float wx = Mathf.Sin(_heldTime * 17f) * 14f, wz = Mathf.Cos(_heldTime * 13f) * 14f;
        Vector3 f = _holdAnchor.forward;
        f.y = 0f;
        Quaternion yaw = f.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(-f.normalized) : transform.rotation;
        transform.rotation = yaw * Quaternion.Euler(wx, 0f, wz);
        transform.position = _holdAnchor.position - transform.up * (1.2f * _baseScale);
        transform.localScale = Vector3.one * _baseScale;
    }

    /// <summary>举过头的手到脚底的距离（小人自己的单位）：挂在鹅脚下时，手在挂点上。</summary>
    public const float HangLength = 2.4f;

    /// <summary>
    /// 挂到笨鹅脚下（anchor 是鹅脚的位置）。和被玩家抓住不同：手里的东西不掉，AI 只是暂停，放下来之后接着干。
    /// </summary>
    public void HangFrom(Transform anchor)
    {
        if (Dead || _held)
            return;
        FinishHop();
        Stop();
        _held = true;
        _carried = true;
        _thrown = false;
        _holdAnchor = anchor;
        _heldTime = Random.value * 10f;
        OffGrid = true;
        stagger = 0f;
        _knock = Vector2.zero;
        if (_collider != null)
            _collider.enabled = false;
        if (Face != null)
            Face.SetBase(MinionExpression.Scared);
        _state = null;
        Play("Run", 0.05f, 1.6f);   // 腿在半空乱蹬
        OnCarried(true);
    }

    /// <summary>
    /// 从鹅脚上放下或掉下来。velocity 是那一刻鹅的速度。落地时按下落的高度算伤害（见 <see cref="DropDamage"/>）。
    /// </summary>
    public void DropFromCarry(Vector3 velocity)
    {
        if (!Carried)
            return;
        _held = false;
        _carried = false;
        _holdAnchor = null;
        OnCarried(false);
        _dropFromY = transform.position.y;
        BeginFlight(velocity, false);
        _spinSpeed = 0f;                       // 直着掉下去，不翻跟头
        transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized, Vector3.up);
        if (Face != null)
            Face.SetBase(MinionExpression.Scared);
    }

    /// <summary>挂上鹅脚 / 离开鹅脚时调用：子类可以换手臂的姿势。</summary>
    protected virtual void OnCarried(bool on) { }

    /// <summary>
    /// 松手。velocity 是松手瞬间手的速度（世界坐标）：很慢就是轻轻放下，慢慢落到下面，不受伤；
    /// 否则按这个速度飞出去，落地时按落地速度受伤。
    /// </summary>
    public void Release(Vector3 velocity)
    {
        if (!_held)
            return;
        if (_carried)
        {
            DropFromCarry(velocity);
            return;
        }
        _held = false;
        _holdAnchor = null;
        BeginFlight(velocity * throwFactor, velocity.magnitude < gentleSpeed);
    }

    /// <summary>被拳头（或任何挥得够快的手）打中：沿 velocity 飞出去。</summary>
    public void Punch(Vector3 velocity, float damage)
    {
        if (Dead || _passage != Passage.None)
            return;
        if (Friendly)
        {
            // 友军被手或杖身敲到：不掉血、不飞出去，原地晕一会儿
            if (_held || _thrown)
                return;
            Vector3 push = Director.Room.InverseTransformVector(velocity);
            ApplyHit(0f, new Vector2(push.x, push.z));
            Stun(FriendlyStun);
            return;
        }
        if (_held)
        {
            if (_carried)
            {
                // 从鹅脚上被打下来：和被抓住一样，手里的东西掉了
                _carried = false;
                OnCarried(false);
                OnGrabbed();
            }
            _held = false;
            _holdAnchor = null;
        }
        else
        {
            FinishHop();
            Stop();
            OnGrabbed();
        }
        Vector3 away = Director.Room.InverseTransformVector(velocity);
        // 先结算这一拳的伤害（可能直接打死），再飞出去
        float hp = Health;
        Health -= damage;
        velocity *= throwFactor;
        if (_bar != null)
            _bar.Show(Mathf.Max(Health, 0f) / maxHealth);
        lastHitDir = new Vector2(away.x, away.z).sqrMagnitude > 1e-6f ? new Vector2(away.x, away.z).normalized : lastHitDir;
        BeginFlight(velocity, false);
        _squash = 1f;
        if (Face != null)
            Face.SetBase(MinionExpression.Hit);
        if (Health <= 0f && hp > 0f)
            Health = 0.01f;   // 留到落地时一起结算倒地，免得在半空消失
    }

    void BeginFlight(Vector3 velocity, bool gentle)
    {
        _thrown = true;
        _gentle = gentle;
        _velocity = gentle ? Vector3.zero : velocity;
        _flightTime = 0f;
        _bumped.Clear();
        OffGrid = true;
        stagger = 0f;
        _knock = Vector2.zero;
        if (_collider != null)
            _collider.enabled = false;
        _spinAxis = gentle ? Vector3.up : Vector3.Cross(Vector3.up, velocity).normalized;
        if (_spinAxis.sqrMagnitude < 0.5f)
            _spinAxis = Random.onUnitSphere;
        _spinSpeed = gentle ? 0f : Mathf.Clamp(velocity.magnitude * 180f, 200f, 900f);
        transform.localScale = Vector3.one * _baseScale;
        _state = null;
        if (gentle)
            Play("Idle", 0.1f);
        else
        {
            Play("Fall", 0.05f, 1.5f);
            if (Face != null)
                Face.SetBase(MinionExpression.Scared);
        }
    }

    void ThrownTick(float dt)
    {
        _flightTime += dt;
        Vector3 from = transform.position + Vector3.up * (0.5f * _baseScale);
        if (_gentle)
            _velocity = Vector3.down * Mathf.Min(1.2f, 0.4f + _flightTime * 3f);   // 轻放：慢慢飘下去
        else
            _velocity += Physics.gravity * dt;
        Vector3 step = _velocity * dt;
        // 砸到别的小人：两边都受伤，自己减速
        if (!_gentle)
            foreach (var other in Director.Active)
            {
                if (other == this || other.Dead || other.Held || _bumped.Contains(other))
                    continue;
                if ((other.BodyCenter - BodyCenter).sqrMagnitude > 0.13f * 0.13f)
                    continue;
                float rel = _velocity.magnitude;
                if (rel < 1.5f)
                    continue;
                _bumped.Add(other);
                Vector3 away = Director.Room.InverseTransformVector(_velocity);
                other.ApplyHit(rel * 3f, new Vector2(away.x, away.z));
                Sfx.Play("minion_bounce", transform.position);
                Health -= rel * 1.5f;
                _velocity *= 0.5f;
                break;
            }
        // 地板和桌面（RoomFloor）、墙（RoomSurface）、火车和门架（Default）
        int mask = SpellLayers.ProjectileAimMask;
        if (step.sqrMagnitude > 1e-8f && Physics.SphereCast(from, 0.03f, step.normalized, out RaycastHit hit, step.magnitude + 0.01f, mask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<Minion>() == null)
        {
            if (hit.normal.y > 0.5f)
            {
                Land(hit.point, _velocity.magnitude);
                return;
            }
            // 撞墙、撞火车、撞门架：弹回来，损失大部分速度
            _velocity = Vector3.Reflect(_velocity, hit.normal) * 0.35f;
            step = hit.normal * 0.02f;
        }
        transform.position += step;
        if (_spinSpeed > 0f)
            transform.rotation = Quaternion.AngleAxis(_spinSpeed * dt, _spinAxis) * transform.rotation;
        // 掉到地板以下（飞出了房间、下面没有地板）：就近落回能站的地方，找不到就算扔出去了
        float floorWorld = Director.FloorWorld(Vector2.zero).y;
        if (transform.position.y < floorWorld - 0.5f || _flightTime > 6f)
            Land(new Vector3(transform.position.x, floorWorld, transform.position.z), _velocity.magnitude);
    }

    SfxLoop _struggleSfx;

    void Land(Vector3 point, float impactSpeed)
    {
        _thrown = false;
        if (_collider != null)
            _collider.enabled = true;
        float height = Director.HeightOf(point);
        Vector2 room = Director.ToRoom(point);
        // 落点要是小人能站的地方；不是的话挪到最近的能站的地方，房间外面太远就算扔出去了
        int node = Director.Grid.NearestNode(room, height, 2.5f);
        if (node < 0)
            node = Director.Grid.NearestNode(room, 0f, 2.5f);
        if (node < 0)
        {
            Director.OnMinionDied(this);
            Director.Despawn(this);
            return;
        }
        OffGrid = false;
        Height = Director.Grid.NodeHeight(node);
        Vector2 at = Director.Grid.NodePos(node);
        Pos = (at - room).sqrMagnitude < 0.15f * 0.15f ? room : at;
        Vector3 f = transform.forward;
        f.y = 0f;
        transform.rotation = f.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(f.normalized) : Quaternion.identity;
        _state = null;
        float damage = _gentle ? 0f : Mathf.Max(0f, impactSpeed - safeImpactSpeed) * damagePerSpeed;
        if (!float.IsNaN(_dropFromY))
        {
            // 从鹅脚上掉下来的：按下落的高度算，不按速度
            damage = DropDamage(_dropFromY - point.y);
            _dropFromY = float.NaN;
            if (damage <= 0f && Health > 0.02f)
            {
                // 低空放下：稳稳落地，接着干
                _squash = 0.6f;
                OnLanded();
                return;
            }
        }
        if (_gentle && Health > 0.02f)
        {
            // 轻轻放下：没事，接着干
            _squash = 0.5f;
            OnLanded();
            return;
        }
        Vector3 away = Director.Room.InverseTransformVector(_velocity);
        Sfx.Play("minion_land_hard", transform.position);
        ApplyHit(Mathf.Max(damage, Health <= 0.02f ? 1f : 0f), new Vector2(away.x, away.z));
        if (!Dead)
        {
            // 摔晕了：晕一会儿再爬起来
            stagger = landedDaze;
            _knock = Vector2.zero;
            _state = null;
            Play("Dizzy", 0.1f);
            if (Face != null)
            {
                Face.SetBase(MinionExpression.Dizzy);
            }
            _pendingLanded = true;
        }
    }

    bool _pendingLanded;

    /// <summary>被抓住或被打飞的那一刻：子类放下手里的东西、让出车上的位置。</summary>
    protected virtual void OnGrabbed() { }
    /// <summary>落回地面、可以继续行动了：子类回到自己的起始状态。</summary>
    protected virtual void OnLanded() { }

    protected virtual void OnHit(float damage) { }
    protected virtual void OnDied() { }
    /// <summary>倒地之后每帧调用（例如在半空被打死的要继续落到地上）。</summary>
    protected virtual void OnDeadTick(float dt) { }
    /// <summary>被回收时（离开房间或倒地消失后）。</summary>
    public virtual void OnDespawn() { }
}
