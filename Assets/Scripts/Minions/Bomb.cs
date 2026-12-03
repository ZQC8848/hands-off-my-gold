using System.Collections.Generic;
using UnityEngine;

/// <summary>能被玩家的手抓起来、再扔出去的东西（小人、炸药）。<see cref="MinionGrabber"/> 只认这个接口。</summary>
public interface IHandGrabbable
{
    bool CanBeGrabbed { get; }
    /// <summary>正被手抓着。变回 false 表示它自己脱手了（爆炸、被回收、被另一只手打飞）。</summary>
    bool Held { get; }
    /// <summary>抓取判定用的中心（世界坐标）。</summary>
    Vector3 GrabCenter { get; }
    void Grab(Transform anchor);
    /// <summary>松手，velocity 是松手瞬间手的速度（世界坐标）。</summary>
    void Release(Vector3 velocity);
}

/// <summary>
/// 炸药手的炸药。一共五种状态：
///  - Carried：在炸药手手里，跟着手走（不挂成子物体，免得跟着骨骼的缩放和旋转乱转）；
///  - Arc：沿脚本抛物线飞向矿车，终点每帧按矿车当前位置重新算；
///  - InWagon：落在车斗里，跟着矿车走，引信烧完就炸，从金币堆顶炸飞几枚金币、把车上的小人掀下去；
///  - Free：自由下落（被玩家扔出去、被法术或手打飞、炸药手倒地时掉下来），碰到任何东西或引信烧完就炸；
///  - Held：被玩家抓在手里，引信延长到够扔出去的时间。
/// 不在车斗里的爆炸不伤金币，但会炸飞并伤到附近的小人——所以把炸药从车里捏出来扔回去是最好的应对。
/// 法术打中飞行中的炸药会让它在半空炸掉；打中车斗里的炸药会把它崩出车外。
/// </summary>
public class Bomb : MonoBehaviour, ISpellDamageable, IHandGrabbable
{
    public enum State { Pooled, Carried, Arc, InWagon, Free, Held }

    [Tooltip("引信头上的火花（点火后才显示）。")]
    public GameObject spark;
    [Tooltip("爆炸半径（米）：范围内的小人被炸飞。")]
    public float blastRadius = 0.5f;
    [Tooltip("不在车里爆炸时，中心处的伤害（边缘是它的四成）。")]
    public float peakDamage = 30f;
    [Tooltip("在车斗里爆炸时炸飞几枚金币（最少、最多）。")]
    public int minCoins = 6, maxCoins = 10;
    [Tooltip("被玩家抓起来时，引信至少还剩这么久（秒）。")]
    public float heldFuse = 2.5f;
    [Tooltip("扔出去之后放大到手里的几倍（在车斗里要一眼能看见、手能抓得住）。")]
    public float thrownScale = 1.6f;
    [Tooltip("碰撞半径（米，真实尺寸）：飞行中离小人或障碍这么近就算碰到。")]
    public float hitRadius = 0.035f;

    public static readonly List<Bomb> Live = new();
    static readonly Stack<Bomb> s_Pool = new();

    public State Current { get; private set; } = State.Pooled;
    public bool Lit { get; private set; }
    public float Fuse { get; private set; }
    /// <summary>这一枚爆炸了没有（炸药手靠它知道该庆祝了）。</summary>
    public bool Exploded { get; private set; }

    MinionDirector _director;
    Transform _follow, _handAnchor, _owner;
    Collider _collider;
    float _scale = 0.14f, _grow = 1f, _arcT, _arcTime, _arcApex, _wagonFuse, _age;
    Vector3 _arcFrom, _velocity, _spinAxis, _wagonLocal;
    Vector2 _wagonUv;

    public bool Held => Current == State.Held;
    public bool CanBeGrabbed => Current == State.Arc || Current == State.InWagon || Current == State.Free;
    public Vector3 GrabCenter => transform.position;

    // ---------------------------------------------------------------- 生成和回收

