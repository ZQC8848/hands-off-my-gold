using UnityEngine;

/// <summary>
/// 普通小偷：跑到矿车旁边 → 跳上车 → 从金币堆顶拿走一枚 → 跳下车 → 举着金币跑出房间，这枚金币就丢了。
/// 在车上或半空被法术打中会被打飞下车，手里的金币掉在地上（玩家可以捏回车里，拾荒者也会来捡）；
/// 落地后爬起来再去偷。在地上被打中和别的小人一样击退、站不稳。
/// 跳上、跳下和被打飞都是脚本控制的抛物线：终点每帧按矿车当前位置重新算，所以车在动也能落准。
/// 每个小偷进场时随机一顶帽子（也可能没有）和一种身体颜色。
/// </summary>
public class Thief : Minion
{
    public enum State { Approach, JumpOn, OnCart, JumpOff, Tumble, Flee, Leave }

    [Header("偷金币")]
    [Tooltip("跑向矿车和得手后逃跑的速度（米/秒）。")]
    public float approachSpeed = 0.9f, fleeSpeed = 1.2f;
    [Tooltip("离矿车多近可以起跳（米，水平距离）。")]
    public float jumpRange = 1f;
    [Tooltip("跳一次的时长（秒）和抛物线比两端高出多少（米）。")]
    public float jumpTime = 0.55f, jumpApex = 0.28f;
    [Tooltip("上车后多久拿到金币、一共在车上待多久（秒）。")]
    public float stealDelay = 0.6f, cartTime = 1f;
    [Tooltip("车上没有金币时最多等多久（秒），之后空手离开。")]
    public float patience = 8f;

    [Header("外形（由 MinionClipAuthor 填）")]
    public Material[] bodyMaterials;
    [Tooltip("可选的帽子（都挂在头上，进场时随机开一个，也可能一个都不开）。")]
    public GameObject[] hats;
    [Tooltip("举着金币时金币的位置（上胸骨骼下的一个空物体）。")]
    public Transform coinAnchor;

    public State Current { get; private set; }
    public bool Carrying => _coin != null;
    public override bool IgnoresTrain => OffGrid || Current == State.Approach;

    static readonly MinionExpression[] ApproachFaces = { MinionExpression.Sneaky, MinionExpression.EvilGrin, MinionExpression.Angry, MinionExpression.Calm };
    static readonly MinionExpression[] GloatFaces = { MinionExpression.Greedy, MinionExpression.Cool, MinionExpression.Gleeful };
    MinionExpression _approach;

    Coin _coin;
    int _seat = -1, _reserved = -1;
    float _timer, _repath, _arc;
    Vector3 _arcFrom, _arcTo;
    Vector2 _landing, _exit;
    SkinnedMeshRenderer _body;

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
        // 随机外形
        if (_body == null)
            foreach (var s in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (s.bones.Length > 0)
                {
                    _body = s;
                    break;
                }
        if (_body != null && bodyMaterials != null && bodyMaterials.Length > 0)
        {
            var mats = _body.sharedMaterials;
            mats[0] = bodyMaterials[Random.Range(0, bodyMaterials.Length)];
            _body.sharedMaterials = mats;
        }
        if (hats != null)
        {
            int pick = Random.Range(-1, hats.Length);   // -1：不戴帽子
            for (int i = 0; i < hats.Length; i++)
                if (hats[i] != null)
                    hats[i].SetActive(i == pick);
        }
        base.Init(director, position, scale);
        _approach = ApproachFaces[Random.Range(0, ApproachFaces.Length)];
        _coin = null;
        _seat = _reserved = -1;
        SetCarry(false);
        Enter(State.Approach);
    }

    void SetCarry(bool on)
    {
        if (Anim != null && Anim.layerCount > 1)
            Anim.SetLayerWeight(1, on ? 1f : 0f);
    }

