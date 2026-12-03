using UnityEngine;

/// <summary>
/// 炸药手：不上车。举着一捆炸药跑到离矿车一两米的地方 → 站定点火（引信冒火花，一条红色抛物线指向矿车，约 1 秒）→
/// 把炸药扔进车斗 → 炸药在车斗里再烧 1.5 秒后爆炸，把金币炸到周围的地上，车上的小人也被掀下去。
/// 一个炸药手只有一捆炸药。扔完之后它就和拾荒者一样去捡地上的金币：找最近的一枚没人要的 → 走过去 → 下蹲捡起来 →
/// 像普通小偷那样双手举过头，跑出房间。被打中金币会掉，它再去找下一枚；地上一直没有金币就空手离开。
/// 被打倒、被玩家拎起来或打飞时，手里的炸药掉下来，落地就炸，炸到它身边的小人。
/// 炸药本身的行为（飞行、被抓、被打爆）见 <see cref="Bomb"/>。
/// </summary>
public class Bomber : Minion
{
    public enum State { Approach, Light, Throw, Recover, Seek, GoToCoin, PickUp, Flee, Leave }

    [Header("投弹")]
    public GameObject bombPrefab;
    [Tooltip("手上放炸药的位置（右手骨骼下的一个空物体）。")]
    public Transform bombAnchor;
    [Tooltip("离矿车多远算进了投掷范围（米，水平距离）：最近、最远，以及想站的距离。")]
    public float minRange = 0.9f, maxRange = 2.2f, standOff = 1.5f;
    [Tooltip("点火后多久扔出去（秒）。这是玩家的第一个反应窗口。")]
    public float lightTime = 1f;
    [Tooltip("投掷动画里出手的时刻和动画总长（秒）。")]
    public float releaseTime = 0.28f, throwLength = 0.62f;
    [Tooltip("炸药在空中飞多久（秒）、抛物线比两端的连线高出多少（米）。")]
    public float flightTime = 0.8f, flightApex = 0.45f;
    [Tooltip("炸药落进车斗后多久爆炸（秒）。这是玩家的第二个反应窗口。")]
    public float wagonFuse = 1.5f;
    [Header("扔完之后捡金币")]
    [Tooltip("举着金币时金币的位置（上胸骨骼下的一个空物体）。")]
    public Transform coinAnchor;
    [Tooltip("走向金币和得手后逃跑的速度（米/秒）。")]
    public float seekSpeed = 0.8f, fleeSpeed = 1.2f;
    [Tooltip("下蹲动画里手碰到金币的时刻和动画总长（秒）。")]
    public float grabTime = 0.3f, pickUpLength = 0.62f;
    [Tooltip("离金币多近算走到了（米）。")]
    public float reach = 0.1f;
    [Tooltip("扔完之后地上没有金币时最多等多久（秒），之后空手离开。")]
    public float seekPatience = 6f;
    [Tooltip("车上的金币少于这么多就不扔（等着，等太久就走）。")]
    public int minCoins = 3;
    public float patience = 10f;

    [Header("外形（由 MinionClipAuthor 填）")]
    public Material[] bodyMaterials;
    [Tooltip("投掷预警线的材质（半透明、会流动，见 WarningLine.shader）。")]
    public Material lineMaterial;

    public State Current { get; private set; }
    public Bomb Carried { get; private set; }
    /// <summary>已经扔出去几捆。</summary>
    public int Throws => _throws;

