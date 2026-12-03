using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 车上的金币：车上的钱就是金币堆（<see cref="CoinPileGenerator"/>）里的金币数（<see cref="Count"/>），结算、工资、招安都读它。
/// 车里显示的是程序化金币堆（好看、只占 1 次绘制）；有人来拿时，在被拿的那枚的位置变出一枚真金币（<see cref="Coin"/>）交给他，
/// 同时从堆里去掉那一枚。金币堆里的金币用固定编号（uid）来认。
///  - 玩家：<see cref="FindFree"/> 找到手边可拿的一枚（上面没压着别的），悬停时 <see cref="ShowProxy"/> 把它变成浮起放大的替身，
///    捏住时 <see cref="TakeProxy"/> 正式拿走；
///  - 小人：<see cref="ReserveTop"/> 预约最上面的一枚（别人就拿不到），跳上车后 <see cref="TakeReserved"/>，被打断就 <see cref="CancelReservation"/>；
///  - 矿车被打中：<see cref="Spill"/>；
///  - 落进车斗、在堆上弹几下停稳的金币：<see cref="Absorb"/>（由 Coin 调用），按落点堆进金币堆。装满之后照收。
/// </summary>
[RequireComponent(typeof(MineWagonGenerator))]
public class WagonCoins : MonoBehaviour
{
    public static readonly List<WagonCoins> All = new();

    [Tooltip("是否接收落进车斗的金币。")]
    public bool acceptCoins = true;
    [Tooltip("变出来的真金币用的材质（调色板材质）。")]
    public Material coinMaterial;

    readonly Dictionary<int, object> _reserved = new();   // uid → 预约者
    Vector3 _lastPos;
    bool _hasLast;

    public MineWagonGenerator Wagon { get; private set; }
    public CoinPileGenerator Heap { get; private set; }
    public int Count => Heap != null ? Heap.Count : 0;
    /// <summary>车厢当前的速度（世界坐标，米/秒）。从车上拿下的金币继承它。</summary>
    public Vector3 Velocity { get; private set; }

    /// <summary>车上金币数变化时调用（参数是新的数量）。</summary>
    public event System.Action<int> CountChanged;

    void Awake()
    {
        Wagon = GetComponent<MineWagonGenerator>();
        Heap = GetComponentInChildren<CoinPileGenerator>(true);
        if (coinMaterial == null)
            coinMaterial = Wagon.paletteMaterial;
    }

    void OnEnable() => All.Add(this);
    void OnDisable() => All.Remove(this);

    void LateUpdate()
    {
        Vector3 p = transform.position;
        if (_hasLast && Time.deltaTime > 0f)
            Velocity = (p - _lastPos) / Time.deltaTime;
        _lastPos = p;
        _hasLast = true;
    }

    void Changed() => CountChanged?.Invoke(Count);

    bool IsReservedIndex(int index) => _reserved.ContainsKey(Heap.UidAt(index));

    // ---------------------------------------------------------------- 装车

    int _streak;
    float _lastAbsorb = -10f;

    /// <summary>真金币落进车斗停稳：按落点堆进金币堆，真金币回收。</summary>
    public void Absorb(Coin c)
    {
        Heap.Deposit(c.transform.position);
        // 连着进车的金币一枚比一枚高一点（1 秒内没有新的就回到原来的音高）
        _streak = Time.time - _lastAbsorb < 1f ? Mathf.Min(_streak + 1, 12) : 0;
        _lastAbsorb = Time.time;
        Sfx.Play("coin_into_wagon", c.transform.position, 1f, 1f + _streak * 0.035f);
        c.Recycle();
        Changed();
    }

    /// <summary>清空（重新开局）。</summary>
    public void Clear()
    {
        _reserved.Clear();
        Heap.SetCoins(0);
        Changed();
    }

    /// <summary>直接把车里的金币设成 n 枚（开局带的那一点）。</summary>
    public void SetCount(int n)
    {
        _reserved.Clear();
        Heap.SetCoins(n);
        Changed();
    }

    // ---------------------------------------------------------------- 玩家

    /// <summary>
    /// 离 point 最近、radius 以内、上面没压着别的金币的 uid；没有返回 -1。玩家用。
    /// 被小偷预约的也算（玩家优先）：以前跳过被预约的，而墙一破小偷就不断赶来、把最上面的几枚都订走，
    /// 玩家伸手进车斗一枚也拿不起来（2026-11-12 真机）。玩家拿走之后，订了它的小偷到时候改拿别的（见 TakeReserved）。
    /// </summary>
    public int FindFree(Vector3 point, float radius)
    {
        int i = Heap.FindFree(point, radius, null);
        return i < 0 ? -1 : Heap.UidAt(i);
    }

    /// <summary>这枚还在堆里、而且还能拿（上面没被新落下的金币压住）。</summary>
    public bool CanTake(int uid)
    {
        int i = Heap.IndexOf(uid);
        return i >= 0 && Heap.IsFree(i);
    }

    public Pose CoinPose(int uid) => Heap.CoinWorldPose(Heap.IndexOf(uid));

