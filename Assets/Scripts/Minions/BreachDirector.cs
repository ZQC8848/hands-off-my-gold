using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人破墙进场的总管。每一关开始时在墙和天花板上预选一批洞位，再按时间表把它们撞开：
/// 每个洞撞三下，前两下只裂、墙面上扩出冲击波，第三下才破。小人在墙外出现，跑到洞外面再跳进来；
/// 逃跑时从最近的洞跳出去。只有鹅走天花板上的洞。
///
/// 规则（用户 2026-11-11 定）：
/// - 洞位每关重新选，优先选完好的墙；上一关留下的洞继续当出入口。
/// - 轮到某个洞位时如果那里已经破了（比如被玩家的法术打穿），跳过三击，直接算打开。
/// - 每关至少有一个天花板洞，而且不是这一关的第一个洞。
/// - 洞心离地 0.9–1.3 米；撞墙没有真的小人，由这里按节拍直接打；玩家可以隔着洞打墙外的小人。
///
/// 和 <see cref="MinionDirector"/> 挂在同一个物体上（场景里没挂、但有 <see cref="RoomWalls"/> 时由它自动加上）。
/// 没有可破的墙（编辑器里的 RoomTrackLab）时不工作，小人照旧从贴墙的格子进出。
/// </summary>
public class BreachDirector : MonoBehaviour
{
    public class Hole
    {
        public BreakableWall wall;
        public Vector2 wallPoint;     // 墙面坐标
        public float radius;
        public bool ceiling;
        public bool open;
        public bool pounding;
        // 房间坐标：x、离地板的高度、z
        public Vector3 via;           // 洞心
        public Vector3 land;          // 房间里的落脚点（侧墙）；天花板洞是洞正下方的地面
        public Vector3 outFoot;       // 洞外面的起跳点（侧墙）；天花板洞是洞上方
        public Vector2 inward;        // 朝房间里的水平方向（侧墙）
        public int landNode = -1;
    }

    [System.Serializable]
    public class Event
    {
        [Tooltip("true：火车停进第 station 个装金币站时触发；false：开局后 seconds 秒（或一局时长的 fraction）触发。")]
        public bool atStation;
        public int station;
        public float seconds;
        [Tooltip("大于 0 时用一局时长的这个比例代替 seconds。")]
        public float fraction;
        [Tooltip("同时撞开几个洞。")]
        public int count = 1;
        [Tooltip("其中一个是天花板。")]
        public bool ceiling;
        [System.NonSerialized] public bool fired;
    }

    [Header("洞位")]
    [Tooltip("侧墙的洞：半径（米）、洞心离地板的高度范围（米）。")]
    public float sideRadius = 0.5f;
    public Vector2 sideHeight = new Vector2(0.9f, 1.3f);
    [Tooltip("天花板的洞：半径（米）。")]
    public float ceilingRadius = 0.7f;
    [Tooltip("洞和洞之间至少隔这么远（米）。")]
    public float minSpacing = 1.5f;
    [Tooltip("落脚点离墙多远（米）；洞外面的起跳点离墙多远（米）；小人在墙外从多远的地方跑过来（米）。")]
    public float landDistance = 0.45f, footDistance = 0.5f, runUp = 3f;
    [Tooltip("落脚点离贴地的铁轨至少这么远（米），免得落在车底下。")]
    public float trackClearance = 0.7f;
    [Tooltip("天花板的洞离墙至少这么远（米）。")]
    public float ceilingWallClearance = 0.9f;

    [Header("三击")]
    [Tooltip("两次撞击之间隔多久（秒）；同一波里几个洞之间错开多久（秒）。")]
    public float hitInterval = 1.3f, stagger = 0.3f;
    [Tooltip("第一、二下的裂纹半径（米）和深度。")]
    public Vector2 crackRadius = new Vector2(0.4f, 0.75f), crackDepth = new Vector2(0.5f, 1.1f);
    [Tooltip("撞击和破开时的声音（可以不填）。")]
    public AudioClip poundClip, breachClip;
    [Tooltip("每次撞击崩出几块小碎屑。")]
    public int chipsPerHit = 5;

