using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 雇佣兵·收集者（友军，只在商店里买）：到处跑，把散落在地上的金币捡起来，抛回矿车里。
/// 和敌人里的拾荒者是一对：找金币、预约、走过去、下蹲捡起来都一样，只是捡到的金币送回车上而不是带出房间。
/// 流程：找最近的一枚没人要的金币 → 走过去 → 捡起来放进麻袋（一趟最多 capacity 枚）→ 袋子满了或者地上没有了 →
/// 跑到矿车旁边 → 一枚一枚抛进车斗 → 接着找。没有金币可捡时跟在矿车旁边。
/// 不上车（不占乘客位），不会被法术、炸药打到。
/// </summary>
public class Collector : Minion
{
    public enum State { Seek, GoToCoin, PickUp, Return, Toss }

    [Header("收集")]
    [Tooltip("一趟最多捡几枚。")]
    public int capacity = 3;
    [Tooltip("去捡金币和回矿车时的速度（米/秒）。")]
    public float runSpeed = 1.3f;
    [Tooltip("离金币多近算走到了（米）。")]
    public float reach = 0.1f;
    [Tooltip("下蹲动画里手碰到金币的时刻和动画总长（秒）。")]
    public float grabTime = 0.3f, pickUpLength = 0.62f;
    [Tooltip("离矿车多近可以开始抛（米，水平距离）；平时跟车站在矿车侧面多远（米）。")]
    public float tossRange = 0.9f, followDistance = 0.8f;
    [Tooltip("两枚之间隔多久（秒）、一枚在空中飞多久（秒）、抛物线比两端高出多少（米）。")]
    public float tossInterval = 0.28f, tossFlight = 0.45f, tossApex = 0.25f;

    public State Current { get; private set; }
    public int Carried { get; private set; }
    /// <summary>这一局一共送回车上多少枚。</summary>
    public int Returned { get; private set; }
    public override bool Friendly => true;

    Coin _target;
    float _timer, _repath, _tossWait;
    bool _grabbed;
    readonly List<GameObject> _sackCoins = new();

