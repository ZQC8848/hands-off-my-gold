using UnityEngine;

/// <summary>
/// 普通小偷：跑到矿车旁边 → 跳上车 → 从金币堆顶拿走一枚 → 跳下车 → 举着金币跑出房间，这枚金币就丢了。
/// 在车上或半空被法术打中会被打飞下车，手里的金币掉在地上（玩家可以捏回车里，拾荒者也会来捡）；
/// 落地后爬起来再去偷。在地上被打中和别的小人一样击退、站不稳。
/// 跳上、跳下和被打飞都是脚本控制的抛物线：终点每帧按矿车当前位置重新算，所以车在动也能落准。
/// 每个小偷进场时随机一顶帽子（也可能没有）和一种身体颜色。
/// 大块头和飞毛腿也是这个组件，只是参数不同（各有预制体）：
///  - 大块头：慢、血厚、体型大，一次抱走 3 枚，占车上两个站位，落在车上时把矿车砸得一晃、震出几枚金币，有血条，很重；
///  - 飞毛腿：快、血少、体型略小，三四个一起来。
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
    [Tooltip("车上没有金币时最多等多久（秒），之后空手离开。只在没法闲逛的时候用（找不到能去的地方）。")]
    public float patience = 8f;
    [Tooltip("车上没有金币时在房间里闲逛：走路的速度（米/秒）、每次走多远（米）、走到之后停多久（秒）。")]
    public float wanderSpeed = 0.45f;
    public Vector2 wanderDistance = new Vector2(1f, 3.5f), wanderPause = new Vector2(0.8f, 2.5f);
    [Tooltip("一次拿走几枚（叠成一摞）。")]
    public int stealCount = 1;
    [Tooltip("在车上占几个站位。")]
    public int seatsNeeded = 1;
    [Tooltip("落在车上时把矿车砸得一晃，从金币堆顶震出这么多枚（0 = 不晃）。")]
    public int landShakeSpill;
    [Tooltip("不戴帽子的概率（有的小人必须戴，比如大块头的头盔，就设 0）。")]
    [Range(0f, 1f)] public float noHatChance = 0.17f;

    [Header("外形（由 MinionClipAuthor 填）")]
    public Material[] bodyMaterials;
    [Tooltip("可选的帽子（都挂在头上，进场时随机开一个，也可能一个都不开）。")]
    public GameObject[] hats;
    [Tooltip("举着金币时金币的位置（上胸骨骼下的一个空物体）。")]
    public Transform coinAnchor;
    [Tooltip("脚上的鞋（飞毛腿的跑鞋）。有鞋时跑得快；被打中但没倒时鞋会飞出去，之后用下面的慢速度。")]
    public GameObject[] shoes;
    [Tooltip("鞋被打掉之后的速度（米/秒）。")]
    public float barefootApproachSpeed = 0.9f, barefootFleeSpeed = 1.2f;

    public State Current { get; private set; }
    /// <summary>脚上还穿着鞋（没被打掉）。</summary>
    public bool HasShoes { get; private set; }
    float _shodApproach = -1f, _shodFlee, _shodAnim;
    SprintFx _sprintFx;
    public bool Carrying => _coins.Count > 0;
    public int CarriedCount => _coins.Count;
    public override bool IgnoresTrain => OffGrid || Current == State.Approach;

    static readonly MinionExpression[] ApproachFaces = { MinionExpression.Sneaky, MinionExpression.EvilGrin, MinionExpression.Angry, MinionExpression.Calm };
    static readonly MinionExpression[] GloatFaces = { MinionExpression.Greedy, MinionExpression.Cool, MinionExpression.Gleeful };
    MinionExpression _approach;

    readonly System.Collections.Generic.List<Coin> _coins = new();
    readonly System.Collections.Generic.List<int> _reservedIds = new();
    int _seat = -1;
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
            int pick = hats.Length == 0 || Random.value < noHatChance ? -1 : Random.Range(0, hats.Length);   // -1：不戴帽子
            for (int i = 0; i < hats.Length; i++)
                if (hats[i] != null)
                    hats[i].SetActive(i == pick);
        }
        // 鞋：每次进场都重新穿上，恢复快的速度
        if (_shodApproach < 0f)
        {
            _shodApproach = approachSpeed;
            _shodFlee = fleeSpeed;
            _shodAnim = runAnimSpeed;
        }
        approachSpeed = _shodApproach;
        fleeSpeed = _shodFlee;
        runAnimSpeed = _shodAnim;
        HasShoes = shoes != null && shoes.Length > 0;
        if (HasShoes)
            foreach (var shoe in shoes)
                shoe.SetActive(true);
        base.Init(director, position, scale);
        if (HasShoes && _sprintFx == null)
            _sprintFx = SprintFx.Create(transform);
        _approach = ApproachFaces[Random.Range(0, ApproachFaces.Length)];
        _coins.Clear();
        _reservedIds.Clear();
        _seat = -1;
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
                _wandering = false;
                speed = approachSpeed;
                _repath = 0f;
                Sfx.Play("vox_sneaky", transform.position);
                if (Face != null) Face.SetBase(_approach);
                break;
            case State.JumpOn:
                Stop();
                OffGrid = true;
                _arc = 0f;
                _arcFrom = transform.position;
                Sfx.Play(landShakeSpill > 0 ? Sfx.Or("vox_brute_grunt", "minion_leap") : "minion_leap", transform.position);
                Play("Jump", 0.05f, 1f / Mathf.Max(jumpTime, 0.1f));
                break;
            case State.OnCart:
                Play("Idle", 0.08f);
                _reservedIds.Clear();
                for (int i = 0; i < stealCount && Director.Coins != null; i++)
                {
                    int uid = Director.Coins.ReserveTop(this);
                    if (uid < 0)
                        break;
                    _reservedIds.Add(uid);
                }
                if (landShakeSpill > 0)
                {
                    Director.ShakeWagon(landShakeSpill);
                    Sfx.Play("brute_slam", transform.position);
                }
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
                if (s == State.Leave) Sfx.Play("vox_sad", transform.position);
                if (!StartFlee(out _exit))
                    Director.Despawn(this);
                break;
        }
    }

    bool _wandering;
    float _wanderWait, _wanderStuck;

    /// <summary>
    /// 没有金币可偷时闲逛：在同一连通块的地面格子里随机挑一个不太远的走过去，到了停一会儿再挑下一个。
    /// 连着好几秒都挑不到能去的地方，按原来的规矩等够 patience 就空手离开。
    /// </summary>
    void Wander(float dt)
    {
        if (!_wandering)
        {
            _wandering = true;
            _wanderWait = Random.Range(0f, 0.6f);
            _wanderStuck = 0f;
            speed = wanderSpeed;
            Stop();
            if (Face != null) Face.SetBase(MinionExpression.Calm);
        }
        if (HasPath && !Blocked)
        {
            Play("Run", 0.15f, runAnimSpeed * wanderSpeed / fleeSpeed);
            if (Advance(dt))
                _wanderWait = Random.Range(wanderPause.x, wanderPause.y);
            return;
        }
        if (Blocked)
            Stop();
        Play("Idle", 0.15f);
        _wanderWait -= dt;
        if (_wanderWait > 0f)
            return;
        var g = Director.Grid;
        int me = g.NearestNode(Pos, Height);
        for (int attempt = 0; attempt < 12 && me >= 0; attempt++)
        {
            int k = Random.Range(0, g.CellCount);
            if (!g.walkable[k] || g.region[k] != g.region[me])
                continue;
            float d = (g.Center(k) - Pos).magnitude;
            if (d < wanderDistance.x || d > wanderDistance.y)
                continue;
            if (MoveTo(g.Center(k)))
            {
                _wanderStuck = 0f;
                return;
            }
        }
        _wanderWait = 0.5f;
        _wanderStuck += 0.5f;
        if (_wanderStuck > patience)
            Enter(State.Leave);
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        // 速度感（灰尘和速度线）：穿着鞋、在地上跑的时候才有
        if (_sprintFx != null)
            _sprintFx.Set(HasShoes && !OffGrid && HasPath && (Current == State.Approach || Current == State.Flee || Current == State.Leave));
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
                // 车上没东西可偷：在房间里闲逛，等有金币了再去偷
                if (Director.Coins.Count == 0)
                {
                    Wander(dt);
                    break;
                }
                if (_wandering)
                {
                    _wandering = false;
                    speed = approachSpeed;
                    _repath = 0f;
                    if (Face != null) Face.SetBase(_approach);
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
                if (Vector2.Distance(Pos, cart) <= jumpRange && Director.TryTakeSeat(this, seatsNeeded, out _seat))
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
                if (_coins.Count == 0 && _reservedIds.Count > 0 && _timer >= stealDelay)
                {
                    foreach (int uid in _reservedIds)
                    {
                        var c = Director.Coins.TakeReserved(uid, this, coinAnchor);
                        if (c == null)
                            continue;
                        // 一摞：每枚往上叠一个厚度
                        c.transform.SetPositionAndRotation(coinAnchor.position + coinAnchor.up * (Coin.Thickness * 1.05f * _coins.Count), coinAnchor.rotation);
                        _coins.Add(c);
                    }
                    _reservedIds.Clear();
                    if (_coins.Count > 0)
                    {
                        SetCarry(true);
                        Sfx.Play("thief_take_coin", coinAnchor.position);
                        Sfx.Play("vox_gloat", transform.position);
                        if (Face != null) Face.SetBase(GloatFaces[Random.Range(0, GloatFaces.Length)]);
                    }
                }
                if (_timer >= cartTime || (_reservedIds.Count == 0 && _coins.Count == 0 && _timer >= stealDelay))
                    Enter(State.JumpOff);
                break;
            }

            case State.JumpOff:
                if (FlyArc(dt, _arcTo))
                {
                    Land();
                    Enter(_coins.Count > 0 ? State.Flee : (Director.Coins != null && Director.Coins.Count > 0 ? State.Approach : State.Leave));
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
                if (FleeTrapped(dt, ref _exit, fleeSpeed))
                    break;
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
                    if (ExitGone())
                        break;
                    // 金币还拿在手上，跟着它一起跳出墙洞，回收时（OnDespawn）才收走
                    if (_coins.Count > 0)
                        Director.OnCoinsStolen(this, _coins.Count);
                    Director.Exit(this);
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
        if (_coins.Count == 0)
            return;
        foreach (var c in _coins)
        {
            Vector2 side = Random.insideUnitCircle.normalized * Random.Range(0.3f, 0.8f);
            c.Release(new Vector3(side.x, 1.4f, side.y), Random.insideUnitSphere * 10f);
        }
        _coins.Clear();
        SetCarry(false);
    }

    void LetGo()
    {
        DropCoin();
        if (_reservedIds.Count > 0 && Director.Coins != null)
            Director.Coins.CancelReservation(this);
        _reservedIds.Clear();
        Director.ReleaseSeat(this);
        _seat = -1;
    }

    protected override void OnGrabbed()
    {
        LetGo();
        Current = State.Approach;
    }

    protected override void OnLanded() => Enter(State.Approach);

    /// <summary>挂在鹅脚下时双手举过头（和举金币是同一个姿势）。</summary>
    protected override void OnCarried(bool on)
    {
        SetCarry(on || _coins.Count > 0);
        if (on && _sprintFx != null)
            _sprintFx.Set(false);
    }

    /// <summary>
    /// 鞋被打掉：两只鞋各变成一个会翻滚的小物件飞出去（几秒后消失），自己从此按光脚的速度跑。
    /// </summary>
    void KickOffShoes()
    {
        if (!HasShoes)
            return;
        Sfx.Play("shoes_off", transform.position);
        HasShoes = false;
        if (_sprintFx != null)
            _sprintFx.Set(false);
        int debris = LayerMask.NameToLayer("Debris");
        foreach (var shoe in shoes)
        {
            // 先摆好位置再加刚体（项目关了 autoSyncTransforms）
            var flying = Instantiate(shoe, shoe.transform.position, shoe.transform.rotation);
            flying.transform.localScale = shoe.transform.lossyScale;
            flying.name = "LooseShoe";
            float size = 0.46f * transform.lossyScale.y;
            foreach (var t in flying.GetComponentsInChildren<Transform>())
                if (debris >= 0)
                    t.gameObject.layer = debris;
            var col = flying.AddComponent<BoxCollider>();
            col.size = new Vector3(0.3f, 0.3f, 0.46f) * transform.lossyScale.y / Mathf.Max(flying.transform.lossyScale.y, 1e-4f);
            col.center = new Vector3(0f, 0.15f, 0.09f) * transform.lossyScale.y / Mathf.Max(flying.transform.lossyScale.y, 1e-4f);
            var rb = flying.AddComponent<Rigidbody>();
            rb.mass = 0.05f;
            rb.position = flying.transform.position;
            rb.rotation = flying.transform.rotation;
            Vector2 side = Random.insideUnitCircle.normalized * Random.Range(0.6f, 1.3f);
            rb.linearVelocity = new Vector3(side.x, Random.Range(1.6f, 2.4f), side.y);
            rb.angularVelocity = Random.insideUnitSphere * 14f;
            Destroy(flying, 6f);
            shoe.SetActive(false);
        }
        approachSpeed = barefootApproachSpeed;
        fleeSpeed = barefootFleeSpeed;
        runAnimSpeed = 1.5f;
    }

    protected override void OnHit(float damage)
    {
        bool wasOffGrid = OffGrid;
        KickOffShoes();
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
        KickOffShoes();
        LetGo();
        if (wasOffGrid && !OutsideRoom)
        {
            // 在半空被打死：继续落到地上（在墙外被打倒的就倒在墙外，不飞回房间）
            Current = State.Tumble;
            _arc = 0f;
            _arcFrom = transform.position;
            _landing = Director.LandingBeside(Pos, lastHitDir, 0.7f, preferAwayFromTrack: false);
            _arcTo = Director.FloorWorld(_landing);
        }
    }

    protected override void OnDeadTick(float dt)
    {
        if (OffGrid && !OutsideRoom && FlyArc(dt, _arcTo))
            Land();
    }

    public override void OnDespawn()
    {
        foreach (var c in _coins)
            c.Recycle();
        _coins.Clear();
        if (_reservedIds.Count > 0 && Director.Coins != null)
            Director.Coins.CancelReservation(this);
        _reservedIds.Clear();
        Director.ReleaseSeat(this);
        _seat = -1;
        SetCarry(false);
    }
}