    [Header("时间表（一关）")]
    public List<Event> events = new()
    {
        new Event { seconds = 10f, count = 1 },
        new Event { fraction = 0.23f, count = 1 },
        new Event { atStation = true, station = 0, count = 2, ceiling = true },
        new Event { fraction = 0.6f, count = 1 },
        new Event { atStation = true, station = 1, count = 3 },
    };
    [Tooltip("一个洞破开后，立刻从这个洞进来几个普通小偷（车上有金币时）。")]
    public int squadSize = 2;

    MinionDirector _director;
    TrackStations _stations;
    RoomWalls _walls;
    readonly List<Hole> _holes = new();       // 已经打开的（跨关保留）
    readonly List<Hole> _sideSites = new();   // 这一关还没用的洞位
    readonly List<Hole> _ceilingSites = new();
    float _time;
    int _stationsPoured, _openedThisLevel;
    bool _ready, _ceilingOwed;
    AudioSource _audio;

    /// <summary>这个房间有可破的墙，小人走墙洞。</summary>
    public bool Active => _ready;
    public IReadOnlyList<Hole> Holes => _holes;
    public IReadOnlyList<Hole> PendingSide => _sideSites;
    public IReadOnlyList<Hole> PendingCeiling => _ceilingSites;
    public bool HasCeilingHole
    {
        get
        {
            foreach (var h in _holes)
                if (h.ceiling) return true;
            return false;
        }
    }

    void Awake()
    {
        _director = GetComponent<MinionDirector>();
        _stations = GetComponent<TrackStations>();
        if (_stations != null)
            _stations.StationPoured += OnStationPoured;
    }

    void OnDestroy()
    {
        if (_stations != null)
            _stations.StationPoured -= OnStationPoured;
    }

    /// <summary>寻路图建好（新的一关）或重新开局时由 MinionDirector 调用：重新选洞位，时间表从头开始。</summary>
    public void BeginLevel()
    {
        StopAllCoroutines();
        foreach (var h in _sideSites) h.pounding = false;
        _time = 0f;
        _stationsPoured = 0;
        _openedThisLevel = 0;
        _ceilingOwed = false;
        foreach (var e in events)
            e.fired = false;
        _ready = false;
        _sideSites.Clear();
        _ceilingSites.Clear();
        if (_walls == null)
            _walls = FindFirstObjectByType<RoomWalls>();
        if (_walls == null || !_walls.IsReady || _director == null || _director.Grid == null)
            return;
        RefreshOpenHoles();
        PickSites();
        _ready = _sideSites.Count > 0 || _holes.Count > 0;
        int need = 0;
        foreach (var e in events) need += e.count;
        Debug.Log($"[BreachDirector] 洞位：侧墙 {_sideSites.Count} 个，天花板 {_ceilingSites.Count} 个（这一关要用 {need} 个），已有的洞 {_holes.Count} 个" +
                  (_ready ? "" : "。没有能用的洞位，小人改从墙边进出"));
    }

    void Update()
    {
        if (!_ready)
            return;
        _time += Time.deltaTime;
        float duration = _stations != null && _stations.runDuration > 0f ? _stations.runDuration : 300f;
        foreach (var e in events)
        {
            if (e.fired)
                continue;
            bool due = e.atStation ? _stationsPoured > e.station : _time >= (e.fraction > 0f ? e.fraction * duration : e.seconds);
            if (!due)
                continue;
            e.fired = true;
            Fire(e);
        }
    }

    void OnStationPoured() => _stationsPoured++;

    void Fire(Event e)
    {
        int started = 0;
        if (e.ceiling)
            _ceilingOwed = true;
        for (int i = 0; i < e.count; i++)
        {
            // 天花板不能是这一关的第一个洞；这次没轮上就记着，下一次补
            bool wantCeiling = _ceilingOwed && _ceilingSites.Count > 0 && _openedThisLevel + started > 0;
            Hole site = Take(wantCeiling ? _ceilingSites : _sideSites);
            if (site == null && !wantCeiling && _openedThisLevel + started > 0)
                site = Take(_ceilingSites);
            if (site == null)
                break;
            if (site.ceiling)
                _ceilingOwed = false;
            StartCoroutine(Pound(site, started * stagger));
            started++;
        }
        Debug.Log($"[BreachDirector] {_time:F0} 秒：{(e.atStation ? $"车站 {e.station + 1} 的大波" : "零星")}，同时撞 {started} 处（计划 {e.count} 处）");
    }