    // 抛在空中的金币：脚本控制的抛物线，落点是抛出那一刻金币堆的顶上，落下时再对准一次
    struct Flying { public Coin coin; public Vector3 from; public float t; }
    readonly List<Flying> _flying = new();

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
        base.Init(director, position, scale);
        SetHittable(false);
        AllyLook.Apply(this);
        Carried = 0;
        Returned = 0;
        _target = null;
        _flying.Clear();
        speed = runSpeed;
        if (Anim != null && Anim.layerCount > 1)
            Anim.SetLayerWeight(1, 1f);   // 右手一直拽着麻袋
        if (_sackCoins.Count == 0)
            foreach (var t in GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("SackCoin"))
                    _sackCoins.Add(t.gameObject);
        _sackCoins.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
        RefreshSack();
        if (Face != null) Face.SetBase(MinionExpression.Calm);
        Enter(State.Seek);
    }

    void Enter(State s)
    {
        Current = s;
        _timer = 0f;
        _repath = 0f;
        switch (s)
        {
            case State.PickUp:
                Stop();
                _grabbed = false;
                Play("PickUp", 0.05f);
                break;
            case State.Toss:
                Stop();
                _tossWait = 0.1f;
                Play("Idle", 0.1f);
                if (Face != null) Face.SetBase(MinionExpression.Happy);
                break;
            case State.Seek:
                if (Face != null) Face.SetBase(MinionExpression.Calm);
                break;
            case State.GoToCoin:
                if (Face != null) Face.SetBase(MinionExpression.Greedy);
                break;
        }
    }

    void UpdateFlying(float dt)
    {
        var coins = Director.Coins;
        for (int i = _flying.Count - 1; i >= 0; i--)
        {
            var f = _flying[i];
            if (f.coin == null || f.coin.State != CoinState.Held || !ReferenceEquals(f.coin.Holder, this))
            {
                _flying.RemoveAt(i);
                continue;
            }
            f.t += dt / tossFlight;
            Vector3 to = Landing();
            float t = Mathf.Min(1f, f.t);
            Vector3 p = Vector3.Lerp(f.from, to, t) + Vector3.up * (tossApex * 4f * t * (1f - t));
            f.coin.transform.SetPositionAndRotation(p, Quaternion.Euler(t * 540f, 0f, 90f));
            if (f.t >= 1f)
            {
                if (coins != null) coins.Absorb(f.coin);
                else f.coin.Recycle();
                Returned++;
                _flying.RemoveAt(i);
                continue;
            }
            _flying[i] = f;
        }
    }

    /// <summary>金币落在哪：金币堆的顶上；车是空的就落在车斗中间。</summary>
    Vector3 Landing()
    {
        var coins = Director.Coins;
        if (coins != null && coins.TryGetTop(out Vector3 top))
            return top + Vector3.up * 0.02f;
        var wagon = Director.Wagon;
        return wagon != null ? wagon.transform.position + Vector3.up * 0.12f : transform.position;
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        UpdateFlying(dt);
        var wagon = Director.Wagon;
        switch (Current)
        {
            case State.Seek:
                _repath -= dt;
                if (_repath <= 0f)
                {
                    _repath = 0.3f;
                    if (Carried < capacity && TryPickTarget())
                    {
                        Enter(State.GoToCoin);
                        break;
                    }
                    if (Carried > 0)
                    {
                        Enter(State.Return);   // 地上没有了：把手里的先送回去
                        break;
                    }
                }
                FollowWagon(dt, followDistance);
                break;

            case State.GoToCoin:
            {
                if (!TargetValid())
                {
                    ReleaseTarget();
                    Enter(State.Seek);
                    break;
                }
                _repath -= dt;
                Vector2 coinPos = Director.ToRoom(_target.transform.position);
                float coinHeight = Director.HeightOf(_target.transform.position);
                if (_repath <= 0f || Blocked)
                {
                    _repath = 0.5f;
                    if (!MoveTo(coinPos, coinHeight))
                    {
                        ReleaseTarget();
                        Enter(State.Seek);
                        break;
                    }
                }
                Play("Run", 0.1f, runAnimSpeed);
                bool arrived = Advance(dt);
                float dist = Vector2.Distance(Pos, coinPos);
                bool sameLevel = !Hopping && Mathf.Abs(Height - coinHeight) < 0.2f;
                if (sameLevel && (dist <= reach + 0.05f || (arrived && dist <= MinionDirector.CoinReach + 0.1f)))
                    Enter(State.PickUp);
                break;
            }

            case State.PickUp:
                if (!_grabbed && _timer >= grabTime)
                {
                    _grabbed = true;
                    if (TargetValid())
                    {
                        _target.Recycle();
                        Carried++;
                        RefreshSack();
                    }
                    _target = null;
                }
                if (_timer >= pickUpLength)
                    Enter(Carried >= capacity ? State.Return : State.Seek);
                break;

            case State.Return:
            {
                if (wagon == null)
                {
                    Play("Idle", 0.15f);
                    break;
                }
                Vector2 cart = Director.ToRoom(wagon.transform.position);
                if (Vector2.Distance(Pos, cart) <= tossRange && !Hopping)
                {
                    Enter(State.Toss);
                    break;
                }
                FollowWagon(dt, tossRange * 0.75f);
                break;
            }

            case State.Toss:
            {
                if (wagon != null)
                {
                    Vector3 to = wagon.transform.position - transform.position;
                    to.y = 0f;
                    if (to.sqrMagnitude > 1e-6f)
                        transform.rotation = Quaternion.LookRotation(to, Vector3.up);
                    // 车开远了：追上去再抛
                    if (Vector2.Distance(Pos, Director.ToRoom(wagon.transform.position)) > tossRange + 0.4f)
                    {
                        Enter(State.Return);
                        break;
                    }
                }
                _tossWait -= dt;
                if (_tossWait <= 0f && Carried > 0)
                {
                    _tossWait = tossInterval;
                    var coin = Coin.Get(Director.coinMaterial);
                    Vector3 from = transform.position + Vector3.up * (1.7f * transform.localScale.y);
                    coin.transform.SetPositionAndRotation(from, Quaternion.identity);
                    coin.Hold(this, null);
                    _flying.Add(new Flying { coin = coin, from = from, t = 0f });
                    Carried--;
                    RefreshSack();
                    Pop();
                }
                if (Carried == 0 && _tossWait <= 0f)
                    Enter(State.Seek);
                break;
            }
        }
    }

    /// <summary>走到矿车侧面 distance 米处（两侧里近的、能站的一边），到了就站着。</summary>
    void FollowWagon(float dt, float distance)
    {
        var wagon = Director.Wagon;
        if (wagon == null)
        {
            Play("Idle", 0.15f);
            return;
        }
        Vector2 goal = WagonSide(distance, out Vector2 other);
        _repath -= dt;
        if (_repath <= 0f || Blocked)
        {
            _repath = 0.5f;
            if (Vector2.Distance(Pos, goal) > 0.3f)
            {
                bool ok = Director.Grid.Walkable(goal) && MoveTo(goal);
                if (!ok) ok = Director.Grid.Walkable(other) && MoveTo(other);
                if (!ok) Stop();
            }
            else
                Stop();
        }
        if (HasPath)
        {
            Play("Run", 0.1f, runAnimSpeed);
            Advance(dt);
        }
        else
            Play("Idle", 0.15f);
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
            if (c.ReservedBy != null)
                continue;
            int cell = Director.NodeOf(c);
            if (cell < 0 || grid.region[cell] != grid.region[myCell])
                continue;
            float d = (Director.ToRoom(c.transform.position) - Pos).sqrMagnitude;
            if (d < bestD) { bestD = d; best = c; }
        }
        if (best == null)
            return false;
        best.ReservedBy = this;
        _target = best;
        return true;
    }

    void RefreshSack()
    {
        for (int i = 0; i < _sackCoins.Count; i++)
            _sackCoins[i].SetActive(i < Carried);
    }

    public override void OnDespawn()
    {
        ReleaseTarget();
        // 还在空中的金币直接算送到了，手里没抛的留在袋子里一起消失
        var coins = Director != null ? Director.Coins : null;
        foreach (var f in _flying)
            if (f.coin != null && f.coin.State == CoinState.Held && ReferenceEquals(f.coin.Holder, this))
            {
                if (coins != null) coins.Absorb(f.coin);
                else f.coin.Recycle();
            }
        _flying.Clear();
    }
}
