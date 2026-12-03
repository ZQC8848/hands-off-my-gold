using UnityEngine;

/// <summary>
/// 雇佣兵·冲锋手（友军，只在商店里买）：平时待在矿车旁边，一看到抱着金币的敌人（得手逃跑的小偷、袋子里有金币的拾荒者）
/// 就低着头全速冲过去，用头顶把它撞倒。被撞的敌人倒地、金币掉在地上；冲锋手自己也晕 1.5 秒。
/// 他只管把金币从敌人手里撞下来，不负责捡（那是收集者或者玩家的事）。不追出房间，不上车，不会被法术、炸药打到。
/// 穿着飞毛腿的跑鞋，戴消防帽。
/// </summary>
public class Charger : Minion
{
    public enum State { Guard, Charge, Dazed }

    [Header("冲锋")]
    [Tooltip("冲锋的速度（米/秒）。得手的小偷逃跑是 1.2，要明显比它快。")]
    public float chargeSpeed = 2.6f;
    [Tooltip("平时跟车的速度（米/秒）和站在矿车侧面多远（米）。")]
    public float followSpeed = 1.3f, followDistance = 0.9f;
    [Tooltip("多远之内的目标才去追（米，水平距离）。")]
    public float noticeRange = 6f;
    [Tooltip("头顶到目标多近算撞上（米，水平距离）。")]
    public float hitRange = 0.3f;
    [Tooltip("撞一下的伤害（玩家火球的 0.25 倍）、把目标撞出去多远（米）、目标倒地多久（秒）。")]
    public float damage = 5f, knockDistance = 1.8f, targetDown = 1.5f;
    [Tooltip("撞完一次之后，下一次有这么大的概率换一个目标（不再撞刚撞过的那个）。只剩它一个时还是撞它。")]
    [Range(0f, 1f)] public float switchChance = 0.8f;
    [Tooltip("撞完自己晕多久（秒）。")]
    public float selfDaze = 1.5f;
    [Tooltip("冲锋时身体往前倾多少度（低着头用头顶）、倾过去和直起来的快慢（度/秒）。")]
    public float leanAngle = 62f, leanSpeed = 420f;

    public State Current { get; private set; }
    public override bool Friendly => true;