    static Hole Take(List<Hole> list)
    {
        if (list.Count == 0)
            return null;
        var h = list[0];
        list.RemoveAt(0);
        return h;
    }

    IEnumerator Pound(Hole h, float delay)
    {
        h.pounding = true;
        _openedThisLevel++;
        if (delay > 0f)
            yield return new WaitForSeconds(delay);
        for (int hit = 0; hit < 2; hit++)
        {
            // 轮到它时已经破了（玩家打穿的）：不用撞了
            if (h.wall == null || h.wall.IsOpenAt(h.wallPoint, h.radius * 0.5f))
                break;
            h.wall.Pound(h.wallPoint, crackRadius[hit], crackDepth[hit]);
            Feedback(h, hit);
            yield return new WaitForSeconds(hitInterval);
        }
        if (h.wall == null)
            yield break;
        bool already = h.wall.IsOpenAt(h.wallPoint, h.radius * 0.5f);
        if (!already)
        {
            h.wall.BreachAt(h.wallPoint, h.radius, h.wall.Inward);
            Feedback(h, 2);
        }
        Open(h, already ? "已经破了，跳过" : "撞开");
    }

    void Open(Hole h, string how)
    {
        h.pounding = false;
        h.open = true;
        _holes.Add(h);
        Debug.Log($"[BreachDirector] {(h.ceiling ? "天花板" : "侧墙")}的洞{how}：洞心离地 {h.via.y:F2} m，现在共 {_holes.Count} 个洞");
        if (!h.ceiling && _director != null)
            _director.OnHoleOpened(h, squadSize);
    }

    // ---------------------------------------------------------------- 撞击的反馈

    void Feedback(Hole h, int hit)
    {
        Vector3 world = h.wall.WorldPoint(h.wallPoint, 0f);
        var clip = hit == 2 && breachClip != null ? breachClip : poundClip;
        if (clip != null)
        {
            if (_audio == null)
            {
                _audio = new GameObject("BreachAudio").AddComponent<AudioSource>();
                _audio.transform.SetParent(transform, false);
                _audio.spatialBlend = 1f;
                _audio.rolloffMode = AudioRolloffMode.Linear;
                _audio.minDistance = 1.5f;
                _audio.maxDistance = 14f;
            }
            _audio.transform.position = world;
            _audio.pitch = hit == 2 ? 0.8f : 1f + 0.08f * hit;
            _audio.PlayOneShot(clip, hit == 2 ? 1f : 0.7f);
        }
        // 两只手柄一起震一下，越到后面越重
        float amp = 0.35f + 0.25f * hit;
        ControllerHand.Get(true).Haptic(amp, 0.08f);
        ControllerHand.Get(false).Haptic(amp, 0.08f);
        if (hit < 2)
            WallChips.Burst(world, h.wall.Inward, h.wall.insideMaterial, chipsPerHit + 2 * hit);
    }

    // ---------------------------------------------------------------- 出入口

    /// <summary>挑一个进场的洞：侧墙、已经打开、落脚点和铁轨连通；尽量离 avoid（矿车）不太近。</summary>
    public Hole PickEntry(Vector2 avoid, float minDistance)
    {
        Hole pick = null;
        int n = 0, far = 0;
        foreach (var h in _holes)
        {
            if (h.ceiling || !Usable(h))
                continue;
            bool isFar = (new Vector2(h.land.x, h.land.z) - avoid).sqrMagnitude >= minDistance * minDistance;
            // 有远的就只在远的里面随机
            if (isFar && far == 0) { n = 0; pick = null; }
            if (!isFar && far > 0)
                continue;
            if (isFar) far++;
            n++;
            if (Random.Range(0, n) == 0)
                pick = h;
        }
        return pick;
    }