    /// <summary>取一枚炸药放到炸药手手里（follow 是手上的挂点）。scale 是小人的缩放。</summary>
    public static Bomb Spawn(GameObject prefab, MinionDirector director, Transform follow, float scale)
    {
        Bomb b = null;
        while (s_Pool.Count > 0 && b == null)
            b = s_Pool.Pop();
        if (b == null)
        {
            b = Instantiate(prefab).GetComponent<Bomb>();
            b.name = "Bomb";
        }
        b._director = director;
        b._collider = b.GetComponent<Collider>();
        b._scale = scale;
        b._grow = 1f;
        b._follow = follow;
        var minion = follow.GetComponentInParent<Minion>();
        b._owner = minion != null ? minion.transform : null;
        b.transform.SetParent(director.Room, true);
        b.transform.localScale = Vector3.one * scale;
        b.Lit = false;
        b.Exploded = false;
        b.Fuse = 0f;
        b._age = 0f;
        b.Current = State.Carried;
        if (b.spark != null)
            b.spark.SetActive(false);
        if (b._collider != null)
            b._collider.enabled = false;
        b.gameObject.SetActive(true);
        b.FollowHand();
        Live.Add(b);
        return b;
    }

    public void Recycle()
    {
        if (Current == State.Pooled)
            return;
        Current = State.Pooled;
        _follow = _handAnchor = null;
        Live.Remove(this);
        transform.SetParent(null, true);
        gameObject.SetActive(false);
        s_Pool.Push(this);
    }

    public static void RecycleAll()
    {
        for (int i = Live.Count - 1; i >= 0; i--)
            Live[i].Recycle();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Live.Clear();
        s_Pool.Clear();
    }

    // ---------------------------------------------------------------- 炸药手用

    /// <summary>点火：引信开始冒火花。在炸药手手里时不倒计时（由它决定什么时候扔）。</summary>
    public void Light(float fuse)
    {
        Lit = true;
        Fuse = fuse;
        if (spark != null)
            spark.SetActive(true);
    }

    /// <summary>
    /// 扔向矿车：time 秒后落进车斗，再过 wagonFuse 秒爆炸。uv 是车斗开口上的落点（-1 到 1）。
    /// </summary>
    public void ThrowAtWagon(float time, float apex, float wagonFuse, Vector2 uv)
    {
        if (Current != State.Carried)
            return;
        if (!Lit)
            Light(time + wagonFuse);
        _follow = null;
        _arcFrom = transform.position;
        _arcT = 0f;
        _arcTime = Mathf.Max(0.1f, time);
        _arcApex = apex;
        _wagonFuse = wagonFuse;
        _wagonUv = uv;
        Fuse = time + wagonFuse + 1f;
        _spinAxis = Random.onUnitSphere;
        Current = State.Arc;
        if (_collider != null)
            _collider.enabled = true;
    }

    /// <summary>炸药现在要飞向的车斗里的点（世界坐标）。预警线也用它。</summary>
    public static Vector3 WagonTarget(MineWagonGenerator wagon, Vector2 uv)
    {
        Vector3 p = wagon.BinOpeningPoint(uv.x, uv.y, wagon.wallHeight * 0.85f);
        // 落在金币堆的最顶上：埋在金币中间的话既看不清也不好抓
        var coins = MinionDirector.Instance != null ? MinionDirector.Instance.Coins : null;
        if (coins != null && coins.TryGetTop(out Vector3 top))
        {
            Vector3 up = wagon.transform.up;
            float lift = Vector3.Dot(top - p, up) + 0.035f;
            if (lift > 0f)
                p += up * lift;
        }
        return p;
    }

    /// <summary>抛物线上的一点（预警线和实际飞行用同一条）。</summary>
    public static Vector3 ArcPoint(Vector3 from, Vector3 to, float apex, float t)
    {
        Vector3 p = Vector3.Lerp(from, to, t);
        p.y += apex * 4f * t * (1f - t);
        return p;
    }

    /// <summary>脱手掉下去（炸药手倒地、被玩家拎走）：点着了，落地就炸。</summary>
    public void Drop(Vector3 velocity)
    {
        if (Current != State.Carried)
            return;
        if (!Lit)
            Light(1.2f);
        Fuse = Mathf.Min(Fuse, 1.2f);
        BeginFree(velocity);
    }

    // ---------------------------------------------------------------- 玩家用

    public void Grab(Transform anchor)
    {
        if (!CanBeGrabbed)
            return;
        transform.SetParent(_director.Room, true);
        _handAnchor = anchor;
        Fuse = Mathf.Max(Fuse, heldFuse);
        Current = State.Held;
        if (_collider != null)
            _collider.enabled = false;
    }