    Minion _target;
    float _timer, _repath, _lean;
    Transform _armature;
    Quaternion _armatureRest;
    SprintFx _sprintFx;

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
        base.Init(director, position, scale);
        AllyLook.Apply(this);
        if (_armature == null)
        {
            // 整副骨架的根：往前倾的时候转它（动画只动它下面的骨头）
            _armature = transform.Find("Armature");
            if (_armature != null)
                _armatureRest = _armature.localRotation;
        }
        if (_sprintFx == null)
            _sprintFx = SprintFx.Create(transform);
        _lean = 0f;
        _target = null;
        Enter(State.Guard);
    }

    // 被玩家打到：冲锋作废，起来之后回去待命
    protected override void OnHit(float damage) { if (Current != State.Guard) Enter(State.Guard); }
    protected override void OnLanded() => Enter(State.Guard);

    protected override bool HoldsLine => Current == State.Charge;

    void Enter(State s)
    {
        Current = s;
        _timer = 0f;
        _repath = 0f;
        switch (s)
        {
            case State.Guard:
                speed = followSpeed;
                _target = null;
                if (Face != null) Face.SetBase(MinionExpression.Calm);
                break;
            case State.Charge:
                speed = chargeSpeed;
                Sfx.Play("charger_charge", transform.position);
                if (Face != null) Face.SetBase(MinionExpression.AngryShout);
                break;
            case State.Dazed:
                Stop();
                _target = null;
                Play("Dizzy", 0.08f);
                if (Face != null) Face.SetBase(MinionExpression.Dizzy);
                break;
        }
    }

    /// <summary>抱着金币、在地上跑的敌人才值得撞。</summary>
    static bool Carrier(Minion m)
    {
        if (m == null || m.Friendly || m.Dead || m.Passing || m.Held || m.OffGrid)
            return false;
        if (m is Thief t)
            return t.Carrying && t.Current == Thief.State.Flee;
        if (m is Scavenger s)
            return s.Carried > 0;
        return false;
    }

    /// <summary>没有人抱着金币时也撞的：在地上站着、跑着的敌人（躺在地上的不撞，免得追着同一个打）。</summary>
    static bool Loiterer(Minion m)
        => m != null && !m.Friendly && !m.Dead && !m.Passing && !m.Held && !m.OffGrid && !m.Down;

    bool _targetCarries;

    bool TargetValid() => _targetCarries ? Carrier(_target) : Loiterer(_target);

    /// <summary>先找抱着金币的；一个都没有，再找没抱金币的敌人（用户 2026-11-12）。</summary>
    Minion PickTarget()
    {
        // 刚撞过的那个大概率先放过，去撞别的；别的一个都没有再回头撞它
        Minion skip = _avoidLast ? _lastHit : null;
        var t = PickTarget(true, skip);
        _targetCarries = t != null;
        if (t == null) t = PickTarget(false, skip);
        if (t == null && skip != null)
        {
            t = PickTarget(true, null);
            _targetCarries = t != null;
            if (t == null) t = PickTarget(false, null);
        }
        return t;
    }

    Minion _lastHit;
    bool _avoidLast;

    Minion PickTarget(bool carriers, Minion skip = null)
    {
        Minion best = null;
        float bestD = noticeRange;
        var grid = Director.Grid;
        int me = grid.NearestNode(Pos, Height);
        foreach (var m in Director.Active)
        {
            if (m == skip || (carriers ? !Carrier(m) : !Loiterer(m)))
                continue;
            float d = Vector2.Distance(m.Pos, Pos);
            if (d >= bestD)
                continue;
            // 走不到的不追（隔着不连通的区域）
            int node = grid.NearestNode(m.Pos, m.Height);
            if (me < 0 || node < 0 || grid.region[node] != grid.region[me])
                continue;
            bestD = d;
            best = m;
        }
        return best;
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        bool charging = false;
        switch (Current)
        {
            case State.Guard:
                _repath -= dt;
                if (_repath <= 0f)
                {
                    var t = PickTarget();
                    if (t != null)
                    {
                        _target = t;
                        Enter(State.Charge);
                        break;
                    }
                }
                Follow(dt);
                break;

            case State.Charge:
            {
                // 正追着一个没抱金币的，这时候有人抱着金币跑了：改去撞抱金币的
                if (!_targetCarries && _timer > 0.3f)
                {
                    var carrier = PickTarget(true, _avoidLast ? _lastHit : null);
                    if (carrier != null) { _target = carrier; _targetCarries = true; _repath = 0f; }
                }
                if (!TargetValid())
                {
                    // 目标没了（金币掉了、被别人打倒了、跳出墙洞了）：换一个，没有就回去
                    _target = PickTarget();
                    if (_target == null)
                    {
                        Enter(State.Guard);
                        break;
                    }
                }
                _repath -= dt;
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.2f;   // 目标在跑，勤一点重新规划
                    if (!MoveTo(_target.Pos, _target.Height))
                    {
                        Enter(State.Guard);
                        break;
                    }
                }
                charging = true;
                Play("Run", 0.08f, runAnimSpeed * 1.4f);
                Advance(dt);
                float dist = Vector2.Distance(Pos, _target.Pos);
                if (dist <= hitRange && !Hopping && Mathf.Abs(Height - _target.Height) < 0.2f)
                {
                    Sfx.Play("charger_headbutt", transform.position);
                    Vector2 away = _target.Pos - Pos;
                    if (away.sqrMagnitude < 1e-6f)
                    {
                        Vector3 f = Director.Room.InverseTransformDirection(transform.forward);
                        away = new Vector2(f.x, f.z);
                    }
                    _target.Knockdown(damage, away, knockDistance, targetDown);   // 倒地、金币掉在地上
                    _lastHit = _target;
                    _avoidLast = Random.value < switchChance;
                    Pop();
                    Enter(State.Dazed);
                }
                break;
            }

            case State.Dazed:
                if (_timer >= selfDaze)
                    Enter(State.Guard);
                break;
        }
        // 冲锋时低着头：整副骨架往前倾，撞完马上直起来
        _leanTarget = charging ? leanAngle : 0f;
        if (_sprintFx != null)
            _sprintFx.Set(charging && HasPath);
    }

    /// <summary>平时：走到矿车侧面自己的位置，到了就站着。</summary>
    void Follow(float dt) => FollowWagonSide(dt, followDistance, followSpeed);

    float _leanTarget;

    /// <summary>
    /// 前倾要在动画之后做：Animator 每帧都会把骨架的根写回去，在 Update 里转它会被盖掉。
    /// 晕着、被硬直的时候 Tick 不跑，这里照样把身体慢慢直起来。
    /// </summary>
    void LateUpdate()
    {
        if (Current != State.Charge)
            _leanTarget = 0f;
        _lean = Mathf.MoveTowards(_lean, _leanTarget, leanSpeed * Time.deltaTime);
        if (_armature != null && _lean > 0.01f)
            _armature.localRotation = Quaternion.Euler(_lean, 0f, 0f) * _armatureRest;
    }

    public override void OnDespawn()
    {
        if (_armature != null)
            _armature.localRotation = _armatureRest;
        if (_sprintFx != null)
            _sprintFx.Set(false);
    }
}