    static readonly MinionExpression[] ApproachFaces = { MinionExpression.Sneaky, MinionExpression.EvilGrin, MinionExpression.Angry };
    MinionExpression _approach;
    Bomb _last;
    Coin _target, _coin;
    float _approachSpeed = -1f;
    bool _grabbed;
    static readonly MinionExpression[] GloatFaces = { MinionExpression.Greedy, MinionExpression.Cool, MinionExpression.Gleeful };
    LineRenderer _line, _ring;
    static Material s_LineMat;
    SkinnedMeshRenderer _body;
    float _timer, _repath;
    int _throws;
    bool _released, _cheered;
    Vector2 _exit, _uv;

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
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
        if (_approachSpeed < 0f)
            _approachSpeed = speed;
        speed = _approachSpeed;
        base.Init(director, position, scale);
        _target = _coin = null;
        SetCarry(false);
        _approach = ApproachFaces[Random.Range(0, ApproachFaces.Length)];
        _throws = 0;
        _last = null;
        TakeOutBomb();
        Enter(State.Approach);
    }

    void TakeOutBomb()
    {
        if (Carried != null || bombPrefab == null || bombAnchor == null)
            return;
        Carried = Bomb.Spawn(bombPrefab, Director, bombAnchor, transform.localScale.y);
        SetHold(true);
    }

    void SetHold(bool on)
    {
        if (Anim != null && Anim.layerCount > 1)
            Anim.SetLayerWeight(1, on ? 1f : 0f);
    }

    /// <summary>第三层：双手把金币举过头（和普通小偷同一个姿势）。</summary>
    void SetCarry(bool on)
    {
        if (Anim != null && Anim.layerCount > 2)
            Anim.SetLayerWeight(2, on ? 1f : 0f);
    }

    void Enter(State s)
    {
        Current = s;
        _timer = 0f;
        ShowLine(false);
        switch (s)
        {
            case State.Approach:
                speed = _approachSpeed;
                _repath = 0f;
                if (Face != null) Face.SetBase(_approach);
                break;
            case State.Light:
                Stop();
                Play("Idle", 0.1f);
                _uv = new Vector2(Random.Range(-0.5f, 0.5f), Random.Range(-0.6f, 0.6f));
                if (Carried != null)
                    Carried.Light(lightTime + flightTime + wagonFuse);
                Sfx.Play("bomb_warning", transform.position);
                if (Face != null) Face.SetBase(MinionExpression.EvilGrin);
                break;
            case State.Throw:
                Stop();
                _released = false;
                SetHold(false);
                Play("Throw", 0.05f);
                break;
            case State.Recover:
                _cheered = false;
                Play("Idle", 0.15f);
                if (Face != null) Face.SetBase(MinionExpression.Sneaky);
                break;
            case State.Seek:
                Stop();
                Play("Idle", 0.15f);
                break;
            case State.GoToCoin:
                speed = seekSpeed;
                break;
            case State.PickUp:
                Stop();
                _grabbed = false;
                Play("PickUp", 0.05f);
                break;
            case State.Flee:
            case State.Leave:
                speed = fleeSpeed;
                if (s == State.Leave && Face != null) Face.SetBase(MinionExpression.Sad);
                _repath = 0.5f;
                if (!StartFlee(out _exit))
                    Director.Despawn(this);
                break;
        }
    }

    protected override void Tick(float dt)
    {
        _timer += dt;
        var wagon = Director.Wagon;
        var coins = Director.Coins;
        if (Current < State.Seek && (wagon == null || coins == null))
        {
            Enter(State.Leave);
            return;
        }
        Vector2 cart = wagon != null ? Director.ToRoom(wagon.transform.position) : Pos;
        float dist = Vector2.Distance(Pos, cart);
        switch (Current)
        {
            case State.Approach:
                if (coins.Count < minCoins)
                {
                    // 车上没什么可炸的：原地等，等太久就走
                    Stop();
                    Play("Idle");
                    if (_timer > patience)
                        Enter(State.Leave);
                    break;
                }
                if (Carried != null && !Hopping && Height < 0.05f && dist >= minRange && dist <= maxRange)
                {
                    Enter(State.Light);
                    break;
                }
                Follow(dt, cart);
                break;

            case State.Light:
                Face2D(cart - Pos, dt);
                if (Carried == null)
                {
                    Enter(State.Approach);
                    break;
                }
                // 矿车跑远了：收起来，追上去重新点
                if (dist > maxRange * 1.35f)
                {
                    Enter(State.Approach);
                    break;
                }
                ShowLine(true);
                if (_timer >= lightTime)
                    Enter(State.Throw);
                break;

            case State.Throw:
                Face2D(cart - Pos, dt);
                if (!_released && _timer >= releaseTime)
                {
                    _released = true;
                    if (Carried != null)
                    {
                        Carried.ThrowAtWagon(flightTime, flightApex, wagonFuse, _uv);
                        Sfx.Play("bomb_throw", transform.position);
                        _last = Carried;
                        Carried = null;
                        _throws++;
                    }
                }
                if (_timer >= throwLength)
                    Enter(State.Recover);
                break;

            case State.Recover:
                // 站着看自己的炸药；炸了就乐，然后去捡钱
                Face2D(cart - Pos, dt);
                if (!_cheered && _last != null && _last.Exploded)
                {
                    _cheered = true;
                    _timer = Mathf.Max(_timer, flightTime + wagonFuse + 0.2f);
                    if (Face != null) Face.SetBase(MinionExpression.Gleeful);
                }
                if (_timer >= flightTime + wagonFuse + 0.7f)
                    Enter(State.Seek);
                break;

            case State.Seek:
                if (TryPickTarget())
                    Enter(State.GoToCoin);
                else if (_timer > seekPatience)
                    Enter(State.Leave);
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
                Play("Run", 0.1f, runAnimSpeed * speed / fleeSpeed);
                bool arrived = Advance(dt);
                float d = Vector2.Distance(Pos, coinPos);
                bool sameLevel = !Hopping && Mathf.Abs(Height - coinHeight) < 0.2f;
                if (sameLevel && (d <= reach + 0.05f || (arrived && d <= MinionDirector.CoinReach + 0.1f)))
                    Enter(State.PickUp);
                break;
            }

            case State.PickUp:
                if (!_grabbed && _timer >= grabTime)
                {
                    _grabbed = true;
                    if (TargetValid() && coinAnchor != null)
                    {
                        // 金币拿在手里，举过头（和普通小偷一样）
                        _coin = _target;
                        _coin.Hold(this, coinAnchor);
                        _coin.transform.SetPositionAndRotation(coinAnchor.position, coinAnchor.rotation);
                        SetCarry(true);
                        if (Face != null) Face.SetBase(GloatFaces[Random.Range(0, GloatFaces.Length)]);
                    }
                    _target = null;
                }
                if (_timer >= pickUpLength)
                    Enter(_coin != null ? State.Flee : State.Seek);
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
                    if (_coin != null)
                    {
                        _coin.Recycle();
                        _coin = null;
                        Director.OnCoinsStolen(this, 1);
                    }
                    Director.Exit(this);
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

    /// <summary>找最近的一枚停在地上、没人预约、能走到的金币，预约它（和拾荒者同一套规则）。</summary>
    bool TryPickTarget()
    {
        var grid = Director.Grid;
        int myCell = grid.NearestNode(Pos, Height);
        if (myCell < 0)
            return false;
        Coin best = null;
        float bestD = float.MaxValue;
        foreach (var c in Coin.LooseCoins)
        {
            if (c.ReservedBy != null)
                continue;
            int cell = Director.NodeOf(c);
            if (cell < 0 || grid.region[cell] != grid.region[myCell])
                continue;
            float d = (Director.ToRoom(c.transform.position) - Pos).sqrMagnitude;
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

    void DropCoin()
    {
        ReleaseTarget();
        if (_coin == null)
            return;
        Vector2 side = Random.insideUnitCircle.normalized * Random.Range(0.3f, 0.8f);
        _coin.Release(new Vector3(side.x, 1.4f, side.y), Random.insideUnitSphere * 10f);
        _coin = null;
        SetCarry(false);
    }

    /// <summary>朝矿车周围 standOff 米的一圈里、离自己最近的能站的点走。</summary>
    void Follow(float dt, Vector2 cart)
    {
        _repath -= dt;
        if (_repath <= 0f || Blocked)
        {
            _repath = 0.5f;
            Vector2 toMe = Pos - cart;
            float baseAngle = toMe.sqrMagnitude > 1e-4f ? Mathf.Atan2(toMe.y, toMe.x) : 0f;
            bool found = false;
            // 先试正对着自己的那个方向，再往两边各偏 45°、90°……
            for (int i = 0; i < 8 && !found; i++)
            {
                float a = baseAngle + (i % 2 == 0 ? 1f : -1f) * ((i + 1) / 2) * Mathf.PI / 4f;
                Vector2 p = cart + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * standOff;
                int node = Director.Grid.NearestNode(p, 0f, 0.3f);
                if (node >= 0 && !Director.Grid.IsTrack(node) && Director.Grid.NodeHeight(node) < 0.05f)
                    found = MoveTo(Director.Grid.NodePos(node));
            }
            if (!found)
                Stop();
        }
        if (HasPath)
        {
            Play("Run", 0.1f, runAnimSpeed);
            Advance(dt);
        }
        else
        {
            Play("Idle", 0.1f);
        }
    }

    // ---------------------------------------------------------------- 预警线

    void ShowLine(bool on)
    {
        if (!on)
        {
            if (_line != null)
                _line.enabled = false;
            if (_ring != null)
                _ring.enabled = false;
            return;
        }
        var wagon = Director.Wagon;
        if (wagon == null || bombAnchor == null)
            return;
        if (_line == null)
        {
            _line = NewLine("BombWarningLine", 24, false);
            // 沿线的透明度：从手边淡入，到落点前是实的，最后一小段收掉
            _line.colorGradient = Fade(new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.75f, 0.25f), new GradientAlphaKey(1f, 0.6f), new GradientAlphaKey(1f, 0.92f), new GradientAlphaKey(0.6f, 1f));
            // 手边细、落点粗
            _line.widthCurve = new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.8f, 1f), new Keyframe(1f, 0.8f));
            _ring = NewLine("BombWarningRing", 20, true);
            _ring.colorGradient = Fade(new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f));
        }
        _line.enabled = _ring.enabled = true;
        // 越来越粗、越来越实：快扔了
        float k = Mathf.Clamp01(_timer / lightTime);
        _line.widthMultiplier = Mathf.Lerp(0.018f, 0.04f, k);
        Vector3 from = bombAnchor.position, to = Bomb.WagonTarget(wagon, _uv);
        for (int i = 0; i < _line.positionCount; i++)
            _line.SetPosition(i, Bomb.ArcPoint(from, to, flightApex, i / (float)(_line.positionCount - 1)));
        // 落点上的一个圈：一开始大，收到和炸药差不多大的时候正好出手
        float r = Mathf.Lerp(0.12f, 0.05f, k);
        _ring.widthMultiplier = Mathf.Lerp(0.012f, 0.022f, k);
        Vector3 right = wagon.transform.right, fwd = wagon.transform.forward;
        for (int i = 0; i < _ring.positionCount; i++)
        {
            float a = i * Mathf.PI * 2f / _ring.positionCount;
            _ring.SetPosition(i, to + (right * Mathf.Cos(a) + fwd * Mathf.Sin(a)) * r);
        }
    }

    LineRenderer NewLine(string name, int points, bool loop)
    {
        if (s_LineMat == null)
        {
            if (lineMaterial != null)
                s_LineMat = lineMaterial;
            else
            {
                // 没配材质（旧预制体）：退回不透明的红线
                var shader = Shader.Find("Universal Render Pipeline/Unlit");
                s_LineMat = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
                var red = new Color(1f, 0.12f, 0.1f);
                s_LineMat.SetColor("_BaseColor", red);
                s_LineMat.color = red;
            }
        }
        var go = new GameObject(name);
        go.transform.SetParent(Director.Room, false);
        var l = go.AddComponent<LineRenderer>();
        l.useWorldSpace = true;
        l.positionCount = points;
        l.loop = loop;
        l.textureMode = LineTextureMode.Stretch;
        l.alignment = LineAlignment.View;
        l.numCapVertices = 0;
        l.sharedMaterial = s_LineMat;
        l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        l.receiveShadows = false;
        return l;
    }

    static Gradient Fade(params GradientAlphaKey[] alpha)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, alpha);
        return g;
    }

    // ---------------------------------------------------------------- 受击

    /// <summary>手里的炸药掉下去（点着了，落地就炸）。</summary>
    void DropBomb()
    {
        ShowLine(false);
        if (Carried == null)
            return;
        Vector2 r = Random.insideUnitCircle * 0.3f;
        Carried.Drop(new Vector3(r.x, 0.6f, r.y));
        Carried = null;
        SetHold(false);
        _throws = Mathf.Max(_throws, 1);   // 只有这一捆，掉了就没了，之后去捡金币
    }

    protected override void OnHit(float damage)
    {
        DropCoin();
        if (_throws > 0)
        {
            // 炸药已经扔了：金币掉了就再去找
            Enter(State.Seek);
            return;
        }
        // 没被打倒：炸药还攥在手里，只是这次点火被打断，重新找位置
        if (Current == State.Throw && !_released)
            SetHold(Carried != null);
        Enter(State.Approach);
    }

    protected override void OnDied()
    {
        DropCoin();
        DropBomb();
    }

    protected override void OnGrabbed()
    {
        DropCoin();
        DropBomb();
        Current = _throws > 0 ? State.Seek : State.Approach;
    }

    protected override void OnLanded() => Enter(_throws > 0 ? State.Seek : State.Approach);

    public override void OnDespawn()
    {
        ShowLine(false);
        ReleaseTarget();
        if (_coin != null)
            _coin.Recycle();
        _coin = null;
        SetCarry(false);
        if (Carried != null)
            Carried.Recycle();
        Carried = null;
        SetHold(false);
    }
}