    public void Release(Vector3 velocity)
    {
        if (Current != State.Held)
            return;
        _handAnchor = null;
        BeginFree(velocity);
    }

    /// <summary>被挥得很快的手打飞。</summary>
    public void Knock(Vector3 velocity)
    {
        if (!CanBeGrabbed)
            return;
        transform.SetParent(_director.Room, true);
        Fuse = Mathf.Max(Fuse, 0.6f);
        BeginFree(velocity);
    }

    public void TakeSpellImpact(SpellImpact impact)
    {
        switch (Current)
        {
            case State.Arc:
            case State.Free:
                Explode(false);                       // 半空打爆：不伤金币
                break;
            case State.InWagon:
            {
                // 把它崩出车外：朝背离冲击中心的方向飞出去
                Vector3 away = transform.position - impact.Center;
                away.y = 0f;
                if (away.sqrMagnitude < 1e-4f)
                    away = _director.Wagon != null ? _director.Wagon.transform.right : Vector3.right;
                transform.SetParent(_director.Room, true);
                Fuse = Mathf.Max(Fuse, 0.5f);
                BeginFree(away.normalized * 1.6f + Vector3.up * 2.2f);
                break;
            }
        }
    }

    void BeginFree(Vector3 velocity)
    {
        Sfx.Play("bomb_knocked", transform.position);
        _follow = null;
        _velocity = velocity;
        _spinAxis = Vector3.Cross(Vector3.up, velocity).sqrMagnitude > 1e-4f ? Vector3.Cross(Vector3.up, velocity).normalized : Random.onUnitSphere;
        _age = 0f;
        Current = State.Free;
        if (_collider != null)
            _collider.enabled = true;
    }

    // ---------------------------------------------------------------- 每帧

    SfxLoop _fuseSfx;

    void LateUpdate()
    {
        float dt = Time.deltaTime;
        // 引信的嘶嘶声：点着了就响，越接近爆炸越急；炸了、回收了（物体隐藏）自动停
        if (Lit && (_fuseSfx == null || !_fuseSfx.Playing))
            _fuseSfx = Sfx.Loop("fuse_loop", transform);
        else if (!Lit && _fuseSfx != null && _fuseSfx.Playing)
            _fuseSfx.Stop();
        if (Lit)
        {
            // 快炸的时候抖得越来越快、越来越大
            float urgency = Mathf.Clamp01(1f - Fuse / 1.5f);
            _fuseSfx.Pitch = Mathf.Lerp(1f, 1.5f, urgency);
            float pulse = 1f + Mathf.Sin(Time.time * Mathf.Lerp(18f, 46f, urgency)) * Mathf.Lerp(0.04f, 0.16f, urgency);
            transform.localScale = Vector3.one * (_scale * _grow * pulse) / LossyParentScale();
            if (spark != null)
            {
                spark.transform.localRotation = Random.rotation;
                spark.transform.localScale = Vector3.one * Random.Range(0.8f, 1.5f);
            }
        }
        switch (Current)
        {
            case State.Carried:
                FollowHand();
                break;

            case State.Arc:
            {
                var wagon = _director.Wagon;
                if (wagon == null)
                {
                    BeginFree(Vector3.zero);
                    break;
                }
                _arcT = Mathf.Min(1f, _arcT + dt / _arcTime);
                _grow = Mathf.Lerp(1f, thrownScale, _arcT);
                transform.position = ArcPoint(_arcFrom, WagonTarget(wagon, _wagonUv), _arcApex, _arcT);
                transform.rotation = Quaternion.AngleAxis(540f * dt, _spinAxis) * transform.rotation;
                if (_arcT >= 1f)
                {
                    // 落进车斗：挂在矿车下面跟着走，斜躺在金币堆上
                    transform.SetParent(wagon.transform, true);
                    transform.rotation = wagon.transform.rotation * Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Quaternion.Euler(Random.Range(15f, 35f), 0f, 0f);
                    transform.position += wagon.transform.up * (0.2f * _scale * _grow);   // 底朝下立在金币堆上
                    Fuse = _wagonFuse;
                    Current = State.InWagon;
                    Sfx.Play("bomb_land", transform.position);
                }
                break;
            }

            case State.InWagon:
                Fuse -= dt;
                if (Fuse <= 0f || _director.Wagon == null)
                    Explode(_director.Wagon != null);
                break;

            case State.Held:
                if (_handAnchor == null)
                {
                    Release(Vector3.zero);
                    break;
                }
                transform.SetPositionAndRotation(_handAnchor.position, _handAnchor.rotation);
                Fuse -= dt;
                if (Fuse <= 0f)
                    Explode(false);
                break;

            case State.Free:
                FreeTick(dt);
                break;
        }
    }

