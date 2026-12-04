using System.Collections.Generic;
using UnityEngine;

/// <summary>金币的状态。</summary>
public enum CoinState
{
    /// <summary>在对象池里，没有显示。</summary>
    Pooled,
    /// <summary>动态刚体：被倒出、扔出、松手、从小人手里掉下、从车里撒出来。</summary>
    Flying,
    /// <summary>落在车外的地上停住了。玩家和小人都能捡；放太久会闪烁后消失。</summary>
    Loose,
    /// <summary>被玩家的手或小人拿着（运动学、不碰撞，挂在手上）。</summary>
    Held,
}

/// <summary>
/// 车外的一枚真金币：倒出来的、扔出去的、散落在地上的、被玩家或小人拿着的。
/// 车里的金币不是实例，而是程序化金币堆（<see cref="CoinPileGenerator"/>，由 <see cref="WagonCoins"/> 管理）：
/// 落进车斗、在堆上弹几下停稳的金币被吸收进堆里（<see cref="WagonCoins.Absorb"/>）；有人从堆里拿金币时再变出一枚真金币。
/// 外形用 <see cref="CoinShape"/> 的完整精度。
/// 碰撞层是 Debris（只和地板、车斗、其他碎块碰撞，不挡法术）。所有金币走对象池（<see cref="Get"/> / <see cref="Recycle"/>）。
/// </summary>
public class Coin : MonoBehaviour
{
    public const float Radius = 0.042f, Thickness = 0.018f;

    [Tooltip("散落在地上多久后消失（秒），最后 2 秒闪烁。")]
    public static float LooseLifetime = 20f;
    [Tooltip("同时存在的金币上限；超过时最早散落在地上的先回收。")]
    public static int MaxLive = 150;

    public CoinState State { get; private set; } = CoinState.Pooled;
    public Rigidbody Body { get; private set; }
    /// <summary>被谁预约了（小人准备偷时先预约，别人就拿不到）。</summary>
    public object ReservedBy { get; internal set; }
    /// <summary>拾荒者走到旁边却捡不到这一枚（卡在够不着的地方）：到这个时刻（Time.time）之前别的拾荒者不再选它，也不为它派新的拾荒者。</summary>
    [System.NonSerialized] public float skipUntil;
    /// <summary>拿着它的是谁（Held 时有值）。</summary>
    public object Holder { get; private set; }
    /// <summary>扔出时故意瞄向车沿（统计用）。</summary>
    public bool AimedAtRim { get; set; }

    /// <summary>金币落到车外地上停住时（统计"撒出"用）。</summary>
    public static event System.Action<Coin> BecameLoose;

    static readonly Stack<Coin> s_Pool = new();
    static readonly List<Coin> s_Live = new();
    static readonly List<Coin> s_Loose = new();
    static Mesh s_Full, s_Low;
    static PhysicsMaterial s_Physics;

    MeshFilter _mf;
    MeshRenderer _mr;
    BoxCollider _col;
    float _stateTime, _settle, _slowTime;
    float _killY = -50f;

    /// <summary>所有正在场景里的金币（不含池里的）。</summary>
    public static IReadOnlyList<Coin> Live => s_Live;
    /// <summary>散落在地上的金币。</summary>
    public static IReadOnlyList<Coin> LooseCoins => s_Loose;

    // ---------------------------------------------------------------- 共享资源

    public static Mesh FullMesh => s_Full != null ? s_Full : s_Full = BuildMesh(CoinShape.Detail.Full, "Coin.Full");
    public static Mesh LowMesh => s_Low != null ? s_Low : s_Low = BuildMesh(CoinShape.Detail.Pile, "Coin.Low");

    static Mesh BuildMesh(CoinShape.Detail detail, string name)
    {
        var b = new MeshBuilder();
        CoinShape.Add(b, Vector3.zero, Vector3.up, Radius, Thickness, 10, detail);
        var m = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        b.WriteTo(m);
        return m;
    }

