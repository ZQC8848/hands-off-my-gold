using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人的总管：轨道规划好之后，用同一份房间数据建寻路网格；地上有散落金币时放拾荒者进场；负责小人的对象池和统计。
/// 小人都挂在轨道物体下面（它在房间根节点下、局部坐标就是房间坐标）。
/// 现在小人从房间边缘（贴墙的可走格子）进出；以后接上破墙，改成从墙洞进出。
/// </summary>
public class MinionDirector : MonoBehaviour
{
    public RoomTrackGenerator track;
    public GameObject scavengerPrefab;
    [Tooltip("金币的材质（调色板），小人掉金币时用。")]
    public Material coinMaterial;
    [Tooltip("小人相对素材包原始尺寸的缩放。")]
    public float minionScale = 0.14f;

    [Header("拾荒者")]
    [Tooltip("同时在场的拾荒者上限。")]
    public int maxScavengers = 8;
    [Tooltip("地上出现金币后隔多久放一个拾荒者进来（秒）。")]
    public float scavengerDelay = 0.8f;
    [Tooltip("进场点离目标金币至少这么远（米），让玩家有反应时间。")]
    public float minSpawnDistance = 2.5f;

    [Header("小偷")]
    public GameObject thiefPrefab;
    [Tooltip("同时在场的小偷上限。")]
    public int maxThieves = 3;
    [Tooltip("车上有金币时，每隔多久放一个小偷进来（秒）。")]
    public float thiefInterval = 5f;
    [Header("大块头和飞毛腿")]
    public GameObject brutePrefab;
    [Tooltip("每个装金币站开始倒金币后，过这么多秒来一个大块头。")]
    public float bruteDelay = 5f;
    [Tooltip("每个装金币站之后来几个大块头（GameRun 按 spawnScale 设）。")]
    public int brutesPerStation = 1;
    public GameObject sprinterPrefab;
    [Tooltip("车上有金币时，每隔多久来一群飞毛腿（秒），以及一群几个。")]
    public float sprinterPackInterval = 22f;
    public int sprinterPackSize = 3;
    [Header("炸药手")]
    public GameObject bomberPrefab;
    [Tooltip("车上的金币达到这么多枚才会来炸药手。")]
    public int bomberMinCoins = 6;
    [Tooltip("条件满足后过多久来第一个，以及上一个离场（或倒下）后隔多久再来（秒）。同时只有一个。")]
    public float bomberDelay = 12f, bomberInterval = 20f;

    [Header("笨鹅")]
    public GameObject goosePrefab;
    [Tooltip("第一个装金币站倒金币后过多久来第一只，以及之后每隔多久再来一只（秒）。")]
    public float gooseDelay = 8f, gooseInterval = 6f;
    [Tooltip("场上同时最多几只鹅（满了就等有鹅离场或被打下来）。")]
    public int maxGeese = 3;
    [Tooltip("鹅相对模型原始尺寸的缩放。")]
    public float gooseScale = 1f;

    [Tooltip("矿车上的站位（车斗开口上的位置，u 沿车宽、v 沿车长，范围 -1 到 1）。同一时间车上最多站这么多个小偷。")]
    public Vector2[] seats = { new Vector2(0f, -0.6f), new Vector2(0f, 0.6f), new Vector2(0f, 0f) };

    [Header("测试用")]
    [Tooltip("每隔这么多秒在地面上随机掉一枚金币（0 = 关）。只为了在编辑器里一次看到很多拾荒者，正式场景里保持 0。")]
    public float debugCoinInterval;
    [Tooltip("测试掉金币时，地上最多同时有这么多枚。")]
    public int debugMaxLooseCoins = 12;

    /// <summary>
    /// 这一关放不放这几种敌人（一局五关里逐关解锁，GameRun 在每关开始时设）。默认都放。
    /// </summary>
    [System.NonSerialized] public bool allowBrute = true, allowSprinter = true, allowBomber = true, allowGoose = true;

    public static MinionDirector Instance { get; private set; }
    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    public MinionNavGrid Grid { get; private set; }
    /// <summary>破墙的总管。房间里有可破的墙时小人走墙洞，否则（编辑器里的实验场景）从贴墙的格子进出。</summary>
    public BreachDirector Breach { get; private set; }
    bool ViaHoles => Breach != null && Breach.Active;
    /// <summary>小人是不是从墙洞进出（没有可破的墙时从贴墙的格子进出）。</summary>
    public bool UsesHoles => ViaHoles;
    /// <summary>入口表的版本：出入口有增减或者挪了位置就变。逃跑的小人靠它知道该重新选出口了。</summary>
    public int ExitVersion => Breach != null ? Breach.HolesVersion : 0;
    /// <summary>p（房间坐标）旁边现在有没有能跳出去的墙洞。</summary>
    public bool HasExitAt(Vector2 p) => ViaHoles && Breach.HoleAt(p, 0.5f) != null;

    [Tooltip("车上没有金币时，房间里最多有几个闲逛的普通小偷（只在小人走墙洞的房间里有；0 = 没金币就不来）。")]
    public int idleThieves = 3;

    [Header("同屏上限")]
    [Tooltip("场上最多同时有几个小人（敌人和友军一起算）。到了上限就不再放新的敌人进来。")]
    public int maxActive = 25;

    [Header("雇佣兵（友军，只在商店里买）")]
    public GameObject magePrefab;
    public GameObject collectorPrefab;
    public GameObject chargerPrefab;
    [Tooltip("开局直接带上这些雇佣兵（测试用）。正常是空的：雇佣兵在商店里买（ShopGoods）。带上的也算已雇的人数，商店的价格跟着涨。")]
    public List<AllySpec> startAllies = new();

    public enum AllyKind { Mage, Collector, Charger }

    [System.Serializable]
    public struct AllySpec
    {
        public AllyKind kind;
        [Tooltip("法师的元素（收集者不用）。")]
        public MageElement element;
    }

    readonly List<AllySpec> _hired = new();
    bool _startAlliesHired;

    /// <summary>场上还能不能再放一个敌人（没到同屏上限）。同屏上限只算敌人，雇佣兵不占名额（用户 2026-11-12）。</summary>
    bool HasRoom
    {
        get
        {
            if (SpawnsStopped)
                return false;
            int enemies = 0;
            foreach (var m in _active)
                if (!m.Friendly) enemies++;
            return enemies < maxActive;
        }
    }

    /// <summary>
    /// 火车到终点了：不再放新的敌人进来（用户 2026-11-12）。场上剩下的敌人离场或者被打倒之后这一关才算结束。
    /// 重新开局时自动清掉。
    /// </summary>
    [System.NonSerialized] public bool SpawnsStopped;

    /// <summary>场上还有几个敌人（小人和鹅）。</summary>
    public int EnemyCount
    {
        get
        {
            int n = Goose.Live.Count;
            foreach (var m in _active)
                if (!m.Friendly) n++;
            return n;
        }
    }

    /// <summary>这一关赢了：雇佣兵欢呼。</summary>
    public void Celebrate(float seconds)
    {
        foreach (var m in _active)
            if (m.Friendly && !m.Dead)
                m.Cheer(seconds);
    }

    /// <summary>已经雇了几个雇佣兵（商店按它定价）。雇佣兵不设上限（用户 2026-11-12）。</summary>
    public int HiredCount => _hired.Count;

    /// <summary>
    /// 雇一个雇佣兵（商店调用）：记下来，并马上放到场上 —— near（房间坐标）不为空时放在它附近的地面上，否则放在矿车旁边。
    /// 找不到能站的地方时返回 null（已经记下了，下一局开始时会出现在矿车旁边）。
    /// 每关开始、重新开局时已经雇的会重新出现在矿车旁边。
    /// </summary>
    public Minion HireAlly(AllySpec spec, Vector2? near = null, float height = 0f)
    {
        _hired.Add(spec);
        return SpawnAlly(spec, _hired.Count - 1, near, height);
    }