    /// <summary>离 from 最近的侧墙洞（逃跑用）。</summary>
    public Hole NearestExit(Vector2 from, int region)
    {
        Hole best = null;
        float bestD = float.MaxValue;
        foreach (var h in _holes)
        {
            if (h.ceiling || !Usable(h) || (region >= 0 && _director.Grid.region[h.landNode] != region))
                continue;
            float d = (new Vector2(h.land.x, h.land.z) - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = h; }
        }
        return best;
    }

    /// <summary>落脚点在 p 附近的侧墙洞（小人跑到出口后用它跳出去）。</summary>
    public Hole HoleAt(Vector2 p, float tolerance)
    {
        foreach (var h in _holes)
            if (!h.ceiling && (new Vector2(h.land.x, h.land.z) - p).sqrMagnitude <= tolerance * tolerance)
                return h;
        return null;
    }

    /// <summary>离 from 最近的天花板洞（鹅用）。</summary>
    public Hole NearestCeiling(Vector2 from)
    {
        Hole best = null;
        float bestD = float.MaxValue;
        foreach (var h in _holes)
        {
            if (!h.ceiling)
                continue;
            float d = (new Vector2(h.via.x, h.via.z) - from).sqrMagnitude;
            if (d < bestD) { bestD = d; best = h; }
        }
        return best;
    }

    public Hole RandomCeiling()
    {
        Hole pick = null;
        int n = 0;
        foreach (var h in _holes)
            if (h.ceiling && Random.Range(0, ++n) == 0)
                pick = h;
        return pick;
    }

    bool Usable(Hole h)
    {
        var g = _director.Grid;
        return h.landNode >= 0 && h.landNode < g.CellCount && g.walkable[h.landNode];
    }

    /// <summary>小人在墙外出现的位置：洞外面 runUp 米远，左右错开一点；index 越大排得越靠后。</summary>
    public Vector3 OutsideStart(Hole h, int index)
    {
        Vector2 side = new Vector2(-h.inward.y, h.inward.x);
        Vector2 p = new Vector2(h.outFoot.x, h.outFoot.z) - h.inward * (runUp + 0.45f * index) + side * Random.Range(-0.8f, 0.8f);
        return new Vector3(p.x, 0f, p.y);
    }

    // ---------------------------------------------------------------- 选洞位

    Vector3 ToRoom3(Vector3 world)
    {
        Vector3 p = _director.Room.InverseTransformPoint(world);
        return new Vector3(p.x, p.y - _director.FloorY, p.z);
    }

    /// <summary>新的一关：寻路图变了，已有的洞重新找落脚点（找不到的这一关不用）。</summary>
    void RefreshOpenHoles()
    {
        for (int i = _holes.Count - 1; i >= 0; i--)
        {
            var h = _holes[i];
            if (h.wall == null) { _holes.RemoveAt(i); continue; }
            if (!h.ceiling)
                PlaceLanding(h, out _);
        }
    }

    bool PlaceLanding(Hole h, out string why)
    {
        var g = _director.Grid;
        Vector2 c = new Vector2(h.via.x, h.via.z);
        h.landNode = -1;
        int node = g.NearestNode(c + h.inward * landDistance, 0f, 0.3f);
        if (node < 0 || node >= g.CellCount) { why = "没有落脚点"; return false; }
        Vector2 land = g.Center(node);
        // 和铁轨连通
        int trackRegion = g.trackPos.Length > 0 ? g.region[2 * g.CellCount] : -1;
        if (trackRegion >= 0 && g.region[node] != trackRegion) { why = "不连通"; return false; }
        // 不落在贴地的铁轨边上（火车会从那里过）
        for (int i = 0; i < g.trackPos.Length; i++)
            if (g.trackHeight[i] < 1f && (g.trackPos[i] - land).sqrMagnitude < trackClearance * trackClearance) { why = "太靠近铁轨"; return false; }
        h.landNode = node;
        h.land = new Vector3(land.x, 0f, land.y);
        why = null;
        return true;
    }