    /// <summary>金币和车斗共用的物理材质：几乎不反弹、摩擦大，落进车斗就停住。</summary>
    public static PhysicsMaterial Physics
    {
        get
        {
            if (s_Physics == null)
                s_Physics = new PhysicsMaterial("Coin")
                {
                    bounciness = 0.05f,
                    dynamicFriction = 0.7f,
                    staticFriction = 0.9f,
                    bounceCombine = PhysicsMaterialCombine.Minimum,
                    frictionCombine = PhysicsMaterialCombine.Maximum,
                    hideFlags = HideFlags.DontSave,
                };
            return s_Physics;
        }
    }

    // ---------------------------------------------------------------- 对象池

    /// <summary>从池里取一枚金币（隐藏状态，调用 Launch / Hold 后才出现）。</summary>
    public static Coin Get(Material material)
    {
        if (s_Live.Count >= MaxLive && s_Loose.Count > 0)
            s_Loose[0].Recycle();
        Coin c = null;
        while (s_Pool.Count > 0 && c == null)
            c = s_Pool.Pop();
        if (c == null)
            c = Create();
        c._mr.sharedMaterial = material;
        c.gameObject.SetActive(true);
        s_Live.Add(c);
        return c;
    }

    static Coin Create()
    {
        // 先建好、摆好再加刚体：项目关掉了 autoSyncTransforms，先加刚体再挪 transform 的话物理里的位置可能还在原点
        var go = new GameObject("Coin");
        int debris = LayerMask.NameToLayer("Debris");
        if (debris >= 0)
            go.layer = debris;
        var c = go.AddComponent<Coin>();
        c._mf = go.AddComponent<MeshFilter>();
        c._mr = go.AddComponent<MeshRenderer>();
        c._mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        c._col = go.AddComponent<BoxCollider>();
        c._col.size = new Vector3(Radius * 2f, Thickness, Radius * 2f);
        c._col.sharedMaterial = Physics;
        c.Body = go.AddComponent<Rigidbody>();
        c.Body.mass = 0.02f;
        c.Body.linearDamping = 0.05f;
        c.Body.angularDamping = 0.5f;
        c.Body.isKinematic = true;
        go.SetActive(false);
        return c;
    }

    /// <summary>放回对象池。会先从所在的车里移除。</summary>
    public void Recycle()
    {
        if (State == CoinState.Pooled)
            return;
        s_Live.Remove(this);
        s_Loose.Remove(this);
        ReservedBy = null;
        Holder = null;
        State = CoinState.Pooled;
        transform.SetParent(null, false);
        transform.localScale = Vector3.one;
        _mr.enabled = true;
        Body.isKinematic = true;
        gameObject.SetActive(false);
        s_Pool.Push(this);
    }