    /// <summary>解雇所有雇佣兵（一整局结束时）。</summary>
    public void DismissAllies()
    {
        _hired.Clear();
        _tmp.Clear();
        _tmp.AddRange(_active);
        foreach (var m in _tmp)
            if (m.Friendly)
                Despawn(m);
    }

    /// <summary>已经雇的雇佣兵全部重新放到矿车旁边（新的一关、重新开局）。</summary>
    void RespawnAllies()
    {
        if (!_startAlliesHired)
        {
            _startAlliesHired = true;
            foreach (var s in startAllies)
                _hired.Add(s);
        }
        _tmp.Clear();
        _tmp.AddRange(_active);
        foreach (var m in _tmp)
            if (m.Friendly)
                Despawn(m);
        for (int i = 0; i < _hired.Count; i++)
            SpawnAlly(_hired[i], i);
    }

    Minion SpawnAlly(AllySpec spec, int index, Vector2? near = null, float height = 0f)
    {
        if (near.HasValue)
            Sfx.Play2D("ally_spawn");
        var prefab = spec.kind == AllyKind.Mage ? magePrefab : spec.kind == AllyKind.Collector ? collectorPrefab : chargerPrefab;
        if (prefab == null || Grid == null || Wagon == null)
            return null;
        // 矿车周围一圈里找一个能站的地面格子，几个雇佣兵错开方向
        Vector2 cart = ToRoom(Wagon.transform.position);
        int node = -1;
        bool placed = false;
        if (near.HasValue)
        {
            // 商店里刚买下：就站在商品原来的位置（柜台的台面上），自己再跳下来；那里站不了就放在旁边最近的地面上
            int n = Grid.NearestNode(near.Value, height, 0.6f);
            if (n < 0 || Grid.IsTrack(n))
                n = Grid.NearestNode(near.Value, 0f, 1.5f);
            if (n >= 0 && !Grid.IsTrack(n))
            {
                node = n;
                placed = true;
            }
        }
        for (int k = 0; k < 12 && node < 0; k++)
        {
            float a = (index * 2.4f + k * 0.9f);
            int n = Grid.NearestNode(cart + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (0.8f + 0.15f * k), 0f, 0.4f);
            if (n >= 0 && n < Grid.CellCount && Grid.walkable[n])
                node = n;
        }
        if (node < 0)
            return null;
        var m = Take(prefab, spec.kind == AllyKind.Mage ? $"Mage ({spec.element})" : spec.kind.ToString());
        if (m is Mage mage)
            mage.element = spec.element;
        m.allySlot = index;
        m.Init(this, placed ? Grid.NodePos(node) : Grid.Center(node), minionScale);
        if (placed)
            m.PlaceOn(node, near.Value);
        _active.Add(m);
        return m;
    }

    [Header("墙外小镇")]
    [Tooltip("小人从镇上的门窗、屋顶出来，比原来在洞外 3 米出现要多跑一段。各种小人的第一次出场和按时间触发的撞墙都提前这么多秒，补上这段路。")]
    public float townLead = 5f;
    TownSpawns _town;
    bool _townSearched;
    /// <summary>墙外小镇的刷新点（场景里没有小镇时为空，小人照旧在洞外出现）。</summary>
    /// <summary>
    /// 墙外的地面比房间地板高多少（房间坐标，一般是略低的负数）。墙外的小人脚踩在这个高度上。
    /// 小镇的地面和房间地板不是同一个来源（小镇按房间扫描的地板摆，小人的地板来自铁轨的房间布局），
    /// 以前墙外的小人一律按房间地板的高度跑，真机上看着比镇上的地面高（2026-11-12）。没有小镇时是 0。
    /// </summary>
    public float OutsideY
    {
        get
        {
            var town = Town;
            return town != null ? WorldToRoom3(new Vector3(0f, town.GroundWorldY, 0f) + Vector3.Scale(Room.position, new Vector3(1f, 0f, 1f))).y : 0f;
        }
    }

    public TownSpawns Town
    {
        get
        {
            if (!_townSearched)
            {
                _townSearched = true;
                _town = FindFirstObjectByType<TownSpawns>(FindObjectsInactive.Include);
            }
            return _town;
        }
    }
    /// <summary>有小镇刷新点时的提前量，没有时是 0。</summary>
    public float TownLead => Town != null && Town.points.Count > 0 ? townLead : 0f;

    Vector3 WorldToRoom3(Vector3 world)
    {
        Vector3 p = Room.InverseTransformPoint(world);
        return new Vector3(p.x, p.y - FloorY, p.z);
    }
    public Transform Room => track.transform;
    public float FloorY { get; private set; }
    /// <summary>被小人带出房间的金币总数。</summary>
    public int Stolen { get; private set; }
    public int Killed { get; private set; }
    public IReadOnlyList<Minion> Active => _active;

    readonly List<Minion> _active = new();
    TrackStations _stations;
    TrackRunner _runner;
    Bounds[] _carBounds;                                   // 每节车在自己局部坐标里的包围盒
    readonly List<MinionNavGrid.Rect2> _carRects = new();  // 贴地的车厢占的地面
    float _obstacleTimer;
    [Tooltip("绕开火车时，在车身外面再留出的距离（米，大约是小人的半径）。")]
    public float trainMargin = 0.1f;
    int _stationsVersion = -1;
    readonly Stack<Scavenger> _pool = new();
    readonly Dictionary<GameObject, Stack<Minion>> _pools = new();     // 按预制体分的对象池（拾荒者除外）
    readonly Dictionary<Minion, GameObject> _source = new();
    float _bomberWait = -1f;
    float _gooseWait = -1f;
    bool _gooseUnlocked;
    readonly Stack<Goose> _goosePool = new();
    /// <summary>被打下来的鹅的数量。</summary>
    public int GeeseDowned { get; private set; }
    float _bruteTimer = -1f, _sprinterWait;
    WagonShake _wagonShake;
    Thief[] _seatOwner;
    float _thiefWait;
    bool _hadCoins;
    readonly List<Minion> _tmp = new();

    /// <summary>矿车和车上的金币（从站点脚本拿）。</summary>
    public MineWagonGenerator Wagon => _stations != null ? _stations.wagon : null;
    public WagonCoins Coins => _stations != null ? _stations.coins : null;
    /// <summary>这一局因为金币被偷光而失败。</summary>
    public bool Failed { get; private set; }
    float _wait, _debugCoin;

    /// <summary>玩家在商店里：不刷新小人、不推进这一局的进度。盟友自己照常行动。</summary>
    public bool ShopPaused;

    /// <summary>
    /// 火车到终点（用户 2026-11-23）：场上的敌人和鹅当场消失，各自原地留下一团烟。盟友留着。
    /// 手里拿着的金币跟着一起没了，不算被偷走。
    /// </summary>
    public void VanishEnemies()
    {
        int n = 0;
        foreach (var m in _active)
            if (!m.Friendly && m.gameObject.activeInHierarchy)
            {
                BombFx.Smoke(m.transform.position + Vector3.up * 0.14f, 0.2f);
                n++;
            }
        foreach (var g in Goose.Live)
            if (g != null && g.gameObject.activeInHierarchy)
            {
                BombFx.Smoke(g.transform.position + Vector3.up * 0.1f, 0.2f);
                n++;
            }
        ClearEnemies();
        if (n > 0)
            Sfx.Play2D("enemies_vanish");
        Debug.Log($"[MinionDirector] 火车到终点：{n} 个敌人原地消失");
    }

