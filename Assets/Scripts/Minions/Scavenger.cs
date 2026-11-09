using UnityEngine;

/// <summary>
/// 拾荒者：不上车，只捡散落在地上的金币（站点撒出来的、玩家扔偏的、被炸出来的）。
/// 流程：从房间边缘进场 → 找最近的一枚没人要的金币并预约 → 走过去 → 下蹲捡起来放进麻袋 → 跑向最近的边缘离开，金币就丢了。
/// 被法术打中会把麻袋里的金币掉在地上；地上没有金币时等一会儿，再没有就空手离开。
/// </summary>
public class Scavenger : Minion
{
    public enum State { Seek, GoToCoin, PickUp, Flee, Leave }

    [Header("拾荒")]
    [Tooltip("摸向金币时的速度和得手后逃跑的速度（米/秒）。摸过去要慢，给玩家反应时间。")]
    public float sneakSpeed = 0.6f, fleeSpeed = 1.1f;
    [Tooltip("捡到几枚就跑。")]
    public int capacity = 1;
    [Tooltip("离金币多近算走到了（米）。")]
    public float reach = 0.1f;
    [Tooltip("下蹲动画里手碰到金币的时刻和动画总长（秒）。")]
    public float grabTime = 0.3f, pickUpLength = 0.62f;
    [Tooltip("地上没有金币时最多等多久（秒），之后空手离开。")]
    public float patience = 6f;

    public State Current { get; private set; }
    public int Carried { get; private set; }

    Coin _target;
    Vector2 _exit;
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
        _approach = Approach[Random.Range(0, Approach.Length)];
        if (Anim != null && Anim.layerCount > 1)
            Anim.SetLayerWeight(1, 1f);   // 右手一直拽着麻袋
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
                if (Face != null) Face.SetBase(_approach);
                break;
            case State.GoToCoin:
                speed = sneakSpeed;
                if (Face != null) Face.SetBase(_approach);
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
                if (!Director.TryGetExit(Pos, Height, out _exit))
                    Director.Despawn(this);   // 没有出口，直接消失
                else
                    MoveTo(_exit);            // 走不通（被火车临时挡住）就等下一次重新规划
                break;
        }
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        switch (Current)
        {
            case State.Seek:
                if (TryPickTarget())
                    Enter(State.GoToCoin);
                else if (_timer > patience)
                    Enter(Carried > 0 ? State.Flee : State.Leave);
                break;

            case State.GoToCoin:
                if (!TargetValid())
                {
                    ReleaseTarget();
                    Enter(State.Seek);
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
                        Enter(State.Seek);
                        break;
                    }
                }
                Play("Run", 0.1f, runAnimSpeed * speed / fleeSpeed);
                bool arrived = Advance(dt);
                // 走到了；或者金币在走不进去的地方（立柱脚下、家具边上），走到最近处伸手够
                float dist = Vector2.Distance(Pos, coinPos);
                if (dist <= reach + 0.05f || (arrived && dist <= MinionDirector.CoinReach + 0.1f))
                    Enter(State.PickUp);
                break;

            case State.PickUp:
                if (!_grabbed && _timer >= grabTime)
                {
                    _grabbed = true;
                    if (TargetValid())
                    {
                        _target.Recycle();
                        Carried++;
                        // 拿到金币的那一刻换成得意的表情，一直保持到逃出房间
                        _gloat = Gloat[Random.Range(0, Gloat.Length)];
                        if (Face != null) Face.SetBase(_gloat);
                    }
                    _target = null;
                }
                if (_timer >= pickUpLength)
                    Enter(Carried >= capacity ? State.Flee : State.Seek);
                break;

            case State.Flee:
            case State.Leave:
                // 火车在动，隔一会儿重新规划；被挡住或者暂时没有路就原地等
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
                    if (Carried > 0)
                        Director.OnCoinsStolen(this, Carried);
                    Carried = 0;
                    Director.Despawn(this);
                }
                break;
        }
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
    }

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