    float LossyParentScale() => transform.parent != null ? Mathf.Max(1e-4f, transform.parent.lossyScale.y) : 1f;

    void FollowHand()
    {
        if (_follow == null)
        {
            if (Current == State.Carried)
                Recycle();
            return;
        }
        // 位置跟手，朝向保持竖直（跟着小人转身）
        Transform o = _owner != null ? _owner : _director.Room;
        transform.SetPositionAndRotation(_follow.position, Quaternion.LookRotation(o.forward, o.up));
    }

    void FreeTick(float dt)
    {
        _age += dt;
        Fuse -= dt;
        _velocity += Physics.gravity * dt;
        Vector3 step = _velocity * dt;
        Vector3 p = transform.position;
        // 碰到小人
        foreach (var m in _director.Active)
        {
            if (m.Dead || m.Held)
                continue;
            if ((m.BodyCenter - p).sqrMagnitude < 0.1f * 0.1f && _age > 0.08f)
            {
                Explode(false);
                return;
            }
        }
        // 地板、桌面、墙、火车、门架
        if (step.sqrMagnitude > 1e-8f && Physics.SphereCast(p, hitRadius, step.normalized, out RaycastHit hit, step.magnitude + 0.005f,
                SpellLayers.ProjectileAimMask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<Minion>() == null && hit.collider.GetComponentInParent<Bomb>() == null)
        {
            transform.position = p + step.normalized * hit.distance;
            Explode(false);
            return;
        }
        transform.position = p + step;
        transform.rotation = Quaternion.AngleAxis(Mathf.Clamp(_velocity.magnitude * 200f, 120f, 900f) * dt, _spinAxis) * transform.rotation;
        float floor = _director.FloorWorld(Vector2.zero).y;
        if (Fuse <= 0f || transform.position.y < floor - 0.3f || _age > 6f)
            Explode(false);
    }

    // ---------------------------------------------------------------- 爆炸

    /// <summary>
    /// 炸开。inWagon：在车斗里炸——炸飞金币、把车上的小人掀下去（不扣血）；
    /// 否则只炸附近的小人（扣血、炸飞），不伤金币。
    /// </summary>
    public void Explode(bool inWagon)
    {
        if (Current == State.Pooled)
            return;
        Vector3 c = transform.position;
        var d = _director;
        Exploded = true;
        Recycle();
        BombFx.Spawn(c, inWagon ? 0.3f : 0.36f);
        if (d == null)
            return;
        if (inWagon)
            d.BlastWagon(c, Random.Range(minCoins, maxCoins + 1));
        s_Tmp.Clear();
        s_Tmp.AddRange(d.Active);
        foreach (var m in s_Tmp)
        {
            if (m.Dead)
                continue;
            Vector3 to = m.BodyCenter - c;
            float dist = to.magnitude;
            if (dist > blastRadius)
                continue;
            float k = 1f - dist / blastRadius;
            to.y = 0f;
            if (to.sqrMagnitude < 1e-4f)
            {
                Vector2 r = Random.insideUnitCircle.normalized;
                to = new Vector3(r.x, 0f, r.y);
            }
            Vector3 v = inWagon
                ? to.normalized * 1.1f + Vector3.up * 1.5f
                : to.normalized * Mathf.Lerp(1.2f, 2.4f, k) + Vector3.up * Mathf.Lerp(1.8f, 3f, k);
            m.Punch(v, inWagon ? 0f : peakDamage * (0.4f + 0.6f * k));
        }
        // 连环爆炸：范围内别的炸药也炸
        for (int i = Live.Count - 1; i >= 0; i--)
        {
            if (i >= Live.Count)
                continue;
            var other = Live[i];
            if (other.Current != State.Carried && other.Current != State.Pooled && (other.transform.position - c).sqrMagnitude < blastRadius * blastRadius * 0.5f)
                other.Fuse = Mathf.Min(other.Fuse, 0.15f);
        }
    }

    static readonly List<Minion> s_Tmp = new();
}