    void Enter(State s)
    {
        Current = s;
        _timer = 0f;
        switch (s)
        {
            case State.Approach:
                OffGrid = false;
                speed = approachSpeed;
                _repath = 0f;
                if (Face != null) Face.SetBase(_approach);
                break;
            case State.JumpOn:
                Stop();
                OffGrid = true;
                _arc = 0f;
                _arcFrom = transform.position;
                Play("Jump", 0.05f, 1f / Mathf.Max(jumpTime, 0.1f));
                break;
            case State.OnCart:
                Play("Idle", 0.08f);
                _reserved = Director.Coins != null ? Director.Coins.ReserveTop(this) : -1;
                if (Face != null) Face.SetBase(MinionExpression.EvilGrin);
                break;
            case State.JumpOff:
                _arc = 0f;
                _arcFrom = transform.position;
                _landing = Director.LandingBeside(Pos, lastHitDir, 0.5f, preferAwayFromTrack: true);
                _arcTo = Director.FloorWorld(_landing);
                Director.ReleaseSeat(this);
                _seat = -1;
                Play("Jump", 0.05f, 1f / Mathf.Max(jumpTime, 0.1f));
                break;
            case State.Tumble:
                Stop();
                OffGrid = true;
                _arc = 0f;
                _arcFrom = transform.position;
                _landing = Director.LandingBeside(Pos, lastHitDir, 0.7f, preferAwayFromTrack: false);
                _arcTo = Director.FloorWorld(_landing);
                Play("Fall", 0.05f, 1.6f);
                break;
            case State.Flee:
            case State.Leave:
                OffGrid = false;
                speed = fleeSpeed;
                _repath = 0.5f;
                if (s == State.Leave && Face != null) Face.SetBase(MinionExpression.Sad);
                if (!Director.TryGetExit(Pos, Height, out _exit))
                    Director.Despawn(this);
                else
                    MoveTo(_exit);
                break;
        }
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        var wagon = Director.Wagon;
        switch (Current)
        {
            case State.Approach:
            {
                if (wagon == null || Director.Coins == null)
                {
                    Enter(State.Leave);
                    break;
                }
                // 车上没东西可偷：原地等，等太久就走
                if (Director.Coins.Count == 0)
                {
                    Stop();
                    Play("Idle");
                    if (_timer > patience)
                        Enter(State.Leave);
                    break;
                }
                Vector2 cart = Director.ToRoom(wagon.transform.position);
                _repath -= dt;
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.4f;
                    // 站到矿车侧面：两侧里挑离自己近、而且能站的一边
                    Vector3 r = Director.Room.InverseTransformDirection(wagon.transform.right);
                    Vector2 side = new Vector2(r.x, r.z).normalized;
                    Vector2 a = cart + side * 0.5f, b = cart - side * 0.5f;
                    Vector2 first = (a - Pos).sqrMagnitude <= (b - Pos).sqrMagnitude ? a : b, second = first == a ? b : a;
                    if (!TryMoveNear(first) && !TryMoveNear(second))
                        TryMoveNear(cart, 1.5f);
                }
                if (HasPath)
                {
                    Play("Run", 0.1f, runAnimSpeed * speed / fleeSpeed);
                    Advance(dt);
                }
                else
                {
                    Play("Idle", 0.1f);
                }
                if (Vector2.Distance(Pos, cart) <= jumpRange && Director.TryTakeSeat(this, out _seat))
                    Enter(State.JumpOn);
                break;
            }

            case State.JumpOn:
                if (FlyArc(dt, Director.SeatWorld(_seat)))
                    Enter(State.OnCart);
                break;

            case State.OnCart:
            {
                // 站位跟着矿车走，面朝车斗中间
                Vector3 seat = Director.SeatWorld(_seat);
                transform.position = seat;
                Vector3 look = wagon.transform.position - seat;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-4f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(look), turnSpeed * dt);
                if (_coin == null && _reserved >= 0 && _timer >= stealDelay)
                {
                    _coin = Director.Coins.TakeReserved(_reserved, this, coinAnchor);
                    _reserved = -1;
                    if (_coin != null)
                    {
                        _coin.transform.SetPositionAndRotation(coinAnchor.position, coinAnchor.rotation);
                        SetCarry(true);
                        if (Face != null) Face.SetBase(GloatFaces[Random.Range(0, GloatFaces.Length)]);
                    }
                }
                if (_timer >= cartTime || (_reserved < 0 && _coin == null && _timer >= stealDelay))
                    Enter(State.JumpOff);
                break;
            }

