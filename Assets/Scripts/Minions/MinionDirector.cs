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

    [Header("测试用")]
    [Tooltip("每隔这么多秒在地面上随机掉一枚金币（0 = 关）。只为了在编辑器里一次看到很多拾荒者，正式场景里保持 0。")]
    public float debugCoinInterval;
    [Tooltip("测试掉金币时，地上最多同时有这么多枚。")]
    public int debugMaxLooseCoins = 12;

    public MinionNavGrid Grid { get; private set; }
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
    float _wait, _debugCoin;

    void Update()
    {
        if (track == null || track.Room == null || track.Length <= 0f)
            return;
        if (_stations == null)
            _stations = GetComponent<TrackStations>();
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
        if (scavengerPrefab == null)
            return;

        // 地上没人要的金币比在场（还没捡到东西）的拾荒者多，就再放一个
        int free = 0;
        foreach (var c in Coin.LooseCoins)
            if (c.ReservedBy == null && NodeOf(c) >= 0)
                free++;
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
        int walk = 0;
        foreach (bool w in Grid.walkable)
            if (w) walk++;
        int tables = 0;
        foreach (bool w in Grid.tableWalkable)
            if (w) tables++;
        Debug.Log($"[MinionDirector] 寻路图 {Grid.nx}×{Grid.ny}：地面 {walk} 格，桌面 {tables} 格，铁轨 {Grid.trackPos.Length} 个节点，贴墙 {Grid.edgeCells.Count} 格，立柱 {(_stations != null ? _stations.PostFeet.Count : 0)} 根，用时 {sw.Elapsed.TotalMilliseconds:F1} ms");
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
            if (m.Dead || m.Height > 0.05f)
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
    }

    public void OnCoinsStolen(Minion m, int count)
    {
        Stolen += count;
        Debug.Log($"[MinionDirector] {m.name} 带走了 {count} 枚金币，累计被偷 {Stolen} 枚");
    }

    public void OnMinionDied(Minion m) => Killed++;
}
