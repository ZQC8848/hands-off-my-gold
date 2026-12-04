using UnityEngine;

/// <summary>
/// 拾荒者：不上车，只捡散落在地上的金币（站点撒出来的、玩家扔偏的、被炸出来的）。
/// 流程：从房间边缘进场 → 找最近的一枚没人要的金币并预约 → 走过去 → 下蹲捡起来放进麻袋 → 一半的概率带着金币跑向最近的边缘离开，
/// 一半的概率继续找下一枚：地上有就直接过去；没有就闲逛，闲逛时一看到金币就过去，逛满时间还没有就离开。带出房间的金币就丢了。
/// 麻袋一开始是空的，捡到几枚袋口就露出几枚（最多三枚）。被法术打中会把麻袋里的金币全掉在地上；
/// 刚进场时地上没有金币就等一会儿，再没有就空手离开。
/// </summary>
public class Scavenger : Minion
{
    public enum State { Seek, GoToCoin, PickUp, Wander, Flee, Leave }

    [Header("拾荒")]
    [Tooltip("摸向金币时的速度和得手后逃跑的速度（米/秒）。摸过去要慢，给玩家反应时间。")]
    public float sneakSpeed = 0.6f, fleeSpeed = 1.1f;
    [Tooltip("麻袋最多装几枚，装满就走。")]
    public int capacity = 5;
    [Tooltip("每捡到一枚之后，直接带着金币离开的概率；其余情况继续找下一枚。")]
    [Range(0f, 1f)] public float leaveChance = 0.5f;
    [Tooltip("想继续找但地上没有金币时，最多闲逛多久（秒）。闲逛时一看到金币就过去，逛满还没有就离开。")]
    public float wanderTime = 10f;
    [Tooltip("闲逛时的速度（米/秒）和每次走多远（米）。")]
    public float wanderSpeed = 0.4f, wanderRadius = 1.2f;
    [Tooltip("离金币多近算走到了（米）。")]
    public float reach = 0.1f;
    [Tooltip("下蹲动画里手碰到金币的时刻和动画总长（秒）。")]
    public float grabTime = 0.3f, pickUpLength = 0.62f;
    [Tooltip("地上没有金币时最多等多久（秒），之后空手离开。")]
    public float patience = 4f;   // 原来 6；等的时候现在会往房间里溜达，不再贴着墙干站（2026-12-04）
    [Tooltip("金币比自己高出这么多以内（米）也够得着：落在碎块、洞的下沿、矮东西边上的金币。")]
    public float reachUp = 0.45f;
    [Tooltip("走到金币旁边却一直捡不到，超过这么久（秒）就放弃这一枚，这么久之内（秒）不再选它。")]
    public float giveUpAfter = 2f, avoidSeconds = 8f;

    public State Current { get; private set; }
    public int Carried { get; private set; }