    /// <summary>把场上的敌人、鹅、炸药都清掉（进商店时用）。盟友留着。</summary>
    public void ClearEnemies()
    {
        _tmp.Clear();
        foreach (var m in _active)
            if (!m.Friendly)
                _tmp.Add(m);
        foreach (var m in _tmp)
            Despawn(m);
        for (int i = Goose.Live.Count - 1; i >= 0; i--)
        {
            var g = Goose.Live[i];
            g.Clear();
            _goosePool.Push(g);
        }
        Bomb.RecycleAll();
        _queue.Clear();
    }

    void Update()
    {
        if (track == null || track.Room == null || track.Length <= 0f || ShopPaused)
            return;
        if (_stations == null)
        {
            _stations = GetComponent<TrackStations>();
            if (_stations != null)
            {
                _stations.RunRestarted += OnRunRestarted;
                _stations.StationPoured += () =>
                {
                    _bruteTimer = bruteDelay;
                    _gooseUnlocked = true;
                };
            }
        }
        // 站点摆好（或重新摆过）之后再建图：立柱是障碍
        int version = _stations != null ? _stations.BuildVersion : 0;
        if (Grid == null || version != _stationsVersion)
        {
            if (_stations != null && version == 0)
                return;
            _stationsVersion = version;
            BuildGrid();
        }
        UpdateTrain();
        if (debugCoinInterval > 0f)
        {
            _debugCoin += Time.deltaTime;
            if (_debugCoin >= debugCoinInterval && Coin.LooseCoins.Count < debugMaxLooseCoins)
            {
                _debugCoin = 0f;
                DropTestCoin();
            }
        }
        UpdateThieves();
        RerouteOutside();
        if (scavengerPrefab == null)
            return;

        // 地上没人要的金币比在场（还没捡到东西）的拾荒者多，就再放一个
        // 只数拾荒者真的拿得到的：金币旁边能站的地方要和铁轨所在的那片地面连通（拾荒者从墙洞进来落在这片地面上）。
        // 以前只看"旁边有没有能站的格子"，一枚够不着的金币（孤立的台面上、被围住的角落里）会一个接一个地招来拾荒者，
        // 它们进来在墙边干等、空手离开（用户 2026-12-04 看到的"卡在墙边"）。
        int free = 0;
        int mainRegion = Grid != null && Grid.trackPos.Length > 0 ? Grid.region[2 * Grid.CellCount] : -1;
        foreach (var c in Coin.LooseCoins)
        {
            if (c.ReservedBy != null || Time.time < c.skipUntil)
                continue;
            int node = NodeOf(c);
            if (node >= 0 && (mainRegion < 0 || Grid.region[node] == mainRegion))
                free++;
        }
        int seeking = 0, scavengers = 0;
        foreach (var m in _active)
            if (m is Scavenger s && !s.Dead)
            {
                scavengers++;
                if (s.Current == Scavenger.State.Seek)
                    seeking++;
            }
        if (free > seeking && scavengers < maxScavengers)
        {
            _wait += Time.deltaTime;
            if (_wait >= scavengerDelay)
            {
                _wait = 0f;
                SpawnScavenger();
            }
        }
        else
        {
            _wait = 0f;
        }
    }