    void PickSites()
    {
        var room = _director.track.Room;
        var side = new List<Hole>();
        var ceil = new List<Hole>();
        var rejects = new Dictionary<string, int>();
        void Reject(string why) { rejects.TryGetValue(why, out int n); rejects[why] = n + 1; }

        foreach (var wall in _walls.Info.Walls)
        {
            if (wall == null || wall.IsCollapsed)
                continue;
            Vector2 size = wall.Size;
            if (wall.Horizontal)
            {
                float r = ceilingRadius;
                for (float x = r + 0.2f; x <= size.x - r - 0.2f; x += 0.4f)
                    for (float y = r + 0.2f; y <= size.y - r - 0.2f; y += 0.4f)
                    {
                        var wp = new Vector2(x, y);
                        Vector3 via = ToRoom3(wall.WorldPoint(wp));
                        Vector2 c = new Vector2(via.x, via.z);
                        if (via.y < 1.9f) { Reject("天花板太低"); continue; }
                        if (wall.IsOpenAt(wp, r * 0.5f)) { Reject("已经破了"); continue; }
                        // 下面是空地，四周离墙够远
                        if (!room.InsideFloor(c) || _director.FurnitureTopUnder(c, 0.4f) > 0.05f) { Reject("下面不是空地"); continue; }
                        bool clear = true;
                        for (int k = 0; k < 8 && clear; k++)
                        {
                            float a = k * Mathf.PI / 4f;
                            clear = room.InsideFloor(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * ceilingWallClearance);
                        }
                        if (!clear) { Reject("离墙太近"); continue; }
                        ceil.Add(new Hole
                        {
                            wall = wall, wallPoint = wp, radius = r, ceiling = true, via = via,
                            land = new Vector3(c.x, 0f, c.y), outFoot = via + Vector3.up * 0.8f,
                        });
                    }
                continue;
            }

            {
                float r = sideRadius;
                Vector3 inW = wall.Inward;
                Vector3 inR = _director.Room.InverseTransformDirection(inW);
                Vector2 inward = new Vector2(inR.x, inR.z).normalized;
                float bottom = ToRoom3(wall.WorldPoint(Vector2.zero)).y;   // 墙底离地板多高
                for (float x = r + 0.2f; x <= size.x - r - 0.2f; x += 0.25f)
                {
                    float height = Random.Range(sideHeight.x, sideHeight.y);
                    var wp = new Vector2(x, height - bottom);
                    if (wp.y - r < 0.05f || wp.y + r > size.y - 0.15f) { Reject("墙不够高"); continue; }
                    if (wall.IsOpenAt(wp, r * 0.5f)) { Reject("已经破了"); continue; }
                    Vector3 via = ToRoom3(wall.WorldPoint(wp));
                    Vector2 c = new Vector2(via.x, via.z);
                    // 墙的另一边必须在房间外面（房间中间的隔断不算）
                    if (room.InsideFloor(c - inward * 0.6f)) { Reject("墙外还是房间"); continue; }
                    // 洞前面不能有比洞还高的家具
                    if (_director.FurnitureTopUnder(c + inward * 0.3f, 0.3f) > height - 0.2f) { Reject("被高家具挡住"); continue; }
                    var h = new Hole { wall = wall, wallPoint = wp, radius = r, via = via, inward = inward };
                    if (!PlaceLanding(h, out string why)) { Reject(why); continue; }
                    Vector2 foot = c - inward * footDistance;
                    h.outFoot = new Vector3(foot.x, 0f, foot.y);
                    side.Add(h);
                }
            }
        }

        int needSide = 0, needCeil = 0;
        foreach (var e in events)
        {
            needSide += e.ceiling ? e.count - 1 : e.count;
            if (e.ceiling) needCeil++;
        }
        Spread(side, _sideSites, needSide + 1);
        Spread(ceil, _ceilingSites, needCeil + 1);
        if (rejects.Count > 0)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in rejects)
                sb.Append($"{kv.Key} {kv.Value}，");
            Debug.Log($"[BreachDirector] 候选：侧墙 {side.Count}，天花板 {ceil.Count}；没通过的：{sb}");
        }
    }

    /// <summary>
    /// 从候选里挑 count 个，尽量散开：第一个随机，之后每次挑离已选的洞位和已有的洞最远的（带一点随机），
    /// 不到 minSpacing 就不要了。结果按挑出的顺序排列，所以同一波里先后用到的洞位彼此离得远。
    /// </summary>
    void Spread(List<Hole> candidates, List<Hole> result, int count)
    {
        var taken = new List<Vector3>();
        foreach (var h in _holes) taken.Add(h.via);
        foreach (var h in _sideSites) taken.Add(h.via);
        foreach (var h in _ceilingSites) taken.Add(h.via);
        while (result.Count < count && candidates.Count > 0)
        {
            int pick = -1;
            float best = -1f;
            for (int i = 0; i < candidates.Count; i++)
            {
                float d = float.MaxValue;
                foreach (var t in taken)
                    d = Mathf.Min(d, Vector3.Distance(t, candidates[i].via));
                if (d < minSpacing)
                    continue;
                d = Mathf.Min(d, 6f) * Random.Range(0.75f, 1f);
                if (d > best) { best = d; pick = i; }
            }
            if (pick < 0)
                break;
            result.Add(candidates[pick]);
            taken.Add(candidates[pick].via);
            candidates.RemoveAt(pick);
        }
    }