    /// <summary>
    /// 场景重新载入（调整房间、重新扫描之后）金币对象都被销毁了，但这三个静态表还留着它们：
    /// 下一次 RecycleAll 碰到已销毁的金币就抛异常，装金币站建到一半停下，火车不发车（2026-11-24 真机上出过）。
    /// 所以每次场景卸载时清空。
    /// </summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        ClearStatics();
        UnityEngine.SceneManagement.SceneManager.sceneUnloaded -= OnSceneUnloaded;
        UnityEngine.SceneManagement.SceneManager.sceneUnloaded += OnSceneUnloaded;
    }

    static void OnSceneUnloaded(UnityEngine.SceneManagement.Scene _) => ClearStatics();

    static void ClearStatics()
    {
        s_Pool.Clear();
        s_Live.Clear();
        s_Loose.Clear();
    }

    /// <summary>回收场景里所有金币（重新开局时用）。</summary>
    public static void RecycleAll()
    {
        s_Live.RemoveAll(c => c == null);
        s_Loose.RemoveAll(c => c == null);
        for (int i = s_Live.Count - 1; i >= 0; i--)
            s_Live[i].Recycle();
    }

    // ---------------------------------------------------------------- 状态切换

    void SetState(CoinState s)
    {
        if (State == CoinState.Loose && s != CoinState.Loose)
        {
            s_Loose.Remove(this);
            _mr.enabled = true;
        }
        State = s;
        _stateTime = 0f;
        _settle = 0f;
        _slowTime = 0f;
        if (s == CoinState.Loose)
            s_Loose.Add(this);
        _mf.sharedMesh = FullMesh;
    }

    /// <summary>变成动态刚体飞出去。killY：掉到这个高度以下直接回收（掉出房间）。</summary>
    public void Launch(Vector3 position, Quaternion rotation, Vector3 velocity, Vector3 angularVelocity, float killY = float.NaN)
    {
        Holder = null;
        ReservedBy = null;
        if (!float.IsNaN(killY))
            _killY = killY;
        // 先脱离父物体再把大小设回 1。顺序反了的话，挂在小人手上（小人只有 0.14 倍大，手骨还有自己的缩放）的金币
        // 脱手时会保留那个缩放，变成原来的千分之一：看不见，但还在那儿，收集者照样走过去捡（2026-11-12 真机）。
        transform.SetParent(null, true);
        transform.localScale = Vector3.one;
        transform.SetPositionAndRotation(position, rotation);
        Body.isKinematic = false;
        Body.detectCollisions = true;
        Body.interpolation = RigidbodyInterpolation.Interpolate;
        Body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        Body.position = position;
        Body.rotation = rotation;
        Body.linearVelocity = velocity;
        Body.angularVelocity = angularVelocity;
        SetState(CoinState.Flying);
    }

    /// <summary>被拿起：挂到 attach 下（null 表示原地不动），不参与碰撞。</summary>
    public void Hold(object holder, Transform attach)
    {
        Holder = holder;
        ReservedBy = null;
        Body.collisionDetectionMode = CollisionDetectionMode.Discrete; // 运动学刚体不支持 ContinuousDynamic
        Body.isKinematic = true;
        Body.detectCollisions = false;
        Body.interpolation = RigidbodyInterpolation.None;
        transform.SetParent(attach, true);
        SetState(CoinState.Held);
    }

    /// <summary>松手：带着给定速度飞出去。</summary>
    public void Release(Vector3 velocity, Vector3 angularVelocity) =>
        Launch(transform.position, transform.rotation, velocity, angularVelocity);

    /// <summary>落地、磕到车沿的叮当声。撞得越重越响；很轻的蹭和滚不出声。</summary>
    void OnCollisionEnter(Collision c)
    {
        float v = c.relativeVelocity.magnitude;
        if (v > 0.5f && State != CoinState.Held)
        {
            // 磕在矿车上是铁皮声，别的地方是地板声
            bool cart = c.collider.GetComponentInParent<MineWagonGenerator>() != null;
            Sfx.Play(cart ? Sfx.Or("coin_hit_rim", "coin_hit_floor") : "coin_hit_floor", transform.position, Mathf.InverseLerp(0.5f, 3f, v) * 0.7f + 0.3f);
        }
    }

    // ---------------------------------------------------------------- 每帧

    void Update()
    {
        _stateTime += Time.deltaTime;
        switch (State)
        {
            case CoinState.Flying:
            case CoinState.Loose:
                UpdateDynamic();
                break;
        }
    }

    void UpdateDynamic()
    {
        if (transform.position.y < _killY)
        {
            Recycle();
            return;
        }
        float speed2 = Body.linearVelocity.sqrMagnitude;
        // 落进某辆车的车斗（金币堆可能冒出车口，所以车口以上一段也算）、在堆上弹几下慢下来 → 吸收进金币堆
        foreach (var w in WagonCoins.All)
        {
            if (!w.acceptCoins || !w.Wagon.InBin(transform.position, 0.5f))
                continue;
            _settle += speed2 < 0.2f * 0.2f ? Time.deltaTime : 0f;
            if (_settle > 0.2f || _stateTime > 4f)
                w.Absorb(this);
            return;
        }
        _settle = 0f;

        if (State == CoinState.Flying)
        {
            _slowTime = speed2 < 0.05f * 0.05f ? _slowTime + Time.deltaTime : 0f;
            if (_slowTime > 0.4f || _stateTime > 8f)
            {
                SetState(CoinState.Loose);
                BecameLoose?.Invoke(this);
            }
            return;
        }

        // Loose：最后 2 秒闪烁，然后消失
        float left = LooseLifetime - _stateTime;
        if (left <= 0f)
        {
            Sfx.Play("coin_vanish", transform.position);
            Recycle();
        }
        else if (left < 2f)
            _mr.enabled = Mathf.Repeat(_stateTime * 8f, 1f) < 0.6f;
        // 被碰了又动起来就回到飞行状态
        if (speed2 > 0.3f * 0.3f)
            SetState(CoinState.Flying);
    }
}