    void BuildGrid()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        FloorY = track.Room.floorY;
        Grid = MinionNavGrid.Build(track.Room, track, _stations != null ? _stations.PostFeet : null);
        BuildTableTops();
        if (Breach == null)
        {
            Breach = GetComponent<BreachDirector>();
            if (Breach == null && FindFirstObjectByType<RoomWalls>() != null)
                Breach = gameObject.AddComponent<BreachDirector>();
        }
        if (Breach != null)
            Breach.BeginLevel();
        if (ViaHoles)
        {
            // 从镇上跑过来要多花几秒，第一批提前出发
            _thiefWait += TownLead;
            _sprinterWait += TownLead;
        }
        RespawnAllies();
        int walk = 0;
        foreach (bool w in Grid.walkable)
            if (w) walk++;
        int tables = 0;
        foreach (bool w in Grid.tableWalkable)
            if (w) tables++;
        Debug.Log($"[MinionDirector] 寻路图 {Grid.nx}×{Grid.ny}：地面 {walk} 格，桌面 {tables} 格，铁轨 {Grid.trackPos.Length} 个节点，贴墙 {Grid.edgeCells.Count} 格，立柱 {(_stations != null ? _stations.PostFeet.Count : 0)} 根，用时 {sw.Elapsed.TotalMilliseconds:F1} ms");
    }

    Transform _tableTops;

    /// <summary>
    /// 给小人能上去的家具（桌子）的顶面各放一块薄的碰撞体（RoomFloor 层）：
    /// 金币能落在桌面上，朝桌面打的弹体也会落在桌面上。只做顶面，因为扫描数据里只有顶面的位置可靠。
    /// </summary>
    void BuildTableTops()
    {
        if (_tableTops != null)
        {
            foreach (var c in _tableTops.GetComponentsInChildren<Collider>())
                SpellLayers.FurnitureTops.Remove(c);
            Destroy(_tableTops.gameObject);
        }
        _tableTops = new GameObject("TableTops").transform;
        _tableTops.SetParent(Room, false);
        int layer = LayerMask.NameToLayer("RoomFloor");
        foreach (var b in track.Room.boxes)
        {
            if (b.kind != RoomLayout.BoxKind.Bridgeable)
                continue;
            var go = new GameObject("TableTop");
            if (layer >= 0)
                go.layer = layer;
            go.transform.SetParent(_tableTops, false);
            go.transform.localPosition = new Vector3(b.center.x, b.topY - 0.02f, b.center.y);
            go.transform.localRotation = Quaternion.LookRotation(new Vector3(-b.axisX.y, 0f, b.axisX.x), Vector3.up);
            var top = go.AddComponent<BoxCollider>();
            top.size = new Vector3(b.half.x * 2f, 0.04f, b.half.y * 2f);
            SpellLayers.FurnitureTops.Add(top);   // 法术的射线跳过它（特效直接穿过家具），金币和碎块照样落在上面
        }
    }

    /// <summary>
    /// 小人够得着这枚金币时要站的节点（没有返回 -1）。金币可能滚到立柱脚下、家具边上这些走不进去的地方，
    /// 所以在金币周围 <see cref="CoinReach"/> 米内找最近的能站的地方。
    /// </summary>
    public int NodeOf(Coin c) => Grid.NearestNode(ToRoom(c.transform.position), HeightOf(c.transform.position), CoinReach);
    public const float CoinReach = 0.45f;

    /// <summary>世界坐标里的一点离地板的高度。</summary>
    public float HeightOf(Vector3 world) => Mathf.Max(0f, Room.InverseTransformPoint(world).y - FloorY);

    public Vector2 ToRoom(Vector3 world)
    {
        Vector3 p = Room.InverseTransformPoint(world);
        return new Vector2(p.x, p.z);
    }

    /// <summary>离 from 最近、同一连通块里的贴墙格子（小人从这里离开）。</summary>
    public bool TryGetExit(Vector2 from, float fromHeight, out Vector2 exit)
    {
        exit = default;
        int me = Grid.NearestNode(from, fromHeight);
        if (me < 0)
            return false;
        if (ViaHoles)
        {
            // 从最近的墙洞出去（到了洞前由 Exit 接手，跳出去）
            var hole = Breach.NearestExit(from, Grid.region[me]);
            if (hole == null)
                return false;
            exit = new Vector2(hole.land.x, hole.land.z);
            return true;
        }
        float best = float.MaxValue;
        foreach (int k in Grid.edgeCells)
        {
            if (Grid.region[k] != Grid.region[me])
                continue;
            float d = (Grid.Center(k) - from).sqrMagnitude;
            if (d < best)
            {
                best = d;
                exit = Grid.Center(k);
            }
        }
        return best < float.MaxValue;
    }

    void SpawnScavenger()
    {
        if (!HasRoom)
            return;
        // 目标：离任意一枚没人要的金币最近的那枚；进场点：同一连通块里、离它不太近的贴墙格子里最近的一个
        Coin target = null;
        int coinCell = -1;
        foreach (var c in Coin.LooseCoins)
        {
            if (c.ReservedBy != null)
                continue;
            coinCell = NodeOf(c);
            if (coinCell >= 0)
            {
                target = c;
                break;
            }
        }
        if (target == null)
            return;
        Vector2 coin = ToRoom(target.transform.position);
        if (ViaHoles)
        {
            var hole = Breach.PickEntry(coin, 1);
            if (hole == null || Grid.region[hole.landNode] != Grid.region[coinCell])
                return;
            var sc = (Scavenger)Take(scavengerPrefab, "Scavenger");
            sc.Init(this, new Vector2(hole.land.x, hole.land.z), minionScale);
            _active.Add(sc);
            SendThrough(sc, hole);
            return;
        }
        int pick = -1;
        float best = float.MaxValue;
        float min2 = minSpawnDistance * minSpawnDistance;
        for (int n = 0; n < Grid.edgeCells.Count; n++)
        {
            int k = Grid.edgeCells[n];
            if (Grid.region[k] != Grid.region[coinCell])
                continue;
            float d = (Grid.Center(k) - coin).sqrMagnitude;
            if (d >= min2 && d < best)
            {
                best = d;
                pick = k;
            }
        }
        if (pick < 0)
            return;
        Scavenger s = null;
        while (_pool.Count > 0 && s == null)
            s = _pool.Pop();
        if (s == null)
        {
            var go = Instantiate(scavengerPrefab, Room);
            go.name = "Scavenger";
            s = go.GetComponent<Scavenger>();
            if (s == null)
                s = go.AddComponent<Scavenger>();
        }
        s.Init(this, Grid.Center(pick), minionScale);
        // 进场时面朝金币
        Vector2 dir = coin - s.Pos;
        s.transform.localRotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y), Vector3.up);
        _active.Add(s);
    }

    // ---------------------------------------------------------------- 小偷

    void UpdateThieves()
    {
        var coins = Coins;
        if (thiefPrefab == null || coins == null || Wagon == null || Failed)
            return;
        // 金币被偷光不算失败（用户 2026-11-12）：游戏继续，车接着开，到下一个装金币站又有金币；
        // 这期间小偷没东西可偷，在房间里闲逛（下面 Count == 0 的那一段）。只记一条日志
        if (coins.Count > 0)
            _hadCoins = true;
        else if (_hadCoins && Stolen > 0)
        {
            _hadCoins = false;
            Sfx.Play2D("wagon_empty");
            Debug.Log($"[MinionDirector] 车上的金币被偷光了（不算失败，继续）：累计被带走 {Stolen} 枚，击倒 {Killed} 个");
        }
        if (coins.Count == 0)
        {
            // 车上还没有金币：走墙洞的房间里，墙一破就有普通小偷进来闲逛（最多 idleThieves 个），别的小人等有金币了再来
            if (!ViaHoles || idleThieves <= 0)
            {
                _thiefWait = 0f;
                return;
            }
            int idle = 0;
            foreach (var m in _active)
                if (m is Thief && !m.Dead)
                    idle++;
            if (idle >= idleThieves)
                return;
            _thiefWait += Time.deltaTime;
            if (_thiefWait < thiefInterval)
                return;
            _thiefWait = 0f;
            Spawn(thiefPrefab, "Thief");
            return;
        }
        // 大块头：每个装金币站倒金币之后来一个
        if (_bruteTimer >= 0f)
        {
            _bruteTimer -= Time.deltaTime;
            if (_bruteTimer < 0f && brutePrefab != null && allowBrute)
                for (int i = 0; i < Mathf.Max(1, brutesPerStation); i++)
                    Spawn(brutePrefab, "Brute");
        }
        // 飞毛腿：隔一阵来一群
        if (sprinterPrefab != null && allowSprinter)
        {
            _sprinterWait += Time.deltaTime;
            if (_sprinterWait >= sprinterPackInterval)
            {
                _sprinterWait = 0f;
                for (int i = 0; i < sprinterPackSize; i++)
                    Spawn(sprinterPrefab, "Sprinter");
            }
        }
        // 笨鹅：第一个装金币站之后才有，场上最多 maxGeese 只，每隔 gooseInterval 秒补一只
        if (goosePrefab != null && allowGoose && _gooseUnlocked && !SpawnsStopped && (!ViaHoles || Breach.HasCeilingHole))
        {
            if (_gooseWait < 0f)
                _gooseWait = Mathf.Max(0f, gooseDelay - (ViaHoles ? TownLead : 0f));
            if (Goose.Live.Count < maxGeese)
            {
                _gooseWait -= Time.deltaTime;
                if (_gooseWait <= 0f)
                {
                    _gooseWait = gooseInterval;
                    SpawnGoose();
                }
            }
        }
        // 炸药手：车上金币够多才来，同时只有一个
        if (bomberPrefab != null && allowBomber)
        {
            bool present = false;
            foreach (var m in _active)
                if (m is Bomber && !m.Dead)
                    present = true;
            if (present)
                _bomberWait = bomberInterval;
            else if (coins.Count >= bomberMinCoins)
            {
                if (_bomberWait < 0f)
                    _bomberWait = Mathf.Max(0f, bomberDelay - (ViaHoles ? TownLead : 0f));
                _bomberWait -= Time.deltaTime;
                if (_bomberWait <= 0f)
                {
                    _bomberWait = bomberInterval;
                    Spawn(bomberPrefab, "Bomber");
                }
            }
        }
        // 普通小偷：按间隔补到上限（只数普通小偷）
        int thieves = 0;
        foreach (var m in _active)
            if (m is Thief && !m.Dead && _source.TryGetValue(m, out var src) && src == thiefPrefab)
                thieves++;
        if (thieves >= maxThieves)
            return;
        _thiefWait += Time.deltaTime;
        if (_thiefWait < thiefInterval)
            return;
        _thiefWait = 0f;
        Spawn(thiefPrefab, "Thief");
    }

    /// <summary>从房间边缘放一个小人进来（小偷、大块头、飞毛腿、炸药手；拾荒者有自己的进场规则）。</summary>
    public Minion Spawn(GameObject prefab, string label)
    {
        if (!HasRoom || Wagon == null)
            return null;
        // 进场点：和铁轨连通、离矿车不太近的贴墙格子里随机挑一个
        Vector2 cart = ToRoom(Wagon.transform.position);
        if (ViaHoles)
            return SpawnThrough(prefab, label, Breach.PickEntry(cart, EntryChoices(label)));
        int trackRegion = Grid.trackPos.Length > 0 ? Grid.region[2 * Grid.CellCount] : -1;
        int pick = -1;
        for (int attempt = 0; attempt < 40 && pick < 0; attempt++)
        {
            int k = Grid.edgeCells[Random.Range(0, Grid.edgeCells.Count)];
            if ((trackRegion < 0 || Grid.region[k] == trackRegion) && (Grid.Center(k) - cart).sqrMagnitude >= minSpawnDistance * minSpawnDistance)
                pick = k;
        }
        if (pick < 0)
            return null;
        var t = Take(prefab, label);
        t.Init(this, Grid.Center(pick), minionScale);
        Vector2 dir = cart - t.Pos;
        t.transform.localRotation = Quaternion.LookRotation(new Vector3(dir.x, 0f, dir.y), Vector3.up);
        _active.Add(t);
        return t;
    }

    /// <summary>从指定的墙洞放一个小人进来：在墙外出现，跑到洞外面，跳进来。洞是空的（还没有洞）就不放。</summary>
    public Minion SpawnThrough(GameObject prefab, string label, BreachDirector.Hole hole)
    {
        if (hole == null || prefab == null)
            return null;
        var t = Take(prefab, label);
        t.Init(this, new Vector2(hole.land.x, hole.land.z), minionScale);
        _active.Add(t);
        SendThrough(t, hole);
        return t;
    }

    readonly Dictionary<BreachDirector.Hole, (float until, int count)> _queue = new();

    /// <summary>
    /// 这种小人挑入口时在最好的几个里随机：飞毛腿和拾荒者总走最近的，大块头在最好的两个里挑，其余在最好的三个里挑。
    /// </summary>
    static int EntryChoices(string label) => label == "Sprinter" || label == "Scavenger" ? 1 : label == "Brute" ? 2 : 3;

    [Header("小人之间互相让开")]
    [Tooltip("两个小人的身体中心至少隔这么远（米，按 minionScale = 0.14 算；缩放变了跟着变）。0 = 不让，照旧互相穿过去。")]
    public float bodySpacing = 0.16f;
    [Tooltip("重叠的时候最快以这个速度被挤开（米/秒）。要比小人走路快（1.5 米/秒），不然一群小偷同时扑向矿车时挤不开：0.8 时重叠只少了三分之二，2.5 时少了八成多。")]
    public float nudgeSpeed = 2.5f;

    /// <summary>
    /// 小人各走各的路，互相看不见，路线交叉时会穿过去（用户 2026-11-12）。每帧所有小人走完之后做一遍：
    /// 两个在地面上的小人离得比 bodySpacing 近，就沿连线往外挪一点：一个在走、一个站着，只挪走着的；
    /// 两个都在走或者两个都站着（去的是同一个地方，叠在一起了），各挪一半。倒在地上的、冲锋中的冲锋手只当障碍，自己不挪。
    /// 最多 25 个小人，两两比较约 300 次，不用分格子。
    /// </summary>
    void LateUpdate()
    {
        if (bodySpacing <= 0f || Grid == null || _active.Count < 2)
            return;
        float spacing = bodySpacing * (minionScale / 0.14f), maxStep = nudgeSpeed * Time.deltaTime;
        // 墙外：在镇上的地面跑着或在洞外等着的小人之间也挤开。墙外不寻路，没有"能不能站"的问题，直接挪；
        // 跑着的碰上等着的只挪跑着的，其余各挪一半。
        for (int i = 0; i < _active.Count; i++)
        {
            var a = _active[i];
            if (!a.OnOutsideGround)
                continue;
            for (int j = i + 1; j < _active.Count; j++)
            {
                var b = _active[j];
                if (!b.OnOutsideGround)
                    continue;
                Vector2 d = b.OutsidePos - a.OutsidePos;
                float dist = d.magnitude;
                if (dist >= spacing)
                    continue;
                Vector2 n = dist > 1e-4f ? d / dist : new Vector2(Mathf.Cos(i * 2.4f + j), Mathf.Sin(i * 2.4f + j));
                float push = Mathf.Min(spacing - dist, maxStep);
                bool waitA = a.WaitingAtGate, waitB = b.WaitingAtGate;
                if (waitA == waitB) { a.NudgeOutside(-n * (push * 0.5f)); b.NudgeOutside(n * (push * 0.5f)); }
                else if (waitA) b.NudgeOutside(n * push);
                else a.NudgeOutside(-n * push);
            }
        }
        for (int i = 0; i < _active.Count; i++)
        {
            var a = _active[i];
            if (!a.BlocksOthers)
                continue;
            bool moveA = a.CanBeNudged;
            for (int j = i + 1; j < _active.Count; j++)
            {
                var b = _active[j];
                if (!b.BlocksOthers)
                    continue;
                bool moveB = b.CanBeNudged;
                if (!moveA && !moveB)
                    continue;
                Vector2 d = b.Pos - a.Pos;
                float dist = d.magnitude;
                if (dist >= spacing)
                    continue;
                // 正好叠在一起：随便定一个固定的方向分开（按序号，免得每帧换方向）
                Vector2 n = dist > 1e-4f ? d / dist : new Vector2(Mathf.Cos(i * 2.4f + j), Mathf.Sin(i * 2.4f + j));
                float push = Mathf.Min(spacing - dist, maxStep);
                // 一个在走、一个站着：站着的不动（它可能正在车边偷金币、在施法），走着的绕开
                if (moveA && moveB && a.Walking != b.Walking)
                {
                    if (a.Walking) moveB = false; else moveA = false;
                }
                if (moveA && moveB) { a.Nudge(-n * (push * 0.5f)); b.Nudge(n * (push * 0.5f)); }
                else if (moveA) a.Nudge(-n * push);
                else b.Nudge(n * push);
                moveA = a.CanBeNudged;
            }
        }
    }

    float _rerouteWait;
    readonly List<Minion> _rerouteQueue = new();

    /// <summary>
    /// 还在墙外的小人每半秒看一次：赶往的入口没了（被修好、落脚点不能站了），或者别处开了明显更近的洞，就改道。
    /// 等着某个洞撞开的小队不改道。每半秒排一次队，一帧只看一个小人，免得所有人挤在同一帧里算。
    /// </summary>
    void RerouteOutside()
    {
        _rerouteWait -= Time.deltaTime;
        if (!ViaHoles || Wagon == null)
        {
            _rerouteQueue.Clear();
            return;
        }
        if (_rerouteQueue.Count == 0)
        {
            if (_rerouteWait > 0f)
                return;
            _rerouteWait = 0.5f;
            foreach (var m in _active)
                if (!m.Dead && m.CanReroute)
                    _rerouteQueue.Add(m);
        }
        while (_rerouteQueue.Count > 0)
        {
            var m = _rerouteQueue[_rerouteQueue.Count - 1];
            _rerouteQueue.RemoveAt(_rerouteQueue.Count - 1);
            if (m == null || m.Dead || !m.CanReroute)
                continue;
            var better = Breach.BetterEntry(m.EntryHole as BreachDirector.Hole, m.OutsidePos, ToRoom(Wagon.transform.position));
            if (better != null)
            {
                m.EntryHole = better;
                m.RetargetEntry(better.outFoot, better.via, better.land, better.walk);
                m.SetEntryOutward(new Vector3(-better.inward.x, 0f, -better.inward.y));
            }
            break;
        }
    }

    /// <summary>
    /// 让小人从墙外走到这个洞跳进来。有小镇时从镇上的刷新点出来（小偷一类走门窗，炸药手走屋顶，拾荒者和大块头走街口），
    /// 这一侧没有刷新点或者没有小镇时，在洞外 runUp 米处出现。gate：到了洞外要等它返回 true 才跳。
    /// 返回大约多少秒后跑到洞外。
    /// </summary>
    float SendThrough(Minion m, BreachDirector.Hole hole, System.Func<bool> gate = null)
    {
        float speed = Mathf.Max(1.2f, m.speed);
        m.EntryHole = hole;
        var town = Town;
        if (town != null)
        {
            var kind = m is Bomber ? TownSpawns.Kind.Roof
                     : m is Scavenger || m.name.StartsWith("Brute") ? TownSpawns.Kind.Street
                     : TownSpawns.Kind.Window;
            Vector3 foot = Room.TransformPoint(new Vector3(hole.outFoot.x, FloorY, hole.outFoot.z));
            Vector3 outward = Room.TransformDirection(new Vector3(-hole.inward.x, 0f, -hole.inward.y));
            if (town.Pick(kind, foot, outward, out var p, out int waiting))
            {
                Vector3 inside = WorldToRoom3(p.inside), sill = WorldToRoom3(p.sill), ground = WorldToRoom3(p.ground);
                ground.y = OutsideY;
                float eta = m.EnterFromTown(inside, TownSpawns.DropApex(inside, sill, ground), ground, p.kind != TownSpawns.Kind.Street,
                                            hole.outFoot, hole.via, hole.land, speed, waiting * 0.6f, gate, hole.walk);
                m.SetEntryOutward(new Vector3(-hole.inward.x, 0f, -hole.inward.y));
                return eta;
            }
        }
        // 同一个洞外面短时间内来了好几个：一个排在一个后面，免得叠在一起
        _queue.TryGetValue(hole, out var q);
        int index = Time.time < q.until ? q.count : 0;
        _queue[hole] = (Time.time + 2.5f, index + 1);
        m.EnterThroughHole(Breach.OutsideStart(hole, index), hole.outFoot, hole.via, hole.land, speed, hole.walk);
        m.SetEntryOutward(new Vector3(-hole.inward.x, 0f, -hole.inward.y));
        return Breach.runUp / speed;
    }

    // 车上没金币也来：进来之后在房间里闲逛，等有金币了再偷
    bool SquadWanted => thiefPrefab != null && Coins != null && (Coins.Count > 0 || idleThieves > 0) && !Failed && Wagon != null;

    /// <summary>一个侧墙的洞刚被撞开：车上有金币就从这个洞进来一小队普通小偷。</summary>
    public void OnHoleOpened(BreachDirector.Hole hole, int squad)
    {
        if (!SquadWanted)
            return;
        for (int i = 0; i < squad; i++)
            SpawnThrough(thiefPrefab, "Thief", hole);
    }

    /// <summary>
    /// 一个侧墙的洞马上要开始撞：有小镇时让这一小队先从镇上出发，到了洞外等洞撞开再跳。
    /// 返回第一个小人大约多少秒后到洞外；不需要或者没法提前出发（没有小镇、车上没金币）返回 -1，照旧在洞开了之后再放。
    /// </summary>
    public float PrepareSquad(BreachDirector.Hole hole, int squad)
    {
        if (!SquadWanted || TownLead <= 0f || !HasRoom)
            return -1f;
        float eta = -1f;
        for (int i = 0; i < squad; i++)
        {
            var t = Take(thiefPrefab, "Thief");
            t.Init(this, new Vector2(hole.land.x, hole.land.z), minionScale);
            _active.Add(t);
            float e = SendThrough(t, hole, () => hole.open);
            t.SetWaitSlot(i, squad);   // 等洞撞开的时候围成半圆，不叠在同一个点上
            if (eta < 0f || e < eta) eta = e;
        }
        return eta;
    }

    /// <summary>
    /// 小人跑到了出口：有墙洞就从洞里跳出去再回收，没有就直接回收。
    /// </summary>
    public void Exit(Minion m)
    {
        var hole = ViaHoles ? Breach.HoleAt(m.Pos, 0.5f) : null;
        if (hole == null)
        {
            Despawn(m);
            return;
        }
        m.LeaveThroughHole(hole.via, hole.outFoot, () => Despawn(m), hole.walk);
        // 跳出去之后不直接消失：在镇上这一侧随机挑一个窗户或屋顶，跑过去跳进去（跳上去）再回收
        var town = Town;
        if (town == null)
            return;
        Vector3 foot = Room.TransformPoint(new Vector3(hole.outFoot.x, FloorY, hole.outFoot.z));
        Vector3 outward = Room.TransformDirection(new Vector3(-hole.inward.x, 0f, -hole.inward.y));
        if (!town.PickExit(foot, outward, out var p))
            return;
        Vector3 inside = WorldToRoom3(p.inside), sill = WorldToRoom3(p.sill), ground = WorldToRoom3(p.ground);
        ground.y = OutsideY;
        m.ThenLeaveToTown(ground, TownSpawns.DropApex(inside, sill, ground), inside, p.kind != TownSpawns.Kind.Street, Mathf.Max(1.5f, m.speed) * 1.4f);
    }

    /// <summary>从对象池里取一个这种小人（没有就新建）。还没进场，调用方自己 Init。</summary>
    Minion Take(GameObject prefab, string label)
    {
        if (prefab == scavengerPrefab)
        {
            Scavenger s = null;
            while (_pool.Count > 0 && s == null)
                s = _pool.Pop();
            if (s == null)
            {
                var sgo = Instantiate(scavengerPrefab, Room);
                sgo.name = "Scavenger";
                s = sgo.GetComponent<Scavenger>();
                if (s == null)
                    s = sgo.AddComponent<Scavenger>();
            }
            return s;
        }
        if (!_pools.TryGetValue(prefab, out var pool))
            _pools[prefab] = pool = new Stack<Minion>();
        Minion t = null;
        while (pool.Count > 0 && t == null)
            t = pool.Pop();
        if (t == null)
        {
            var go = Instantiate(prefab, Room);
            go.name = label;
            t = go.GetComponent<Minion>();
            _source[t] = prefab;
        }
        return t;
    }

    // ---------------------------------------------------------------- 笨鹅

    void SpawnGoose()
    {
        // 乘客：除了大块头都能带。拾荒者要地上有金币才带，炸药手要车上金币够多、场上没有别的炸药手才带
        var options = new List<(GameObject prefab, string label)>();
        if (thiefPrefab != null) { options.Add((thiefPrefab, "Thief")); options.Add((thiefPrefab, "Thief")); }
        if (sprinterPrefab != null && allowSprinter) options.Add((sprinterPrefab, "Sprinter"));
        if (scavengerPrefab != null && Coin.LooseCoins.Count > 0) options.Add((scavengerPrefab, "Scavenger"));
        bool bomberHere = false;
        foreach (var m in _active)
            if (m is Bomber && !m.Dead)
                bomberHere = true;
        if (bomberPrefab != null && allowBomber && !bomberHere && Coins != null && Coins.Count >= bomberMinCoins) options.Add((bomberPrefab, "Bomber"));
        if (options.Count == 0 || Wagon == null || !HasRoom)
            return;
        // 进场点：离矿车最远的那几个贴墙格子里随机一个（飞得久一点，玩家有时间抬头）；有墙洞时只从天花板的洞进来
        Vector2 cart = ToRoom(Wagon.transform.position);
        int pick = -1;
        float best = -1f;
        Vector2 from;
        float fromFeet = -1f;
        if (ViaHoles)
        {
            var hole = Breach.RandomCeiling();
            if (hole == null)
                return;
            from = new Vector2(hole.via.x, hole.via.z);
            fromFeet = hole.via.y + 0.3f;
        }
        else
        {
            for (int attempt = 0; attempt < 12; attempt++)
            {
                int k = Grid.edgeCells[Random.Range(0, Grid.edgeCells.Count)];
                float d = (Grid.Center(k) - cart).sqrMagnitude;
                if (d > best)
                {
                    best = d;
                    pick = k;
                }
            }
            if (pick < 0)
                return;
            from = Grid.Center(pick);
        }
        var (prefab, label) = options[Random.Range(0, options.Count)];
        var passenger = Take(prefab, label);
        passenger.Init(this, from, minionScale);
        _active.Add(passenger);
        Goose g = null;
        while (_goosePool.Count > 0 && g == null)
            g = _goosePool.Pop();
        if (g == null)
            g = Instantiate(goosePrefab, Room).GetComponent<Goose>();
        g.name = "Goose";
        g.Init(this, from, passenger, gooseScale, fromFeet);
        if (ViaHoles && Town != null)
        {
            // 从镇上的屋顶后面飞起来，飞到天花板的洞上方再下来
            var hole = Breach.NearestCeiling(from);
            Vector3 above = Room.TransformPoint(new Vector3(from.x, FloorY, from.y));
            Vector3 away = above - Room.position;
            if (hole != null && Town.Pick(TownSpawns.Kind.Roof, above, away.sqrMagnitude > 0.01f ? away : Room.forward, out var p, out _))
                g.ApproachFrom(WorldToRoom3(p.inside) + Vector3.up * 1.5f);
        }
        Debug.Log($"[MinionDirector] 笨鹅带着 {label} 进场");
    }

    /// <summary>
    /// 鹅该把这个乘客放在哪（房间坐标）：拾荒者放在离鹅最近的一枚没人要的散落金币旁边，没有金币就和别人一样放在矿车旁边；
    /// 其他小人放在矿车两侧里离鹅近、能站的一边。
    /// </summary>
    public bool GooseDropPoint(Minion passenger, Vector2 from, out Vector2 point)
    {
        point = default;
        if (passenger is Scavenger)
        {
            float bestD = float.MaxValue;
            int bestNode = -1;
            foreach (var c in Coin.LooseCoins)
            {
                if (c.ReservedBy != null)
                    continue;
                int node = NodeOf(c);
                if (node < 0 || Grid.NodeHeight(node) > 0.05f || Grid.IsTrack(node))
                    continue;
                float d = (Grid.NodePos(node) - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    bestNode = node;
                }
            }
            if (bestNode >= 0)
            {
                point = Grid.NodePos(bestNode);
                return true;
            }
        }
        var w = Wagon;
        if (w == null)
            return false;
        Vector2 cart = ToRoom(w.transform.position);
        Vector3 r = Room.InverseTransformDirection(w.transform.right);
        Vector2 side = new Vector2(r.x, r.z).normalized;
        float reach = passenger is Bomber ? 1.3f : 0.55f;   // 炸药手要离远一点才扔得了
        Vector2 a = cart + side * reach, b = cart - side * reach;
        Vector2 first = (a - from).sqrMagnitude <= (b - from).sqrMagnitude ? a : b, second = first == a ? b : a;
        foreach (var p in new[] { first, second })
        {
            int node = Grid.NearestNode(p, 0f, 0.3f);
            if (node >= 0 && !Grid.IsTrack(node) && Grid.NodeHeight(node) < 0.05f && !Grid.DynamicBlocked(Grid.NodePos(node)))
            {
                point = Grid.NodePos(node);
                return true;
            }
        }
        int any = Grid.NearestNode(cart, 0f, 2f);
        if (any < 0 || Grid.IsTrack(any))
            return false;
        point = Grid.NodePos(any);
        return true;
    }

    /// <summary>p 周围 margin 米内最高的家具顶面离地板多高（米）；没有家具返回 0。</summary>
    public float FurnitureTopUnder(Vector2 p, float margin)
    {
        float top = 0f;
        foreach (var b in track.Room.boxes)
            if (b.Contains(p, margin))
                top = Mathf.Max(top, b.topY - FloorY);
        return top;
    }

    public void OnGooseGone(Goose g) => _goosePool.Push(g);

    /// <summary>鹅从哪里离开：有墙洞时是最近的天花板洞（exitFeet 是要升到的高度），否则和小人一样去墙边。</summary>
    public bool TryGetGooseExit(Vector2 from, out Vector2 exit, out float exitFeet)
    {
        exitFeet = -1f;
        if (ViaHoles)
        {
            var hole = Breach.NearestCeiling(from);
            if (hole != null)
            {
                exit = new Vector2(hole.via.x, hole.via.z);
                exitFeet = hole.via.y + 0.3f;
                return true;
            }
        }
        return TryGetExit(from, 0f, out exit);
    }

    public void OnGooseDowned(Goose g)
    {
        GeeseDowned++;
        Debug.Log($"[MinionDirector] 笨鹅被打下来了（累计 {GeeseDowned} 只）");
    }

    /// <summary>占 count 个站位（大块头占两个）。返回的 seat 是它站的那一个。</summary>
    public bool TryTakeSeat(Thief who, int count, out int seat)
    {
        _seatOwner ??= new Thief[seats.Length];
        int free = 0;
        foreach (var o in _seatOwner)
            if (o == null)
                free++;
        seat = -1;
        if (free < count)
            return false;
        for (int i = 0; i < _seatOwner.Length && count > 0; i++)
            if (_seatOwner[i] == null)
            {
                _seatOwner[i] = who;
                if (seat < 0)
                    seat = i;
                count--;
            }
        if (seat >= 0)
            return true;
        seat = -1;
        return false;
    }

    public void ReleaseSeat(Thief who)
    {
        if (_seatOwner == null)
            return;
        for (int i = 0; i < _seatOwner.Length; i++)
            if (_seatOwner[i] == who)
                _seatOwner[i] = null;
    }

    /// <summary>车上第 seat 个站位现在的世界坐标（车斗上沿）。</summary>
    public Vector3 SeatWorld(int seat)
    {
        var w = Wagon;
        Vector2 uv = seats[Mathf.Clamp(seat, 0, seats.Length - 1)];
        return w.BinOpeningPoint(uv.x, uv.y, w.wallHeight);
    }

    /// <summary>矿车被砸得一晃，从金币堆顶震出 spill 枚金币掉到车外。</summary>
    public void ShakeWagon(int spill)
    {
        var w = Wagon;
        if (w == null)
            return;
        if (_wagonShake == null && !w.TryGetComponent(out _wagonShake))
            _wagonShake = w.gameObject.AddComponent<WagonShake>();
        _wagonShake.Kick();
        if (Coins != null && spill > 0)
        {
            Vector2 d = Random.insideUnitCircle.normalized;
            Coins.Spill(spill, new Vector3(d.x, 0f, d.y), 1.3f);
        }
    }

    /// <summary>
    /// 炸药在车斗里爆炸：矿车一晃，从金币堆顶炸飞 n 枚。落点先选好——矿车周围 1 到 2.5 米、
    /// 和铁轨连通的能走的地面——再让金币沿抛物线飞过去，免得飞到柜子顶上谁都够不着。
    /// </summary>
    public void BlastWagon(Vector3 at, int n)
    {
        var w = Wagon;
        if (w == null || Coins == null)
            return;
        if (_wagonShake == null && !w.TryGetComponent(out _wagonShake))
            _wagonShake = w.gameObject.AddComponent<WagonShake>();
        _wagonShake.Kick();
        n = Mathf.Min(n, Coins.Count);
        if (n <= 0)
            return;
        Vector2 cart = ToRoom(w.transform.position);
        int trackRegion = Grid.trackPos.Length > 0 ? Grid.region[2 * Grid.CellCount] : -1;
        _blastTargets.Clear();
        float start = Random.value * Mathf.PI * 2f;
        // 第一轮按设计的距离（1 到 2.5 米）找；矿车在很挤的地方找不够，第二轮放宽到 0.5 到 3.5 米
        for (int attempt = 0; attempt < n * 24 && _blastTargets.Count < n; attempt++)
        {
            bool wide = attempt >= n * 12;
            // 方向大致均匀地绕一圈，每次再随机偏一点
            float a = start + (attempt * 2.399963f) + Random.Range(-0.3f, 0.3f);
            Vector2 p = cart + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (wide ? Random.Range(0.5f, 3.5f) : Random.Range(1f, 2.5f));
            int node = Grid.NearestNode(p, 0f, 0.12f);
            if (node < 0 || Grid.IsTrack(node) || Grid.NodeHeight(node) > 0.05f || (trackRegion >= 0 && Grid.region[node] != trackRegion))
                continue;
            _blastTargets.Add(FloorWorld(Grid.NodePos(node)) + Vector3.up * 0.03f);
        }
        int before = Coins.Count;
        int done = Coins.SpillTo(_blastTargets, 0.75f);
        // 周围实在找不到落点：剩下的照老办法往外撒
        if (done < n)
            Coins.Spill(n - done, Vector3.up, 1.6f);
        Debug.Log($"[MinionDirector] 炸药在车斗里爆炸：想炸飞 {n} 枚，找到 {_blastTargets.Count} 个落点，{done} 枚飞向落点，车上 {before} → {Coins.Count} 枚");
    }

    readonly List<Vector3> _blastTargets = new();

    public Vector3 FloorWorld(Vector2 room) => Room.TransformPoint(new Vector3(room.x, FloorY, room.y));

    /// <summary>
    /// from 附近能落脚的地面点（跳下车、被打飞时用）。先试矿车两侧（preferAwayFromTrack）或被打飞的方向，
    /// 都不行就找最近的能站的地方。
    /// </summary>
    public Vector2 LandingBeside(Vector2 from, Vector2 hitDir, float distance, bool preferAwayFromTrack)
    {
        Vector2 side = hitDir;
        if (Wagon != null)
        {
            Vector3 r = Room.InverseTransformDirection(Wagon.transform.right);
            side = new Vector2(r.x, r.z).normalized;
            if (Vector2.Dot(side, hitDir) < 0f)
                side = -side;
        }
        Vector2 first = preferAwayFromTrack ? side : hitDir.normalized;
        foreach (var dir in new[] { first, side, -side, hitDir.normalized, -hitDir.normalized })
        {
            int node = Grid.NearestNode(from + dir * distance, 0f, 0.25f);
            if (node >= 0 && !Grid.IsTrack(node))
                return Grid.NodePos(node);
        }
        int any = Grid.NearestNode(from, 0f, 2f);
        return any >= 0 ? Grid.NodePos(any) : from;
    }

    void OnRunRestarted()
    {
        SpawnsStopped = false;
        // 重新开局：场上的小人全部清掉（金币已经被站点脚本回收了）
        _tmp.Clear();
        _tmp.AddRange(_active);
        foreach (var m in _tmp)
            Despawn(m);
        Stolen = Killed = 0;
        _hadCoins = false;
        Failed = false;
        _thiefWait = 0f;
        _sprinterWait = 0f;
        _bruteTimer = -1f;
        _bomberWait = -1f;
        _gooseWait = -1f;
        _gooseUnlocked = false;
        GeeseDowned = 0;
        for (int i = Goose.Live.Count - 1; i >= 0; i--)
        {
            var g = Goose.Live[i];
            g.Clear();
            _goosePool.Push(g);
        }
        Bomb.RecycleAll();
        _queue.Clear();
        if (Breach != null)
            Breach.BeginLevel();
        if (_seatOwner != null)
            System.Array.Clear(_seatOwner, 0, _seatOwner.Length);
        RespawnAllies();
    }

    // ---------------------------------------------------------------- 火车

    /// <summary>
    /// 火车是会动的障碍：每 0.25 秒把贴地的车厢占的地面告诉寻路图（小人绕开），
    /// 每帧检查有没有小人被车身压到，压到的被撞开、掉金币（不扣血）。
    /// </summary>
    void UpdateTrain()
    {
        if (_runner == null)
            _runner = GetComponent<TrackRunner>();
        if (_runner == null || _runner.cars == null)
            return;
        if (_carBounds == null)
        {
            _carBounds = new Bounds[_runner.cars.Length];
            for (int i = 0; i < _runner.cars.Length; i++)
            {
                var car = _runner.cars[i];
                bool any = false;
                var b = new Bounds();
                foreach (var mf in car.GetComponentsInChildren<MeshFilter>())
                {
                    if (mf.sharedMesh == null || mf.GetComponentInParent<CoinPileGenerator>() != null)
                        continue;
                    // 八个角转到车厢的局部坐标里
                    var mb = mf.sharedMesh.bounds;
                    for (int c = 0; c < 8; c++)
                    {
                        Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) * 2 - 1, (c >> 1 & 1) * 2 - 1, (c >> 2 & 1) * 2 - 1));
                        Vector3 p = car.InverseTransformPoint(mf.transform.TransformPoint(corner));
                        if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                        else b.Encapsulate(p);
                    }
                }
                _carBounds[i] = b;
            }
        }
        _carRects.Clear();
        for (int i = 0; i < _runner.cars.Length; i++)
        {
            var car = _runner.cars[i];
            if (!car.gameObject.activeInHierarchy)
                continue;
            Vector3 center = Room.InverseTransformPoint(car.TransformPoint(_carBounds[i].center));
            // 在坡道或桥上的车厢不挡地面
            if (center.y - _carBounds[i].extents.y - FloorY > 0.2f)
                continue;
            Vector3 f = Room.InverseTransformDirection(car.forward);
            var f2 = new Vector2(f.x, f.z);
            if (f2.sqrMagnitude < 1e-6f)
                continue;
            _carRects.Add(new MinionNavGrid.Rect2
            {
                center = new Vector2(center.x, center.z),
                forward = f2.normalized,
                halfLength = _carBounds[i].extents.z,
                halfWidth = _carBounds[i].extents.x,
            });
        }
        _obstacleTimer -= Time.deltaTime;
        if (_obstacleTimer <= 0f)
        {
            _obstacleTimer = 0.25f;
            Grid.SetDynamicObstacles(_carRects, trainMargin);
        }
        // 被车身压到的小人：往离中线近的那一侧撞开，落在车身外面
        foreach (var m in _active)
        {
            if (m.Dead || m.Height > 0.05f || m.IgnoresTrain)
                continue;
            foreach (var r in _carRects)
            {
                if (!r.Contains(m.Pos, 0.02f))
                    continue;
                var side = new Vector2(-r.forward.y, r.forward.x);
                float lateral = Vector2.Dot(m.Pos - r.center, side);
                float sign = lateral >= 0f ? 1f : -1f;
                for (int attempt = 0; attempt < 2; attempt++, sign = -sign)
                {
                    Vector2 to = m.Pos + side * (sign * (r.halfWidth + trainMargin + 0.06f) - lateral);
                    if (Grid.Walkable(to))
                    {
                        m.BumpTo(to, side * sign);
                        Bumped++;
                        break;
                    }
                }
                break;
            }
        }
    }

    /// <summary>被火车撞开的次数。</summary>
    public int Bumped { get; private set; }

    /// <summary>测试用：在和铁轨连通的地面上随机挑一格，从半空掉一枚金币。</summary>
    void DropTestCoin()
    {
        int trackRegion = Grid.trackPos.Length > 0 ? Grid.region[2 * Grid.CellCount] : -1;
        for (int attempt = 0; attempt < 30; attempt++)
        {
            int k = Random.Range(0, Grid.CellCount);
            if (!Grid.walkable[k] || (trackRegion >= 0 && Grid.region[k] != trackRegion))
                continue;
            Vector2 p = Grid.Center(k);
            var coin = Coin.Get(coinMaterial);
            coin.Launch(Room.TransformPoint(new Vector3(p.x, FloorY + 0.4f, p.y)), Random.rotation,
                Vector3.zero, Random.insideUnitSphere * 5f, Room.position.y - 5f);
            return;
        }
    }

    public void Despawn(Minion m)
    {
        if (!_active.Remove(m))
            return;
        m.OnDespawn();
        // 停用之前把骨骼放回默认姿势：Animator 再次启用时会把当时的姿势当成默认值
        if (m.Anim != null)
            m.Anim.WriteDefaultValues();
        m.gameObject.SetActive(false);
        if (m is Scavenger s)
            _pool.Push(s);
        else if (_source.TryGetValue(m, out var src))
            _pools[src].Push(m);
    }

    public void OnCoinsStolen(Minion m, int count)
    {
        Stolen += count;
        Sfx.Play2D("coin_stolen");
        Debug.Log($"[MinionDirector] {m.name} 带走了 {count} 枚金币，累计被偷 {Stolen} 枚");
    }

    public void OnMinionDied(Minion m)
    {
        if (!m.Friendly)
            Killed++;
    }
}