    /// <summary>悬停：把堆里的这一枚藏起来，在原处变出一枚替身（浮起、放大），挂在 holder 名下。数量不变。</summary>
    public Coin ShowProxy(int uid, object holder, float lift, float scale)
    {
        int i = Heap.IndexOf(uid);
        if (i < 0)
            return null;
        var pose = Heap.CoinWorldPose(i);
        Heap.SetHidden(i, true);
        var c = Coin.Get(coinMaterial);
        c.transform.SetPositionAndRotation(pose.position + Vector3.up * lift, pose.rotation);
        c.Hold(holder, null);
        c.transform.localScale = Vector3.one * scale;
        return c;
    }

    /// <summary>取消悬停：替身回收，堆里那一枚重新显示。</summary>
    public void HideProxy(int uid, Coin proxy)
    {
        int i = Heap.IndexOf(uid);
        if (i >= 0)
            Heap.SetHidden(i, false);
        if (proxy != null)
            proxy.Recycle();
    }

    /// <summary>捏住：替身正式拿走（挂到 attach 下），堆里那一枚去掉，数量减一。</summary>
    public bool TakeProxy(int uid, Coin proxy, object holder, Transform attach)
    {
        int i = Heap.IndexOf(uid);
        if (i < 0 || proxy == null)
            return false;
        Heap.RemoveCoin(i);
        _reserved.Remove(uid);
        proxy.transform.localScale = Vector3.one;
        proxy.Hold(holder, attach);
        Changed();
        return true;
    }

    // ---------------------------------------------------------------- 小人

    /// <summary>预约最上面一枚可拿的金币，返回它的 uid（-1 表示没有）。预约只在小偷之间有效，玩家照样能拿走它。</summary>
    public int ReserveTop(object who)
    {
        int i = Heap.TopFree(IsReservedIndex);
        if (i < 0)
            return -1;
        int uid = Heap.UidAt(i);
        _reserved[uid] = who;
        return uid;
    }

    /// <summary>拿走预约的那枚：在它的位置变出真金币，挂到 attach 下（小人的手）。</summary>
    public Coin TakeReserved(int uid, object who, Transform attach)
    {
        // 预约还在就用掉；预约没了（玩家先拿走了那一枚）就按"那一枚不能拿了"处理，换最上面的一枚
        bool mine = _reserved.TryGetValue(uid, out var owner) && owner == who;
        if (mine)
            _reserved.Remove(uid);
        else if (owner != null)
            return null;   // 这枚现在订给了别的小偷
        int i = mine ? Heap.IndexOf(uid) : -1;
        // 预约之后又有金币落在它上面（不能拿了），就换最上面的一枚
        if (i < 0 || !Heap.IsFree(i))
            i = Heap.TopFree(IsReservedIndex);
        if (i < 0)
            return null;
        var pose = Heap.CoinWorldPose(i);
        Heap.RemoveCoin(i);
        var c = Coin.Get(coinMaterial);
        c.transform.SetPositionAndRotation(pose.position, pose.rotation);
        c.Hold(who, attach);
        Changed();
        return c;
    }

    public void CancelReservation(object who)
    {
        var keys = new List<int>();
        foreach (var kv in _reserved)
            if (kv.Value == who)
                keys.Add(kv.Key);
        foreach (var k in keys)
            _reserved.Remove(k);
    }

    /// <summary>金币堆最上面那一枚的位置（世界坐标）。车上没有金币返回 false。</summary>
    public bool TryGetTop(out Vector3 position)
    {
        int i = Heap != null ? Heap.TopFree() : -1;
        position = i >= 0 ? Heap.CoinWorldPose(i).position : default;
        return i >= 0;
    }

    // ---------------------------------------------------------------- 撒出

    /// <summary>把最上面 n 枚撒出去（矿车被打中）。</summary>
    public void Spill(int n, Vector3 direction, float speed)
    {
        int done = 0;
        for (; done < n; done++)
        {
            int i = Heap.TopFree(IsReservedIndex);
            if (i < 0)
                break;
            var pose = Heap.CoinWorldPose(i);
            Heap.RemoveCoin(i);
            var c = Coin.Get(coinMaterial);
            Vector3 v = Velocity + (direction.normalized + Random.insideUnitSphere * 0.5f + Vector3.up).normalized * speed;
            c.Launch(pose.position + Vector3.up * 0.01f, pose.rotation, v, Random.insideUnitSphere * 10f);
        }
        if (done > 0)
            Sfx.Play("coin_spill", transform.position);
        if (done > 0)
            Changed();
    }

    /// <summary>
    /// 把最上面的几枚炸飞到指定的落点（炸药爆炸）：先定落点，再反算初速度，flightTime 秒后落到。
    /// 这样金币只会落在小人和玩家够得着的地面上，不会飞到柜子顶上。返回实际炸飞了几枚。
    /// </summary>
    public int SpillTo(IReadOnlyList<Vector3> targets, float flightTime)
    {
        int done = 0;
        for (; done < targets.Count; done++)
        {
            int i = Heap.TopFree(IsReservedIndex);
            if (i < 0)
                break;
            var pose = Heap.CoinWorldPose(i);
            Heap.RemoveCoin(i);
            var c = Coin.Get(coinMaterial);
            Vector3 from = pose.position + Vector3.up * 0.02f;
            float t = flightTime * Random.Range(0.85f, 1.15f);
            Vector3 v = (targets[done] - from) / t - 0.5f * t * Physics.gravity;
            c.Launch(from, pose.rotation, v, Random.insideUnitSphere * 12f);
        }
        if (done > 0)
            Sfx.Play("coin_spill", transform.position);
        if (done > 0)
            Changed();
        return done;
    }
}
