using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人破墙进场的总管。
/// 2026-12-03 起（用户定）：不再每关预选一批洞位、按固定时间表撞，改成一个一直在转的"压力"：
///   - 每隔一阵撞开一个洞，间隔按难度定（<see cref="easyInterval"/> 等），再乘以墙的完整度系数 ——
///     墙越完整撞得越勤（玩家一直修墙就会招来更多撞击），墙越破越慢；不设下限。
///   - 洞位在要撞的那一刻现选：完好面积大的墙、离已有的洞远的地方优先；找不到隔得够远的位置时，
///     挨着已有的洞撞（把洞扩大），实在没有位置才跳过这一次。
///   - 火车进装金币站时额外同时撞几处（大波，数量按难度）。
/// 下面是原来就有的说明（三击、入口等没变；"洞位每关重新选"那一条已经被上面取代）：
/// 每个洞撞三下：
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
        public bool squadSent;        // 这个洞的小队已经提前从镇上出发了
        public float sill;            // 开口下沿离地板多高（侧墙的入口）
        public bool walk;             // 开口开到了地面：直接跑进来，不用跳
        public float usedAt = -100f;  // 上一次有小人选它的时间
        public int recent;            // 短时间内被选了几次
        // 从落脚点到某个目标的室内路程，算一次存着（见 InsideCost）
        public float insideCost, insideAt = -100f;
        public Vector2 insideTarget, insideLand;
        public MinionNavGrid insideGrid;
    }

    [Header("洞位")]
    [Tooltip("侧墙的洞：半径（米）、洞心离地板的高度范围（米）。")]
    public float sideRadius = 0.5f;
    public Vector2 sideHeight = new Vector2(0.9f, 1.3f);
    [Tooltip("平时那一带（sideHeight）已经没有能撞的位置时，改在这个高度范围里撞（米）：把已有的洞往上扩大。")]
    public Vector2 tallHeight = new Vector2(1.3f, 2.1f);
    [Tooltip("天花板的洞：半径（米）。")]
    public float ceilingRadius = 0.7f;
    [Tooltip("洞和洞之间尽量隔这么远（米）。找不到这么远的位置时不管它，挨着已有的洞撞。原来是 1.5。")]
    public float minSpacing = 1.0f;
    [Tooltip("落脚点离墙多远（米）；洞外面的起跳点离墙多远（米）；小人在墙外从多远的地方跑过来（米）。")]
    public float landDistance = 0.45f, footDistance = 0.5f, runUp = 3f;
    [Tooltip("落脚点离贴地的铁轨至少这么远（米），免得落在车底下。")]
    public float trackClearance = 0.7f;
    [Tooltip("天花板的洞离墙至少这么远（米）。")]
    public float ceilingWallClearance = 0.9f;

    [Header("入口（从墙的实际破损算）")]
    [Tooltip("开口下沿离地不超过这么高（米）算开到了地面，小人直接跑进来。")]
    public float walkSill = 0.12f;
    [Tooltip("小人钻得过去的开口至少这么高、这么宽（米）。")]
    public float passHeight = 0.36f, passWidth = 0.3f;
    [Tooltip("一个宽的开口上每隔这么远（米）取一个入口。")]
    public float portalSpacing = 0.6f;
    [Tooltip("选入口时：刚被别的小人选过的入口每次加这么多米的代价；要跳的入口比能直接跑进来的多算这么多米。")]
    public float crowdCost = 1.2f, leapCost = 0.5f;
    [Tooltip("墙外的小人发现别的入口比现在的近这么多米以上才改道。")]
    public float rerouteGain = 1.5f;

    [Header("三击")]
    [Tooltip("两次撞击之间隔多久（秒）；同一波里几个洞之间错开多久（秒）。")]
    public float hitInterval = 1.3f, stagger = 0.3f;
    [Tooltip("第一、二下的裂纹半径（米）和深度。")]
    public Vector2 crackRadius = new Vector2(0.4f, 0.75f), crackDepth = new Vector2(0.5f, 1.1f);
    [Tooltip("撞击和破开时的声音（可以不填）。")]
    public AudioClip poundClip, breachClip;
    [Tooltip("每次撞击崩出几块小碎屑。")]
    public int chipsPerHit = 5;

    [Header("撞墙的压力（2026-12-03）")]
    [Tooltip("墙基本完好时两次撞墙隔多久（秒），三档难度。原来的时间表一关计划 8 个洞（约 15 秒一个，实际常常只撞开两三个）；\n简单约 1.3 倍、普通约 2 倍、困难约 3.5 倍。")]
    // 2026-12-03 编辑器里各跑一关实测：11 / — / 4.2 秒时简单 16 处、困难 42 处（含车站大波），比目标（约 10 / 16 / 28）多一半，
    // 所以按比例放慢到下面的值。放慢后的数量是按比例算的，没有再实测。
    public float easyInterval = 18f, normalInterval = 12f, hardInterval = 7.5f;
    [Tooltip("墙的完整度（侧墙还在的面积占比）对间隔的倍数：横轴完整度，纵轴倍数。完整度 0.9 以上是 1，越破越慢。")]
    public AnimationCurve integrityFactor = new AnimationCurve(
        new Keyframe(0f, 4.7f), new Keyframe(0.3f, 4.7f), new Keyframe(0.5f, 2.7f), new Keyframe(0.7f, 1.6f), new Keyframe(0.9f, 1f), new Keyframe(1f, 1f));
    [Tooltip("每关开始后过多久撞第一个（秒）。")]
    public float firstDelay = 6f;
    [Tooltip("火车进装金币站时额外同时撞几处，三档难度。")]
    public int easySurge = 2, normalSurge = 3, hardSurge = 5;
    [Tooltip("困难时一次撞两处的机会。")]
    [Range(0f, 1f)] public float hardDoubleChance = 0.3f;
    [Tooltip("同时最多有几处正在撞（三击还没打完的）。")]
    public int maxPounding = 6;
    [Tooltip("平时选洞位时轮到天花板的机会（这一关还没有天花板洞时，第二个洞一定是天花板）。")]
    [Range(0f, 1f)] public float ceilingChance = 0.12f;
    [Tooltip("一个洞破开后，立刻从这个洞进来几个普通小偷（车上有金币时）。")]
    public int squadSize = 2;

    MinionDirector _director;
    TrackStations _stations;
    RoomWalls _walls;
    readonly List<Hole> _holes = new();       // 已经打开的（跨关保留）
    readonly List<Hole> _sideSites = new();   // 这一关还没用的洞位
    readonly List<Hole> _ceilingSites = new();
    float _time, _nextIn, _integrity = 1f, _integrityWait;
    int _openedThisLevel, _ceilingThisLevel, _skipped, _enlarged;
    bool _ready;

    /// <summary>侧墙现在的完整度（0–1）。</summary>
    public float Integrity => _integrity;
    /// <summary>这一关已经开始撞的洞数、其中挨着旧洞扩大的、因为没有位置跳过的（测试和日志用）。</summary>
    public int OpenedThisLevel => _openedThisLevel;
    public int EnlargedThisLevel => _enlarged;
    public int SkippedThisLevel => _skipped;
    readonly Dictionary<BreakableWall, int> _scanned = new();
    float _scanWait;
    readonly List<Vector3> _tmpPath = new();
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
        if (_time > 0f)
            Debug.Log($"[BreachDirector] 上一关：撞了 {_openedThisLevel} 处（其中挨着旧洞的 {_enlarged} 处，天花板 {_ceilingThisLevel} 处），没有位置跳过 {_skipped} 次，结束时墙的完整度 {_integrity:P0}");
        _time = 0f;
        _openedThisLevel = _ceilingThisLevel = _skipped = _enlarged = 0;
        _ready = false;
        _sideSites.Clear();
        _ceilingSites.Clear();
        if (_walls == null)
            _walls = FindFirstObjectByType<RoomWalls>();
        if (_walls == null || !_walls.IsReady || _director == null || _director.Grid == null)
            return;
        RefreshOpenHoles();
        ScanWalls(true);
        var side = new List<Hole>();
        var ceil = new List<Hole>();
        Candidates(side, ceil, true);
        _ready = side.Count > 0 || _holes.Count > 0;
        _integrity = MeasureIntegrity();
        _nextIn = Mathf.Max(1f, firstDelay - (_director != null ? _director.TownLead : 0f));
        Debug.Log($"[BreachDirector] 新的一关：能撞的位置侧墙 {side.Count} 个、天花板 {ceil.Count} 个，已有的入口 {_holes.Count} 个，墙的完整度 {_integrity:P0}，" +
                  $"难度 {GameRun.Current}（完好时每 {BaseInterval:F1} 秒撞一处）" + (_ready ? "" : "。没有能用的洞位，小人改从墙边进出"));
    }

    float BaseInterval => GameRun.Current == GameRun.Difficulty.Easy ? easyInterval : GameRun.Current == GameRun.Difficulty.Hard ? hardInterval : normalInterval;
    int Surge => GameRun.Current == GameRun.Difficulty.Easy ? easySurge : GameRun.Current == GameRun.Difficulty.Hard ? hardSurge : normalSurge;

    /// <summary>侧墙还在的面积占比。天花板不算（它大，又只有鹅用）。</summary>
    float MeasureIntegrity()
    {
        if (_walls == null || !_walls.IsReady || _walls.Info.Walls == null)
            return 1f;
        float total = 0f, missing = 0f;
        foreach (var wall in _walls.Info.Walls)
        {
            if (wall == null || wall.Horizontal)
                continue;
            float t = wall.TotalArea;
            total += t;
            missing += wall.IsCollapsed ? t : wall.MissingArea;
        }
        return total > 0.01f ? Mathf.Clamp01(1f - missing / total) : 1f;
    }

    /// <summary>入口表的版本：侧墙的出入口有增减或者挪了位置就加一（逃跑的小人据此重新选出口）。</summary>
    public int HolesVersion { get; private set; }
    int _holesStamp;

    /// <summary>把现在的侧墙入口算一个指纹，和上次不一样就是入口表变了。</summary>
    void StampHoles()
    {
        if (_director == null || _director.Grid == null)
            return;
        int stamp = 17;
        foreach (var h in _holes)
        {
            if (h.ceiling || !Usable(h))
                continue;
            stamp = unchecked(stamp * 31 + Mathf.RoundToInt(h.land.x * 10f) * 7919 + Mathf.RoundToInt(h.land.z * 10f) * 104729 + 1);
        }
        if (stamp == _holesStamp)
            return;
        _holesStamp = stamp;
        HolesVersion++;
    }

    void Update()
    {
        // 墙上的洞变了（小人撞的、玩家打的、碎块又掉了几块）：重新算入口
        _scanWait -= Time.deltaTime;
        if (_scanWait <= 0f)
        {
            _scanWait = 0.25f;
            ScanWalls(false);
            StampHoles();
        }
        if (!_ready)
            return;
        _time += Time.deltaTime;
        _integrityWait -= Time.deltaTime;
        if (_integrityWait <= 0f)
        {
            _integrityWait = 0.5f;
            _integrity = MeasureIntegrity();
        }
        // 火车到终点之后不再撞新的洞（敌人也不再来了）
        if (_director != null && _director.SpawnsStopped)
            return;
        _nextIn -= Time.deltaTime;
        if (_nextIn > 0f)
            return;
        float factor = Mathf.Max(0.2f, integrityFactor.Evaluate(_integrity));
        _nextIn = BaseInterval * factor * Random.Range(0.8f, 1.2f);
        int count = GameRun.Current == GameRun.Difficulty.Hard && Random.value < hardDoubleChance ? 2 : 1;
        StartBreaches(count, false);
    }

    void OnStationPoured()
    {
        if (_ready && (_director == null || !_director.SpawnsStopped))
            StartBreaches(Surge, true);
    }


    /// <summary>现在开始撞 count 处。洞位现选；正在撞的太多、或者一个位置都找不到时少撞或者不撞。</summary>
    void StartBreaches(int count, bool surge)
    {
        int pounding = _sideSites.Count + _ceilingSites.Count, started = 0, enlarged = 0;
        var side = new List<Hole>();
        var ceil = new List<Hole>();
        Candidates(side, ceil, false);
        List<Hole> tall = null;
        for (int i = 0; i < count && pounding + started < maxPounding; i++)
        {
            // 天花板不能是这一关的第一个洞；这一关还没有天花板洞（鹅要用）时第二个就撞天花板，之后偶尔轮到
            bool wantCeiling = ceil.Count > 0 && _openedThisLevel > 0
                && ((_ceilingThisLevel == 0 && !HasCeilingHole) || Random.value < ceilingChance);
            Hole site = PickOne(wantCeiling ? ceil : side, out bool near);
            if (site == null && wantCeiling)
                site = PickOne(side, out near);
            if (site == null)
            {
                // 平时那一带都撞开了：往高处找，把已有的洞往上扩
                if (tall == null)
                {
                    tall = new List<Hole>();
                    Candidates(tall, new List<Hole>(), false, tallHeight);
                }
                site = PickOne(tall, out near);
                near = site != null;
            }
            if (site == null)
                break;
            if (near) { enlarged++; _enlarged++; }
            if (site.ceiling) { _ceilingThisLevel++; _ceilingSites.Add(site); }
            else _sideSites.Add(site);
            StartCoroutine(Pound(site, started * stagger, surge || _director == null ? 0f : _director.TownLead));
            started++;
        }
        if (started < count)
            _skipped += count - started;
        Debug.Log($"[BreachDirector] {_time:F0} 秒：{(surge ? "车站的大波" : "撞墙")}，开始撞 {started} 处（想撞 {count} 处" +
                  (enlarged > 0 ? $"，其中 {enlarged} 处挨着旧洞" : "") + $"），墙的完整度 {_integrity:P0}，下一次 {_nextIn:F1} 秒后；这一关累计 {_openedThisLevel + started} 处");
    }

    /// <param name="lead">这次撞墙比计划提前了多少秒触发（给小队从镇上跑过来留的时间）。</param>
    IEnumerator Pound(Hole h, float delay, float lead = 0f)
    {
        h.pounding = true;
        _openedThisLevel++;
        try { yield return PoundBody(h, delay, lead); }
        finally
        {
            // 撞完了（或者这一关结束被打断）：不再占"正在撞"的名额
            _sideSites.Remove(h);
            _ceilingSites.Remove(h);
        }
    }

    IEnumerator PoundBody(Hole h, float delay, float lead)
    {
        if (delay > 0f)
            yield return new WaitForSeconds(delay);
        // 有小镇时小队先从镇上出发，撞墙晚一点开始，让洞撞开的时候它们正好跑到洞外
        if (!h.ceiling && _director != null && h.wall != null && !h.wall.IsOpenAt(h.wallPoint, h.radius * 0.5f))
        {
            float eta = _director.PrepareSquad(h, squadSize);
            h.squadSent = eta >= 0f;
            // 没有小队要等（车上没金币）：把提前的那几秒等掉，洞还是在计划的时间撞开
            float wait = h.squadSent ? eta - 2f * hitInterval : lead - 2f * hitInterval;
            if (wait > 0f)
                yield return new WaitForSeconds(wait);
        }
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
        Hole entry = h;
        if (h.ceiling)
            _holes.Add(h);
        else
        {
            // 侧墙：入口从墙的实际破损里算。马上算一次，小队用离洞位最近的那个入口；算不出来就用洞位本身
            ScanWall(h.wall);
            _scanned[h.wall] = h.wall.OpenVersion;
            entry = null;
            foreach (var p in _holes)
                if (!p.ceiling && p.wall == h.wall && Mathf.Abs(p.wallPoint.x - h.wallPoint.x) < 0.8f
                    && (entry == null || Mathf.Abs(p.wallPoint.x - h.wallPoint.x) < Mathf.Abs(entry.wallPoint.x - h.wallPoint.x)))
                    entry = p;
            if (entry == null)
            {
                h.sill = Mathf.Max(0f, h.via.y - h.radius);
                _holes.Add(h);
                entry = h;
            }
        }
        _ready = true;
        Debug.Log($"[BreachDirector] {(h.ceiling ? "天花板" : "侧墙")}的洞{how}：洞心离地 {h.via.y:F2} m，现在共 {_holes.Count} 个入口");
        if (!h.ceiling && _director != null && !h.squadSent)
            _director.OnHoleOpened(entry, squadSize);
        h.squadSent = false;
    }

    // ---------------------------------------------------------------- 撞击的反馈

    void Feedback(Hole h, int hit)
    {
        Vector3 world = h.wall.WorldPoint(h.wallPoint, 0f);
        Sfx.Play(hit == 2 ? (h.ceiling ? Sfx.Or("ceiling_breach", "wall_breach") : "wall_breach") : "wall_pound", world, hit == 0 ? 0.75f : 1f, hit == 1 ? 1.06f : 1f);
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

    readonly List<(Hole hole, float cost)> _ranked = new();
    readonly List<(Hole hole, float rest, float atLeast)> _lower = new();
    /// <summary>测试用：把寻路次数的峰值清零。</summary>
    public void ResetPathsPeak() => PathsPeak = 0;

    /// <summary>
    /// 挑一个进场的入口：按总路程排（墙外要跑的 + 房间里从落脚点到 target 的寻路距离 + 拥挤 + 要不要跳），
    /// 在最好的 topN 个里随机一个（只算比最好的差不到 3 米的）。topN = 1 就是总走最近的。
    /// </summary>
    public Hole PickEntry(Vector2 target, int topN)
    {
        // 先按"不寻路也知道的下限"（墙外的路 + 直线距离）排，从小的开始算真实路程；
        // 下限已经比目前最好的差 3 米以上的，不可能被选中，后面的都不用算
        _lower.Clear();
        foreach (var h in _holes)
            if (!h.ceiling && Usable(h))
            {
                float rest = RestCost(h, null);
                _lower.Add((h, rest, rest + Vector2.Distance(new Vector2(h.land.x, h.land.z), target)));
            }
        if (_lower.Count == 0)
            return null;
        _lower.Sort((a, b) => a.atLeast.CompareTo(b.atLeast));
        _ranked.Clear();
        float bestCost = float.MaxValue;
        foreach (var e in _lower)
        {
            if (e.atLeast >= bestCost + 3f)
                break;
            float c = e.rest + InsideCost(e.hole, target);
            _ranked.Add((e.hole, c));
            if (c < bestCost) bestCost = c;
        }
        _ranked.Sort((a, b) => a.cost.CompareTo(b.cost));
        int n = 1;
        while (n < topN && n < _ranked.Count && _ranked[n].cost < _ranked[0].cost + 3f)
            n++;
        var pick = _ranked[Random.Range(0, n)].hole;
        pick.recent = Time.time - pick.usedAt < 3f ? pick.recent + 1 : 1;
        pick.usedAt = Time.time;
        return pick;
    }

    /// <summary>
    /// 这个入口对一个要去 target 的小人有多远（米）。from 为空：小人还没出现，墙外的路按这一侧最近的刷新点算；
    /// from 不为空：小人已经在墙外的 from（房间坐标），墙外的路从它现在的位置算，走不到的（要穿过房间）返回无穷大。
    /// </summary>
    float EntryCost(Hole h, Vector2 target, Vector2? from)
    {
        float rest = RestCost(h, from);
        return rest == float.MaxValue ? rest : rest + InsideCost(h, target);
    }

    /// <summary>室内路程存多久、目标挪多远以内还算数。矿车一直在动，差这点路程不影响选哪个入口（改道要近 rerouteGain 米以上才改）。</summary>
    const float InsideCacheSeconds = 3f, InsideCacheMove = 0.75f;

    /// <summary>这一帧里真的做了几次寻路（真机上卡顿的来源，测试时看这个数）。</summary>
    public int PathsThisFrame { get; private set; }
    public int PathsPeak { get; private set; }
    int _pathFrame = -1;

    /// <summary>
    /// 从这个入口的落脚点走到 target 的室内路程。这段路对所有小人都一样，所以每个入口只算一次存着：
    /// 目标没怎么动、落脚点和地图都没变、还没过期就直接用。
    /// （2026-11-12 真机：以前每个墙外的小人对每个入口各寻一次路，29 个入口时每半秒卡一帧 40–110 毫秒。）
    /// </summary>
    float InsideCost(Hole h, Vector2 target)
    {
        var g = _director.Grid;
        Vector2 land = new Vector2(h.land.x, h.land.z);
        if (h.insideGrid == g && Time.time - h.insideAt < InsideCacheSeconds
            && (h.insideTarget - target).sqrMagnitude < InsideCacheMove * InsideCacheMove
            && (h.insideLand - land).sqrMagnitude < 1e-4f)
            return h.insideCost;
        if (_pathFrame != Time.frameCount) { _pathFrame = Time.frameCount; PathsThisFrame = 0; }
        PathsThisFrame++;
        if (PathsThisFrame > PathsPeak) PathsPeak = PathsThisFrame;
        float inside = Vector2.Distance(land, target) * 1.3f;
        if (g.FindPath(land, 0f, target, 0f, _tmpPath) && _tmpPath.Count > 0)
        {
            inside = 0f;
            Vector3 prev = new Vector3(land.x, 0f, land.y);
            foreach (var p in _tmpPath) { inside += Vector2.Distance(new Vector2(prev.x, prev.z), new Vector2(p.x, p.z)); prev = p; }
        }
        h.insideCost = inside;
        h.insideAt = Time.time;
        h.insideTarget = target;
        h.insideLand = land;
        h.insideGrid = g;
        return inside;
    }

    /// <summary>
    /// 入口代价里不用寻路的部分：墙外的路 + 拥挤 + 要不要跳。from 不为空时从小人现在的位置算，
    /// 要穿过房间才到得了的返回无穷大（这个判断在寻路之前，这样的入口不用再算室内路程）。
    /// </summary>
    float RestCost(Hole h, Vector2? from)
    {
        Vector2 foot = new Vector2(h.outFoot.x, h.outFoot.z);
        float outside;
        if (from.HasValue)
        {
            Vector2 to = foot - from.Value;
            outside = to.magnitude;
            // 要从墙的外侧接近洞口；从侧面或背面过去就得穿过房间
            if (outside > 0.3f && Vector2.Dot(to / outside, h.inward) < 0.35f)
                return float.MaxValue;
        }
        else
        {
            outside = runUp;
            var town = _director.Town;
            if (town != null)
            {
                Vector3 footW = _director.Room.TransformPoint(new Vector3(foot.x, _director.FloorY, foot.y));
                float run = town.NearestRun(footW, _director.Room.TransformDirection(new Vector3(-h.inward.x, 0f, -h.inward.y)));
                if (run >= 0f) outside = run;
            }
        }
        float crowd = Time.time - h.usedAt < 3f ? h.recent * crowdCost : 0f;
        return outside + crowd + (h.walk ? 0f : leapCost);
    }

    /// <summary>
    /// 墙外的小人（在 from，要去 target，现在赶往 current）该不该改去别的入口：
    /// 现在的入口没了，或者有一个比它近 rerouteGain 米以上的，就返回那个更好的入口。
    /// 室内路程不会比直线短，所以直线算下来已经赢不了的入口直接跳过，不寻路。
    /// </summary>
    public Hole BetterEntry(Hole current, Vector2 from, Vector2 target)
    {
        bool gone = current == null || !_holes.Contains(current) || !Usable(current);
        float now = gone ? float.MaxValue : EntryCost(current, target, from);
        Hole best = null;
        float bestCost = float.MaxValue;
        foreach (var h in _holes)
        {
            if (h.ceiling || h == current || !Usable(h))
                continue;
            float rest = RestCost(h, from);
            if (rest == float.MaxValue)
                continue;
            float atLeast = rest + Vector2.Distance(new Vector2(h.land.x, h.land.z), target);
            if (atLeast >= bestCost || (!gone && atLeast + rerouteGain >= now))
                continue;
            float c = rest + InsideCost(h, target);
            if (c < bestCost) { bestCost = c; best = h; }
        }
        if (best == null || bestCost == float.MaxValue)
            return null;
        return gone || bestCost + rerouteGain < now ? best : null;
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
            // 侧墙的入口全部重新算（ScanWalls），这里只留天花板的洞
            if (h.wall == null || !h.ceiling) _holes.RemoveAt(i);
        }
        _scanned.Clear();
    }

    // ---------------------------------------------------------------- 从墙的实际破损算入口

    /// <summary>检查每面侧墙的洞有没有变（或者 force：全部重算），变了的重新算入口。</summary>
    void ScanWalls(bool force)
    {
        if (_walls == null || !_walls.IsReady || _director == null || _director.Grid == null)
            return;
        foreach (var wall in _walls.Info.Walls)
        {
            if (wall == null || wall.Horizontal)
                continue;
            if (!force && _scanned.TryGetValue(wall, out int v) && v == wall.OpenVersion)
                continue;
            _scanned[wall] = wall.OpenVersion;
            if (wall.OpenVersion == 0 && !wall.IsCollapsed)
                continue; // 还没破过
            ScanWall(wall);
        }
        if (_holes.Count > 0)
            _ready = true;
    }

    /// <summary>
    /// 一面侧墙上现在有哪些入口。把墙面按 5 cm 分格，看哪些格是通的；一列上找最低的一段够高（passHeight）、
    /// 左右也通（够 passWidth 宽）的空当，连着的列是一个开口；每个开口每隔 portalSpacing 取下沿最低的那一列做入口。
    /// 洞后面有家具的，下沿抬到家具上面。下沿贴地的入口直接跑进来，其余的从下沿上面跳过去。位置没怎么变的入口沿用原来的对象（有小人正赶往它）。
    /// </summary>
    void ScanWall(BreakableWall wall)
    {
        var old = new List<Hole>();
        for (int i = _holes.Count - 1; i >= 0; i--)
            if (!_holes[i].ceiling && _holes[i].wall == wall) { old.Add(_holes[i]); _holes.RemoveAt(i); }
        var grid = wall.OpenGrid();
        if (grid == null)
            return;
        const float step = BreakableWall.RasterStep;
        int nx = grid.GetLength(0), ny = grid.GetLength(1);
        int needH = Mathf.CeilToInt(passHeight / step), half = Mathf.Max(1, Mathf.CeilToInt(passWidth * 0.5f / step));
        var room = _director.track.Room;
        Vector3 inR = _director.Room.InverseTransformDirection(wall.Inward);
        Vector2 inward = new Vector2(inR.x, inR.z).normalized;
        float bottom = ToRoom3(wall.WorldPoint(Vector2.zero)).y; // 墙底离地板多高

        // 每一列：最低的那段够高、左右够宽的空当从第几格开始（-1 = 没有）
        var low = new int[nx];
        for (int i = 0; i < nx; i++)
        {
            low[i] = -1;
            if (i < half || i >= nx - half)
                continue;
            int Lowest(int from)
            {
                int run = 0;
                for (int j = from; j < ny; j++)
                {
                    bool open = true;
                    for (int k = -half; k <= half && open; k++)
                        open = grid[i + k, j];
                    run = open ? run + 1 : 0;
                    if (run >= needH) return j - run + 1;
                }
                return -1;
            }
            low[i] = Lowest(0);
            if (low[i] < 0)
                continue;
            // 洞后面有家具：从家具上面过。开口在家具上面还够高才算
            Vector3 at = ToRoom3(wall.WorldPoint(new Vector2((i + 0.5f) * step, 0f)));
            float furniture = _director.FurnitureTopUnder(new Vector2(at.x, at.z) + inward * 0.3f, 0.3f);
            if (furniture > bottom + low[i] * step + 0.05f)
                low[i] = Lowest(Mathf.CeilToInt((furniture + 0.1f - bottom) / step));
        }
        int per = Mathf.Max(1, Mathf.RoundToInt(portalSpacing / step));
        for (int i = 0; i < nx; i++)
        {
            if (low[i] < 0)
                continue;
            // 一个开口：连着的列；每 per 列一段，取下沿最低的一列（一样低取靠中间的）
            int end = i;
            while (end + 1 < nx && low[end + 1] >= 0) end++;
            for (int a = i; a <= end; a += per)
            {
                int b = Mathf.Min(end, a + per - 1), pick = a;
                float mid = (a + b) * 0.5f;
                for (int c = a; c <= b; c++)
                    if (low[c] < low[pick] || (low[c] == low[pick] && Mathf.Abs(c - mid) < Mathf.Abs(pick - mid)))
                        pick = c;
                AddPortal(wall, old, room, inward, bottom, (pick + 0.5f) * step, low[pick] * step);
            }
            i = end;
        }
    }

    void AddPortal(BreakableWall wall, List<Hole> old, RoomLayout room, Vector2 inward, float bottom, float x, float y)
    {
        float sill = Mathf.Max(0f, bottom + y);
        if (sill > 2.2f)
            return;
        bool walk = sill <= walkSill;
        Vector3 via = ToRoom3(wall.WorldPoint(new Vector2(x, y)));
        via.y = walk ? 0f : sill + 0.06f; // 小人的脚从下沿上面一点过去
        Vector2 c = new Vector2(via.x, via.z);
        if (room.InsideFloor(c - inward * 0.6f))
            return; // 墙外还是房间（隔断）
        Hole h = null;
        foreach (var o in old)
            if (Mathf.Abs(o.wallPoint.x - x) < 0.35f && !_holes.Contains(o)) { h = o; break; }
        if (h == null)
            h = new Hole { wall = wall };
        h.wallPoint = new Vector2(x, y + passHeight * 0.5f);
        h.radius = passHeight * 0.5f;
        h.via = via;
        h.inward = inward;
        h.sill = sill;
        h.walk = walk;
        h.open = true;
        if (!PlaceLanding(h, out _))
            return;
        Vector2 foot = c - inward * footDistance;
        h.outFoot = new Vector3(foot.x, 0f, foot.y);
        _holes.Add(h);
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

    /// <summary>现在墙和天花板上所有能撞的位置（已经破了的、被挡住的、没有落脚点的都不算）。</summary>
    void Candidates(List<Hole> side, List<Hole> ceil, bool log) => Candidates(side, ceil, log, sideHeight);

    /// <param name="band">侧墙洞心离地的高度范围。平时是 sideHeight；那一带都撞开了之后用更高的 tallHeight，把已有的洞往上扩。</param>
    void Candidates(List<Hole> side, List<Hole> ceil, bool log, Vector2 band)
    {
        var room = _director.track.Room;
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
                    float height = Random.Range(band.x, band.y);
                    var wp = new Vector2(x, height - bottom);
                    if (wp.y - r < 0.05f || wp.y + r > size.y - 0.15f) { Reject("墙不够高"); continue; }
                    if (wall.IsOpenAt(wp, r * 0.5f)) { Reject("已经破了"); continue; }
                    // 往高处撞只用来把已有的洞往上扩：正下方平时那一带必须已经是通的（不在高处凭空开一个够不着的洞）
                    if (band.x > sideHeight.x + 0.01f && !wall.IsOpenAt(new Vector2(x, (sideHeight.x + sideHeight.y) * 0.5f - bottom), r * 0.5f)) { Reject("下面没有洞"); continue; }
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

        if (log && rejects.Count > 0)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var kv in rejects)
                sb.Append($"{kv.Key} {kv.Value}，");
            Debug.Log($"[BreachDirector] 候选：侧墙 {side.Count}，天花板 {ceil.Count}；没通过的：{sb}");
        }
    }

    /// <summary>
    /// 从候选里挑一个并把它从候选里拿走：离已有的洞、正在撞的位置越远越好，所在的墙越完整越好（带一点随机）。
    /// 没有隔得到 minSpacing 的位置时，挑一个挨着已有的洞的（near = true，撞开就是把那个洞扩大）；候选是空的返回 null。
    /// </summary>
    Hole PickOne(List<Hole> candidates, out bool near)
    {
        near = false;
        if (candidates.Count == 0)
            return null;
        var taken = new List<Vector3>();
        foreach (var h in _holes) taken.Add(h.via);
        foreach (var h in _sideSites) taken.Add(h.via);
        foreach (var h in _ceilingSites) taken.Add(h.via);
        var intact = new Dictionary<BreakableWall, float>();
        int pick = -1, pickNear = -1;
        float best = -1f, bestNear = -1f;
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            float d = float.MaxValue;
            foreach (var t in taken)
                d = Mathf.Min(d, Vector3.Distance(t, c.via));
            if (!intact.TryGetValue(c.wall, out float frac))
            {
                float total = c.wall.TotalArea;
                intact[c.wall] = frac = total > 0.01f ? 1f - c.wall.MissingArea / total : 1f;
            }
            float score = Mathf.Min(d, 6f) * Random.Range(0.75f, 1f) * (0.6f + 0.4f * frac);
            // 正在撞的位置旁边不再开一个（两个三击叠在一起）
            bool onPounding = false;
            foreach (var h in _sideSites) onPounding |= Vector3.Distance(h.via, c.via) < c.radius * 1.2f;
            foreach (var h in _ceilingSites) onPounding |= Vector3.Distance(h.via, c.via) < c.radius * 1.2f;
            if (onPounding)
                continue;
            if (d >= minSpacing) { if (score > best) { best = score; pick = i; } }
            else if (score > bestNear) { bestNear = score; pickNear = i; }
        }
        if (pick < 0) { pick = pickNear; near = pick >= 0; }
        if (pick < 0)
            return null;
        var chosen = candidates[pick];
        candidates.RemoveAt(pick);
        return chosen;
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