    Coin _target, _avoid;
    float _avoidUntil, _stuckFor;
    // 诊断（开发版）：在同一个地方停了多久
    Vector2 _lastPos;
    float _stillFor, _stillLogged;
    Vector2 _exit;
    float _wanderPause;
    readonly System.Collections.Generic.List<GameObject> _sackCoins = new();
    float _timer, _repath;
    bool _grabbed;
    // 得手之后的表情：金币眼、墨镜、坏笑里随机一个
    static readonly MinionExpression[] Gloat = { MinionExpression.Greedy, MinionExpression.Cool, MinionExpression.EvilGrin };
    MinionExpression _gloat = MinionExpression.Greedy;
    // 进场后（还没拿到金币）的表情：每个拾荒者进场时随机一个
    static readonly MinionExpression[] Approach = { MinionExpression.Sneaky, MinionExpression.Surprised, MinionExpression.EvilGrin, MinionExpression.Calm, MinionExpression.Angry };
    MinionExpression _approach = MinionExpression.Sneaky;

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
        base.Init(director, position, scale);
        Carried = 0;
        _target = null;
        _avoid = null;
        _stillFor = _stillLogged = 0f;
        _lastPos = position;
        _approach = Approach[Random.Range(0, Approach.Length)];
        if (Anim != null && Anim.layerCount > 1)
            Anim.SetLayerWeight(1, 1f);   // 右手一直拽着麻袋
        if (_sackCoins.Count == 0)
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("SackCoin"))
                    _sackCoins.Add(t.gameObject);
        _sackCoins.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        RefreshSack();
        Enter(State.Seek);
    }

    void Enter(State s)
    {
        Current = s;
        _timer = 0f;
        switch (s)
        {
            case State.Seek:
                Stop();
                Play("Idle");
                speed = wanderSpeed;
                _wanderPause = 0.2f;
                if (Face != null) Face.SetBase(Carried > 0 ? _gloat : _approach);
                break;
            case State.GoToCoin:
                speed = sneakSpeed;
                _stuckFor = 0f;
                if (Face != null) Face.SetBase(Carried > 0 ? _gloat : _approach);
                break;
            case State.Wander:
                Stop();
                speed = wanderSpeed;
                _wanderPause = 0f;
                _repath = 0f;
                if (Face != null) Face.SetBase(_gloat);
                break;
            case State.PickUp:
                Stop();
                _grabbed = false;
                Play("PickUp", 0.05f);
                break;
            case State.Flee:
            case State.Leave:
                speed = fleeSpeed;
                if (Face != null) Face.SetBase(s == State.Flee ? _gloat : MinionExpression.Sad);
                _repath = 0.5f;
                if (!StartFlee(out _exit))    // 走不通（被火车临时挡住）就等下一次重新规划
                    Director.Despawn(this);   // 没有出口（也没有墙洞的玩法），直接消失
                break;
        }
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        Diagnose(dt);
        switch (Current)
        {
            case State.Seek:
                if (TryPickTarget())
                    Enter(State.GoToCoin);
                else if (_timer > patience)
                    Enter(Carried > 0 ? State.Flee : State.Leave);
                else
                    Stroll(dt);   // 等金币的时候往房间里溜达，不贴着墙干站
                break;

            case State.GoToCoin:
                if (!TargetValid())
                {
                    // 金币没了（被别人抢先、被玩家捏走、超时消失）
                    ReleaseTarget();
                    Enter(Carried > 0 ? State.Wander : State.Seek);
                    break;
                }
                // 金币可能还在滚，隔一会儿重新规划一次
                _repath -= dt;
                Vector2 coinPos = Director.ToRoom(_target.transform.position);
                float coinHeight = Director.HeightOf(_target.transform.position);
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.5f;
                    if (!MoveTo(coinPos, coinHeight))
                    {
                        ReleaseTarget();
                        Enter(Carried > 0 ? State.Wander : State.Seek);
                        break;
                    }
                }
                bool arrived = Advance(dt);
                // 真的在走才播跑步；到了头、被挡住的时候站着（以前原地也播跑步，看上去像卡住了脚）
                if (!arrived && !Blocked) Play("Run", 0.1f, runAnimSpeed * speed / fleeSpeed);
                else if (!Hopping) Play("Idle", 0.15f);
                // 走到了；或者金币在走不进去的地方（立柱脚下、家具边上），走到最近处伸手够
                float dist = Vector2.Distance(Pos, coinPos);
                // 高度要够得着：金币在桌上、自己还在桌子底下不算；但比自己高出 reachUp 以内的（落在碎块、洞的下沿上的）伸手就能拿
                float up = coinHeight - Height;
                bool sameLevel = !Hopping && up > -0.2f && up < reachUp;
                if (sameLevel && (dist <= reach + 0.05f || (arrived && dist <= MinionDirector.CoinReach + 0.1f)))
                {
                    Enter(State.PickUp);
                    break;
                }
                // 到了旁边却一直捡不到（太高、太远）：过一会儿放弃这一枚，一段时间内不再选它，免得一直占着
                _stuckFor = arrived || Blocked ? _stuckFor + dt : 0f;
                if (_stuckFor > giveUpAfter)
                {
                    if (Debug.isDebugBuild)
                        Debug.Log($"[Scavenger] 走到金币旁边捡不到，放弃：离金币 {dist:F2} m，金币高 {coinHeight:F2}，自己高 {Height:F2}，被挡 {Blocked}");
                    _avoid = _target;
                    _avoidUntil = Time.time + avoidSeconds;
                    _target.skipUntil = _avoidUntil;   // 别的拾荒者也先别来，也不为它派新的
                    ReleaseTarget();
                    Enter(Carried > 0 ? State.Wander : State.Seek);
                }
                break;

            case State.PickUp:
                if (!_grabbed && _timer >= grabTime)
                {
                    _grabbed = true;
                    if (TargetValid())
                    {
                        Sfx.Play("sack_coin_in", transform.position);
                        _target.Recycle();
                        Carried++;
                        RefreshSack();
                        // 拿到金币的那一刻换成得意的表情，一直保持到逃出房间
                        _gloat = Gloat[Random.Range(0, Gloat.Length)];
                        if (Face != null) Face.SetBase(_gloat);
                    }
                    _target = null;
                }
                if (_timer >= pickUpLength)
                {
                    if (Carried == 0)
                        Enter(State.Seek);                       // 金币在伸手之前没了
                    else if (Carried >= capacity || Random.value < leaveChance)
                        Enter(State.Flee);                       // 见好就收
                    else
                        Enter(State.Wander);                     // 继续找：地上有就马上过去，没有就闲逛，逛满时间还没有就离开
                }
                break;

            case State.Wander:
                // 闲逛时一直留意地上：一有能拿的金币就立刻过去；逛满时间还没有就离开
                _repath -= dt;
                if (_repath <= 0f)
                {
                    _repath = 0.3f;
                    if (TryPickTarget())
                    {
                        Enter(State.GoToCoin);
                        break;
                    }
                }
                if (_timer >= wanderTime)
                {
                    Enter(State.Flee);
                    break;
                }
                Stroll(dt);
                break;

            case State.Flee:
            case State.Leave:
                // 火车在动，隔一会儿重新规划；被挡住或者暂时没有路就原地等
                if (FleeTrapped(dt, ref _exit, fleeSpeed))
                    break;
                _repath -= dt;
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.5f;
                    MoveTo(_exit);
                }
                if (!HasPath)
                {
                    if (Vector2.Distance(Pos, _exit) > 0.15f)
                    {
                        Play("Idle");
                        break;
                    }
                }
                Play("Run", 0.1f, runAnimSpeed * speed / fleeSpeed);
                if (Advance(dt))
                {
                    if (ExitGone())
                        break;
                    if (Carried > 0)
                        Director.OnCoinsStolen(this, Carried);
                    Carried = 0;
                    RefreshSack();
                    Director.Exit(this);
                }
                break;
        }
    }

    /// <summary>
    /// 溜达一步：走一小段、停一下、再挑下一个地方。挑的时候试几个随机的点，取离墙最远的那个能走到的
    /// （以前只试一个，落在墙外就原地等，在墙边会站一下挪一下地抖）。
    /// </summary>
    void Stroll(float dt)
    {
        if (HasPath)
        {
            Play("Run", 0.15f, runAnimSpeed * speed / fleeSpeed);
            if (Advance(dt) || Blocked)
            {
                Stop();
                _wanderPause = Random.Range(0.6f, 1.6f);
            }
            return;
        }
        Play("Idle", 0.15f);
        _wanderPause -= dt;
        if (_wanderPause > 0f)
            return;
        var room = Director.track != null ? Director.track.Room : null;
        Vector2 best = default;
        float bestWall = -1f;
        for (int i = 0; i < 6; i++)
        {
            Vector2 to = Pos + Random.insideUnitCircle.normalized * Random.Range(0.4f, wanderRadius);
            if (!Director.Grid.Walkable(to))
                continue;
            float wall = room != null ? NightMarket.WallDistance(room, to) : 1f;
            if (wall > bestWall) { bestWall = wall; best = to; }
        }
        if (bestWall < 0f || !MoveTo(best))
            _wanderPause = 0.3f;
    }

    /// <summary>诊断（只在开发版）：在同一个地方停了 3 秒以上就记一行，之后每 3 秒再记一次。</summary>
    void Diagnose(float dt)
    {
        if (!Debug.isDebugBuild)
            return;
        if ((Pos - _lastPos).sqrMagnitude > 0.05f * 0.05f || Current == State.PickUp)
        {
            _lastPos = Pos;
            _stillFor = 0f;
            _stillLogged = 0f;
            return;
        }
        _stillFor += dt;
        if (_stillFor - _stillLogged < 3f)
            return;
        _stillLogged = _stillFor;
        string coin = "没有目标";
        if (_target != null)
        {
            Vector2 cp = Director.ToRoom(_target.transform.position);
            coin = $"目标金币离 {Vector2.Distance(Pos, cp):F2} m、高 {Director.HeightOf(_target.transform.position):F2}";
        }
        var room = Director.track != null ? Director.track.Room : null;
        Debug.Log($"[Scavenger] 停了 {_stillFor:F0} 秒：状态 {Current}（进这个状态 {_timer:F1} 秒），位置 ({Pos.x:F2}, {Pos.y:F2}) 高 {Height:F2}，" +
                  $"离墙 {(room != null ? NightMarket.WallDistance(room, Pos) : -1f):F2} m，有路 {HasPath}，被挡 {Blocked}，被困 {Trapped}，带着 {Carried} 枚，{coin}");
    }

    bool TargetValid() => _target != null && _target.State == CoinState.Loose && ReferenceEquals(_target.ReservedBy, this);

    void ReleaseTarget()
    {
        if (_target != null && ReferenceEquals(_target.ReservedBy, this))
            _target.ReservedBy = null;
        _target = null;
    }

    /// <summary>找最近的一枚停在地上、没人预约、能走到的金币，预约它。</summary>
    bool TryPickTarget()
    {
        Coin best = null;
        float bestD = float.MaxValue;
        var grid = Director.Grid;
        int myCell = grid.NearestNode(Pos, Height);
        if (myCell < 0)
            return false;
        foreach (var c in Coin.LooseCoins)
        {
            if (c.ReservedBy != null || (c == _avoid && Time.time < _avoidUntil) || Time.time < c.skipUntil)
                continue;
            Vector2 p = Director.ToRoom(c.transform.position);
            int cell = Director.NodeOf(c);
            if (cell < 0 || grid.region[cell] != grid.region[myCell])
                continue;
            float d = (p - Pos).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = c;
            }
        }
        if (best == null)
            return false;
        best.ReservedBy = this;
        _target = best;
        _repath = 0f;
        return true;
    }

    void DropCoins()
    {
        Vector3 from = transform.position + Vector3.up * (1.6f * transform.localScale.y);
        for (int i = 0; i < Carried; i++)
        {
            var coin = Coin.Get(Director.coinMaterial);
            Vector2 side = Random.insideUnitCircle.normalized * Random.Range(0.4f, 0.9f);
            coin.Launch(from, Random.rotation, new Vector3(side.x, 1.6f, side.y), Random.insideUnitSphere * 10f, Director.transform.position.y - 5f);
        }
        Carried = 0;
        RefreshSack();
    }

    /// <summary>袋口露出的金币：捡到几枚显示几枚，空袋子一枚都不显示。</summary>
    void RefreshSack()
    {
        for (int i = 0; i < _sackCoins.Count; i++)
            _sackCoins[i].SetActive(i < Carried);
    }

    protected override void OnGrabbed() => ReleaseTarget();

    protected override void OnLanded() => Enter(Carried > 0 ? State.Wander : State.Seek);

    protected override void OnHit(float damage)
    {
        ReleaseTarget();
        DropCoins();
        Enter(State.Seek);
    }

    protected override void OnDied()
    {
        ReleaseTarget();
        DropCoins();
    }

    public override void OnDespawn() => ReleaseTarget();
}