            case State.JumpOff:
                if (FlyArc(dt, _arcTo))
                {
                    Land();
                    Enter(_coin != null ? State.Flee : (Director.Coins != null && Director.Coins.Count > 0 ? State.Approach : State.Leave));
                }
                break;

            case State.Tumble:
                if (FlyArc(dt, _arcTo))
                {
                    Land();
                    stagger = 0.9f;          // 趴一会儿再爬起来
                    Enter(State.Approach);
                }
                break;

            case State.Flee:
            case State.Leave:
                _repath -= dt;
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.5f;
                    MoveTo(_exit);
                }
                if (!HasPath && Vector2.Distance(Pos, _exit) > 0.15f)
                {
                    Play("Idle");
                    break;
                }
                Play("Run", 0.1f, runAnimSpeed);
                if (Advance(dt))
                {
                    if (_coin != null)
                    {
                        _coin.Recycle();
                        _coin = null;
                        Director.OnCoinsStolen(this, 1);
                    }
                    Director.Despawn(this);
                }
                break;
        }
    }

    bool TryMoveNear(Vector2 p, float radius = 0.35f)
    {
        int node = Director.Grid.NearestNode(p, 0f, radius);
        return node >= 0 && !Director.Grid.IsTrack(node) && MoveTo(Director.Grid.NodePos(node));
    }

    /// <summary>沿抛物线飞向 to（世界坐标，可以每帧变）。到了返回 true。</summary>
    bool FlyArc(float dt, Vector3 to)
    {
        _arc = Mathf.Min(1f, _arc + dt / Mathf.Max(jumpTime, 0.05f));
        Vector3 p = Vector3.Lerp(_arcFrom, to, _arc);
        p.y += jumpApex * 4f * _arc * (1f - _arc);
        transform.position = p;
        Vector3 dir = to - _arcFrom;
        dir.y = 0f;
        if (dir.sqrMagnitude > 1e-4f && Current != State.Tumble)
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), turnSpeed * dt);
        return _arc >= 1f;
    }

    void Land()
    {
        OffGrid = false;
        Height = 0f;
        Pos = _landing;
    }

    void DropCoin()
    {
        if (_coin == null)
            return;
        Vector2 side = Random.insideUnitCircle.normalized * Random.Range(0.3f, 0.8f);
        _coin.Release(new Vector3(side.x, 1.4f, side.y), Random.insideUnitSphere * 10f);
        _coin = null;
        SetCarry(false);
    }

    void LetGo()
    {
        DropCoin();
        if (_reserved >= 0 && Director.Coins != null)
            Director.Coins.CancelReservation(this);
        _reserved = -1;
        Director.ReleaseSeat(this);
        _seat = -1;
    }

    protected override void OnGrabbed()
    {
        LetGo();
        Current = State.Approach;
    }

    protected override void OnLanded() => Enter(State.Approach);

    protected override void OnHit(float damage)
    {
        bool wasOffGrid = OffGrid;
        LetGo();
        if (wasOffGrid)
        {
            // 在车上或半空被打中：打飞下车，落地后再爬起来
            stagger = 0f;
            Enter(State.Tumble);
        }
        else
        {
            Stop();
            Enter(State.Approach);
        }
    }

    protected override void OnDied()
    {
        bool wasOffGrid = OffGrid;
        LetGo();
        if (wasOffGrid)
        {
            // 在半空被打死：继续落到地上
            Current = State.Tumble;
            _arc = 0f;
            _arcFrom = transform.position;
            _landing = Director.LandingBeside(Pos, lastHitDir, 0.7f, preferAwayFromTrack: false);
            _arcTo = Director.FloorWorld(_landing);
        }
    }

    protected override void OnDeadTick(float dt)
    {
        if (OffGrid && FlyArc(dt, _arcTo))
            Land();
    }

    public override void OnDespawn()
    {
        if (_coin != null)
        {
            _coin.Recycle();
            _coin = null;
        }
        if (_reserved >= 0 && Director.Coins != null)
            Director.Coins.CancelReservation(this);
        _reserved = -1;
        Director.ReleaseSeat(this);
        _seat = -1;
        SetCarry(false);
    }
}