#if UNITY_EDITOR
    void OnDrawGizmos()
    {
        if (_director == null)
            return;
        void Draw(Hole h, Color c)
        {
            Gizmos.color = c;
            Vector3 w = h.wall != null ? h.wall.WorldPoint(h.wallPoint) : Vector3.zero;
            Gizmos.DrawWireSphere(w, h.radius);
            if (!h.ceiling)
            {
                Gizmos.DrawLine(w, _director.Room.TransformPoint(new Vector3(h.land.x, _director.FloorY, h.land.z)));
                Gizmos.DrawLine(w, _director.Room.TransformPoint(new Vector3(h.outFoot.x, _director.FloorY, h.outFoot.z)));
            }
        }
        foreach (var h in _sideSites) Draw(h, h.pounding ? Color.red : Color.yellow);
        foreach (var h in _ceilingSites) Draw(h, new Color(0.4f, 0.7f, 1f));
        foreach (var h in _holes) Draw(h, Color.green);
    }
#endif
}

/// <summary>撞墙时从墙面崩出来的小碎屑：不透明的小方块，自己算抛物线，落一会儿就缩小消失。不带刚体和碰撞体。</summary>
public class WallChips : MonoBehaviour
{
    static readonly Stack<WallChips> Pool = new();
    static Mesh s_Cube;
    Vector3 _velocity, _spin;
    float _age, _life, _size;

    public static void Burst(Vector3 point, Vector3 inward, Material material, int count)
    {
        if (material == null)
            return;
        if (s_Cube == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            s_Cube = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
        }
        for (int i = 0; i < count; i++)
        {
            WallChips c = null;
            while (Pool.Count > 0 && c == null)
                c = Pool.Pop();
            if (c == null)
            {
                var go = new GameObject("WallChip");
                go.AddComponent<MeshFilter>().sharedMesh = s_Cube;
                var r = go.AddComponent<MeshRenderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                c = go.AddComponent<WallChips>();
            }
            c.GetComponent<MeshRenderer>().sharedMaterial = material;
            Vector3 scatter = Vector3.ProjectOnPlane(Random.insideUnitSphere, inward);
            c.transform.SetPositionAndRotation(point + scatter * 0.25f + inward * 0.02f, Random.rotation);
            c._velocity = inward * Random.Range(0.6f, 1.6f) + scatter * 0.9f + Vector3.up * Random.Range(0.2f, 0.9f);
            c._spin = Random.insideUnitSphere * 400f;
            c._age = 0f;
            c._life = Random.Range(0.55f, 0.9f);
            c._size = Random.Range(0.02f, 0.045f);
            c.transform.localScale = Vector3.one * c._size;
            c.gameObject.SetActive(true);
        }
    }

    void Update()
    {
        float dt = Time.deltaTime;
        _age += dt;
        if (_age >= _life)
        {
            gameObject.SetActive(false);
            Pool.Push(this);
            return;
        }
        _velocity += Physics.gravity * dt;
        transform.position += _velocity * dt;
        transform.Rotate(_spin * dt, Space.Self);
        transform.localScale = Vector3.one * (_size * Mathf.Clamp01((_life - _age) / 0.25f));
    }
}
