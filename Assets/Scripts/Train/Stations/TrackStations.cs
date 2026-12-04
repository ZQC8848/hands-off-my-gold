using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 在生成好的房间轨道上布置一局的站点，并安排列车的行程：
///   起点门架 → 装金币站 1（约 40%）→ 装金币站 2（约 75%）→ 终点门架。
///
/// 站点只放在"地面、平直、立柱脚下是空地"的位置：从目标位置开始前后搜索，找到第一个合格的点。
///  - 起点没有门架（用户 2026-11-12 去掉）：列车从轨道最前面发车，开局矿车里带 startCoins 枚金币。
///  - 装金币站：列车停在矿车正好在桶下的位置，桶翻过来倒金币；停够时间再出发。
///  - 终点门架：车头过线 finishOvershoot 后停下。loop 为真时停 finishHold 秒后回到起点重新开始（测试用）。
/// 站点之间至少隔 minSpacing 米。合格位置找不到的站点会跳过并打日志。
/// </summary>
public class TrackStations : MonoBehaviour
{
    public RoomTrackGenerator track;
    public TrackRunner runner;
    public LocomotiveGenerator locomotive;
    public MineWagonGenerator wagon;
    [Tooltip("车上的金币（实例）。车上的钱就是它的 Count。")]
    public WagonCoins coins;
    [Tooltip("车里的金币堆（显示用；数量由 WagonCoins 管理）。")]
    public CoinPileGenerator pile;
    [Tooltip("Assets/Train/Models/CoinStation.fbx")]
    public GameObject stationModel;
    [Tooltip("Assets/Train/Models/FinishGate.fbx（起点和终点共用）")]
    public GameObject gateModel;
    public Material paletteMaterial;

    [Header("布置")]
    [Tooltip("装金币站在哪：发车位置到终点门架这一段路程的几分之几。两个站把路程三等分：开局带着一点金币跑第一段，每到一站装一次。")]
    public float[] stationFractions = { 1f / 3f, 2f / 3f };
    [Tooltip("开局矿车里带多少枚金币（第一段路上小偷就有东西可偷，也让玩家一开始就有东西要守）。")]
    public int startCoins = 6;
    [Tooltip("车头过终点线多少米后停下。")]
    public float finishOvershoot = 0.3f;
    public float minSpacing = 1.5f;
    [Tooltip("目标位置前后最多搜索多远（米）。")]
    public float searchRange = 30f;

    [Header("行程")]
    [Tooltip("一局从发车到抵达终点的总时长（秒）。车速按轨道长度反算：轨道长就开得快，短就开得慢。0 表示不改车速。")]
    public float runDuration = 300f;   // 场景里暂时是 60（用户 2026-11-11：测试商店用），测完改回 300
    [Tooltip("开发版（Development Build，编辑器里运行也算）里一关多长（秒），方便快速测流程（用户 2026-12-04：30 秒）。正式打包用上面的 runDuration。\n只是火车开得更快；敌人和撞墙的间隔不跟着缩，所以短关卡里出现的敌人和洞比正式的少。设成 0 或者关掉 devShortLevels 就和正式版一样。")]
    public float devRunDuration = 30f;
    public bool devShortLevels = true;

    /// <summary>现在一关实际多长（秒）：开发版用 devRunDuration，正式版用 runDuration。</summary>
    public float RunDuration => devShortLevels && devRunDuration > 0f && Debug.isDebugBuild ? devRunDuration : runDuration;
    [Tooltip("倒完金币后再多停几秒（设计文档里车站总共停约 25 秒，测试时短一点）。")]
    public float stationExtraDwell = 2.5f;
    public float finishHold = 5f;
    public bool loop = true;
    [Tooltip("轨道已经在编辑器里生成好（测试场景）时，Start 时直接布置。MR 场景由 RoomTrackSpawner 在轨道生成后调用 Build。")]
    public bool buildOnStart;

    readonly List<GameObject> _spawned = new();
    readonly List<(CoinStation station, float s)> _stations = new();
    float _startLead;

    /// <summary>车上现在的金币数。</summary>
    public int Loaded => coins != null ? coins.Count : 0;
    public int Lost { get; private set; }
    public float StartGateS { get; private set; } = -1f;
    public float FinishGateS { get; private set; } = -1f;
    public IReadOnlyList<(CoinStation station, float s)> Stations => _stations;
    /// <summary>所有门架和装金币站立柱的脚（房间 XZ）。小人寻路要绕开它们。</summary>
    public IReadOnlyList<Vector2> PostFeet => _postFeet;
    /// <summary>每次 Build 加一，别的系统据此知道站点重新摆过了。</summary>
    public int BuildVersion { get; private set; }
    readonly List<Vector2> _postFeet = new();

    void Start()
    {
        if (buildOnStart)
            Build();
    }

    void OnEnable() => Coin.BecameLoose += OnLost;
    void OnDisable() => Coin.BecameLoose -= OnLost;

    // ---------------------------------------------------------------- 布置

    /// <summary>
    /// 铁轨正在一节节长出来时摆站：车站和终点门架先藏着，等铁轨长到它们的位置再弹出来。
    /// popFromS、popSeconds 和 <see cref="RoomTrackGenerator.GrowIn"/> 的两个参数相同。
    /// </summary>
    public void Build(float popFromS, float popSeconds)
    {
        _popFrom = popFromS;
        _popSeconds = popSeconds;
        _pendingPops.Clear();
        try { Build(); }
        finally { _popSeconds = 0f; }
        foreach (var (go, delay) in _pendingPops)
            if (go != null)
                PopIn.Add(go, delay);
        _pendingPops.Clear();
    }

    float _popFrom, _popSeconds;
    readonly List<(GameObject go, float delay)> _pendingPops = new();

    public void Build()
    {
        foreach (var go in _spawned)
            if (go != null && go.GetComponent<ShrinkAway>() == null)   // 正在缩掉的（上一关的终点门架）让它自己缩完
                Destroy(go);
        _spawned.Clear();
        _stations.Clear();
        _postFeet.Clear();
        EnsureSpellBlocker(locomotive != null ? locomotive.transform : null);
        EnsureSpellBlocker(wagon != null ? wagon.transform : null);
        var plan = track != null ? track.LastPlan : null;
        if (plan?.path == null)
        {
            Debug.LogWarning("[TrackStations] 轨道还没生成");
            return;
        }
        float L = track.Length;
        float frontZ = locomotive.Mesh != null ? locomotive.Mesh.bounds.max.z : 0.45f;
        float wagonOff = runner.OffsetOf(1);
        var taken = new List<float>();
        var log = new System.Text.StringBuilder();

        // 起点没有门架：列车从轨道最前面发车。s0 是发车时车头前端的位置
        _startLead = runner.MinLead;
        float s0 = _startLead + frontZ;
        StartGateS = -1f;

        // 终点门架：只往后找
        float sf = Search(runner.MaxLead + frontZ - finishOvershoot, -1, 0.3f, 0.3f, 0.62f, 0f, taken, min: runner.MaxLead + frontZ - finishOvershoot - 2f);
        if (sf < 0f)
        {
            sf = runner.MaxLead + frontZ - finishOvershoot;
            log.Append("终点门架没有合格位置，放在最后面；");
        }
        FinishGateS = sf;
        Place(gateModel, sf, "FinishGate", 0.62f, 0f);
        taken.Add(sf);

        // 装金币站：门架下面（也就是矿车停的地方）前后各 0.5 m 要在地面上、基本是直的；车头停在弯道或坡上没关系
        var stops = new List<TrackRunner.Stop>();
        float before = 0.5f, after = 0.5f;
        // 先找出所有合格位置，再按目标比例依次挑：离目标最近、且给后面的站留得下位置
        float lo = s0 + 1f, hi = sf - (wagonOff + frontZ) - 0.3f;   // 车头停下时不能越过终点门架
        // 矿车开局停在 s0 + wagonOff - frontZ；装金币站的位置是矿车停下时所在的位置，所以路程从这里量到终点门架前矿车最后停的地方
        float runFrom = _startLead + wagonOff, runTo = sf + finishOvershoot - frontZ + wagonOff;
        var valid = new List<float>();
        for (float x = lo; x <= hi; x += 0.05f)
            if (!taken.Exists(t => Mathf.Abs(t - x) < minSpacing) && SpotOK(x, before, after, 0.56f, 0.36f))
                valid.Add(x);
        var chosen = new List<float>();
        float lowerBound = float.NegativeInfinity;
        for (int i = 0; i < stationFractions.Length; i++)
        {
            int remaining = stationFractions.Length - 1 - i;
            bool Fits(float x)
            {
                // 选了 x 之后，后面 remaining 个站还能依次隔 minSpacing 放下
                float b = x;
                for (int r = 0; r < remaining; r++)
                {
                    int idx = valid.FindIndex(v => v >= b + minSpacing);
                    if (idx < 0)
                        return false;
                    b = valid[idx];
                }
                return true;
            }
            float target = Mathf.Lerp(runFrom, runTo, stationFractions[i]);
            float best = -1f, bestD = float.MaxValue;
            foreach (float x in valid)
                if (x >= lowerBound && Fits(x) && Mathf.Abs(x - target) < bestD)
                {
                    bestD = Mathf.Abs(x - target);
                    best = x;
                }
            if (best < 0f)
            {
                log.Append($"{stationFractions[i]:P0} 处的装金币站没有合格位置，跳过；");
                continue;
            }
            chosen.Add(best);
            lowerBound = best + minSpacing;
        }
        foreach (float sx in chosen)
        {
            float s = sx;
            taken.Add(s);
            var go = Place(stationModel, s, $"CoinStation_{_stations.Count}", 0.56f, 0.36f);
            var st = go.AddComponent<CoinStation>();
            st.Bind(paletteMaterial);
            _stations.Add((st, s));
            float floorY = track.transform.TransformPoint(track.PoseAt(s).position).y;
            stops.Add(new TrackRunner.Stop
            {
                leadS = s + wagonOff,
                dwell = st.Duration + stationExtraDwell,
                onArrive = () => { st.Pour(wagon, floorY); StationPoured?.Invoke(); },
            });
        }
        stops.Add(new TrackRunner.Stop { leadS = sf + finishOvershoot - frontZ, dwell = 0.01f });

        log.Insert(0, $"轨道 {L:F1} m：发车时车头在 s={s0:F1}（没有起点门架），终点门架 s={sf:F1}，装金币站 [{string.Join(", ", _stations.ConvertAll(x => x.s.ToString("F1")))}]。");

        float duration = RunDuration;
        if (duration > 0f)
        {
            float v = SpeedForDuration(_startLead, stops, runner.accel, duration);
            log.Append($" 车速 {v * 100f:F1} cm/s（一关 {duration:F0} 秒{(duration != runDuration ? "，开发版的短关卡" : "")}）。");
            runner.speed = v;
        }
        Debug.Log("[TrackStations] " + log);

        ResetRun();
        runner.SetStops(stops, OnFinished);
        BuildVersion++;
        runner.Restart(_startLead);
    }

    /// <summary>
    /// 让"从 startLead 发车、依次停靠、抵达最后一站"正好用 duration 秒的巡航速度。
    /// 每一段（两站之间）从静止按 accel 加速到巡航速度、再按 accel 减速停下：用时 = 距离 / v + v / accel
    /// （距离太短、加不到巡航速度时是 2·√(距离 / accel)）。中途各站的停靠时间算在总时长里，终点的不算。
    /// 用时随 v 增大而减小，二分求解。停靠时间加起来已经超过 duration 时返回上限速度。
    /// </summary>
    public static float SpeedForDuration(float startLead, List<TrackRunner.Stop> stops, float accel, float duration)
    {
        var leads = new List<float>();
        float dwell = 0f;
        foreach (var st in stops)
            leads.Add(st.leadS);
        leads.Sort();
        for (int i = 0; i < stops.Count; i++)
            if (stops[i].leadS < leads[^1])
                dwell += stops[i].dwell;
        float Time(float v)
        {
            float t = dwell, from = startLead;
            foreach (float lead in leads)
            {
                float d = Mathf.Max(0f, lead - from);
                t += d >= v * v / accel ? d / v + v / accel : 2f * Mathf.Sqrt(d / accel);
                from = lead;
            }
            return t;
        }
        float lo = 0.005f, hi = 1f;
        if (Time(hi) >= duration)
            return hi;
        for (int k = 0; k < 40; k++)
        {
            float mid = (lo + hi) * 0.5f;
            if (Time(mid) > duration)
                lo = mid;
            else
                hi = mid;
        }
        return (lo + hi) * 0.5f;
    }

    void ResetRun()
    {
        Lost = LostAimedAtRim = 0;
        Coin.RecycleAll();            // 地上散落的、手里拿着的都清掉
        if (coins != null)
            coins.SetCount(Mathf.Max(0, LevelCoins));   // 第一关带一点金币；之后带着上一关剩下的
    }

    void OnLost(Coin c)
    {
        Lost++;
        if (c.AimedAtRim)
            LostAimedAtRim++;
    }

    public int LostAimedAtRim { get; private set; }

    void OnFinished()
    {
        Debug.Log($"[TrackStations] 到达终点：车里 {Loaded} 枚，撒出 {Lost} 枚");
        if (runner != null && runner.cars != null && runner.cars.Length > 0)
            Sfx.Play("train_arrive_finish", runner.cars[0].position);
        Finished?.Invoke();
        if (loop && !holdRestart)
            Invoke(nameof(RestartRun), finishHold);
    }

    /// <summary>到终点后先不自动重新开局（商店的传送门出现了，等玩家进去逛完、或者过一会儿没进去，再由它调用 RestartNow）。</summary>
    [System.NonSerialized] public bool holdRestart;

    /// <summary>发车时车头在轨道上的位置（弧长）。</summary>
    public float StartLead => _startLead;

    /// <summary>
    /// 到终点后铁轨要拆掉（TrackRebuilder）：装金币站跟着拆，终点门架留着。站的立柱不再算障碍（传送门选位置、小人寻路用）。
    /// </summary>
    public void RemoveStations()
    {
        foreach (var (station, _) in _stations)
            if (station != null)
            {
                _spawned.Remove(station.gameObject);
                station.gameObject.AddComponent<ShrinkAway>();
            }
        _stations.Clear();
        // 立柱的脚：最前面两个是终点门架的（Build 里先放的门架）
        if (_postFeet.Count > 2)
            _postFeet.RemoveRange(2, _postFeet.Count - 2);
    }

    /// <summary>
    /// 这一关开始时车上的金币数：第一关是 startCoins，之后是上一关结束、逛完商店后剩下的（一局五关，钱跟着车走）。
    /// 重新开始这一关时也回到这个数。
    /// </summary>
    public int LevelCoins => _levelCoins >= 0 ? _levelCoins : startCoins;
    int _levelCoins = -1;
    bool _freshRun;

    /// <summary>下一次 NextLevel 是新的一局的第一关：金币回到 startCoins，不带上一局剩下的。</summary>
    public void NewRunNext() => _freshRun = true;

    /// <summary>新的一关：铁轨换过了（或者没换），按现在的铁轨重新摆站、从头发车。车上的金币带过来。</summary>
    public void NextLevel(float popFromS = 0f, float popSeconds = 0f)
    {
        _levelCoins = _freshRun ? -1 : Loaded;
        _freshRun = false;
        CancelInvoke(nameof(RestartRun));
        RunRestarted?.Invoke();
        Build(popFromS, popSeconds);
    }

    /// <summary>现在就重新开局。</summary>
    public void RestartNow()
    {
        CancelInvoke(nameof(RestartRun));
        RestartRun();
    }

    /// <summary>火车停进一个装金币站、开始倒金币时。</summary>
    public event System.Action StationPoured;

    /// <summary>火车到了终点（这一局成功）。</summary>
    public event System.Action Finished;

    /// <summary>车上的金币被偷光（这一局失败）。</summary>
    public event System.Action Failed;

    /// <summary>重新开局时（到终点后循环，或者失败后）。</summary>
    public event System.Action RunRestarted;

    /// <summary>车上的金币被偷光：这一局失败，过一会儿重新开局。</summary>
    public void FailRun()
    {
        Debug.Log($"[TrackStations] 金币被偷光，失败。撒出 {Lost} 枚");
        Failed?.Invoke();
        CancelInvoke(nameof(RestartRun));
        Invoke(nameof(RestartRun), finishHold);
    }

    void RestartRun()
    {
        RunRestarted?.Invoke();
        ResetRun();
        runner.Restart(_startLead);
    }

    /// <summary>
    /// 给一节车厢加一个盒子碰撞体（Default 层），让法术的瞄准射线和弹体被车身挡住。
    /// 金币在 Debris 层，不和它碰撞，所以倒金币、车斗里的金币都不受影响。
    /// </summary>
    static void EnsureSpellBlocker(Transform car)
    {
        if (car == null || car.Find("SpellBlocker") != null)
            return;
        bool any = false;
        var b = new Bounds();
        foreach (var mf in car.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null || mf.GetComponentInParent<CoinPileGenerator>() != null)
                continue;
            var mb = mf.sharedMesh.bounds;
            for (int c = 0; c < 8; c++)
            {
                Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((c & 1) * 2 - 1, (c >> 1 & 1) * 2 - 1, (c >> 2 & 1) * 2 - 1));
                Vector3 p = car.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
        }
        if (!any)
            return;
        var go = new GameObject("SpellBlocker");
        go.transform.SetParent(car, false);
        go.layer = 0;
        var box = go.AddComponent<BoxCollider>();
        box.center = b.center;
        box.size = b.size;
    }

    /// <param name="postX">立柱离中线的横向距离。</param>
    /// <param name="postY">立柱离门架中心的纵向距离（0 表示只有一排立柱）。</param>
    GameObject Place(GameObject model, float s, string name, float postX, float postY)
    {
        var pose = track.PoseAt(s);
        Vector3 fwd = pose.forward;
        fwd.y = 0f;
        Vector3 f = fwd.normalized, right = Vector3.Cross(Vector3.up, f);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in postY > 0f ? new[] { -1f, 1f } : new[] { 0f })
                _postFeet.Add(RoomLayout.XZ(pose.position + right * (sx * postX) + f * (sy * postY)));
        var holder = new GameObject(name).transform;
        holder.SetParent(track.transform, false);
        holder.SetLocalPositionAndRotation(pose.position, Quaternion.LookRotation(fwd.normalized, Vector3.up));
        if (model != null)
        {
            var m = Instantiate(model, holder, false);
            m.name = model.name;
            if (paletteMaterial != null)
                foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
                    r.sharedMaterial = paletteMaterial;
            // 碰撞体：法术的瞄准射线和弹体会被门架挡住（Default 层；金币在 Debris 层，不受影响）
            foreach (var mf in m.GetComponentsInChildren<MeshFilter>())
                if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                    mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
        }
        AddLegs(holder, pose.position, right, f, postX, postY);
        // 先记下来，等这一轮都摆完（车站的桶、金币都按正常大小建好）再缩到 0：缩成 0 之后再建会算出无效的网格
        if (_popSeconds > 0f && s > _popFrom)
            _pendingPops.Add((holder.gameObject, _popSeconds * (s - _popFrom) / Mathf.Max(0.01f, track.Length - _popFrom)));
        _spawned.Add(holder.gameObject);
        return holder.gameObject;
    }

    /// <summary>
    /// 站点不在地面上（铺在桌面上）时，模型的立柱脚悬在半空：每根立柱往下接一段，一直伸到它正下方的支撑面
    /// （桌面，或者桌子外面的地板）。站点在地面上时什么都不加。
    /// </summary>
    void AddLegs(Transform holder, Vector3 basePos, Vector3 right, Vector3 f, float postX, float postY)
    {
        var plan = track.LastPlan;
        if (plan?.grid == null || track.Room == null)
            return;
        var b = new MeshBuilder();
        bool any = false;
        var rot = Quaternion.LookRotation(f, Vector3.up);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sy in postY > 0f ? new[] { -1f, 1f } : new[] { 0f })
            {
                Vector3 foot = basePos + right * (sx * postX) + f * (sy * postY);
                float ground = track.Room.floorY + plan.grid.Support(RoomLayout.XZ(foot));
                float len = foot.y - ground;
                if (len < 0.02f)
                    continue;
                any = true;
                // holder 的局部坐标：原点在 basePos，朝向 rot
                Vector3 local = Quaternion.Inverse(rot) * (foot - basePos);
                b.AddBox(local + Vector3.down * (len * 0.5f), new Vector3(0.09f, len, 0.09f), TrainColor.DarkWood);
                b.AddBox(local + Vector3.down * (len - 0.015f), new Vector3(0.16f, 0.03f, 0.16f), TrainColor.Slate);
            }
        if (!any)
            return;
        var go = new GameObject("Legs", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(holder, false);
        var mesh = new Mesh { name = "StationLegs", hideFlags = HideFlags.DontSave };
        b.WriteTo(mesh);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = paletteMaterial;
    }

    // ---------------------------------------------------------------- 合格位置

    /// <summary>
    /// 从 target 开始找合格位置：dir = +1 只往前，-1 只往后，0 前后交替。找不到返回 -1。
    /// before / after：这个点前后多长一段要是地面且平直；postX / postY：立柱离中线的横向、纵向距离（postY = 0 表示只有一排立柱）。
    /// </summary>
    float Search(float target, int dir, float before, float after, float postX, float postY, List<float> taken,
        float min = float.NegativeInfinity, float max = float.PositiveInfinity)
    {
        const float step = 0.05f;
        for (float d = 0f; d <= searchRange; d += step)
        {
            foreach (float sign in dir == 0 ? new[] { 1f, -1f } : new[] { (float)dir })
            {
                if (d == 0f && sign < 0f && dir == 0)
                    continue;
                float s = target + sign * d;
                if (s < min || s > max)
                    continue;
                if (taken.Exists(t => Mathf.Abs(t - s) < minSpacing))
                    continue;
                if (SpotOK(s, before, after, postX, postY))
                    return s;
            }
        }
        return -1f;
    }

    bool SpotOK(float s, float before, float after, float postX, float postY)
    {
        var plan = track.LastPlan;
        var path = plan.path;
        float a = s - before, b = s + after;
        if (a < 0.05f || b > path.Length - 0.05f)
            return false;
        // 平的：全在地面上，或者全在同一张桌面上（高度一样）
        float hMin = float.MaxValue, hMax = float.MinValue;
        for (int i = path.IndexAt(a); i <= Mathf.Min(path.IndexAt(b) + 1, plan.heights.Count - 1); i++)
        {
            hMin = Mathf.Min(hMin, plan.heights[i]);
            hMax = Mathf.Max(hMax, plan.heights[i]);
        }
        if (hMax - hMin > 0.01f)
            return false;
        // 架空的平段只有"铺在桌面上"才行（离桌面 deckClearance）；半空中的桥面不放站点
        var g = plan.grid;
        float deckSupport = 0f;
        if (hMax > 0f)
        {
            deckSupport = g.Support(RoomLayout.XZ(path.PositionAt(s)));
            if (deckSupport <= 0f || hMax - deckSupport > 0.15f)
                return false;
        }
        // 上面不能有另一层轨道
        foreach (float cs in plan.crossings)
            if ((RoomLayout.XZ(path.PositionAt(cs)) - RoomLayout.XZ(path.PositionAt(s))).sqrMagnitude < 1.2f * 1.2f)
                return false;
        // 车能从门架里穿过：在立柱所在的这一段（立柱前后 + 柱宽），轨道偏离门架中线不超过
        // 门架内侧半宽 − 车身最大半宽（火车头约 0.28 m）− 2 cm 余量。装金币站内侧半宽 0.45 m，起终点门架 0.5 m。
        Vector3 fm = Flat(path.PoseAt(s).forward);
        Vector3 c = path.PoseAt(s).position;
        Vector3 right = Vector3.Cross(Vector3.up, fm).normalized;
        float window = postY > 0f ? postY + 0.1f : 0.15f;
        float maxLateral = (postY > 0f ? 0.45f : 0.5f) - 0.28f - 0.02f;
        for (float t = -window; t <= window + 1e-4f; t += 0.05f)
        {
            Vector3 p = path.PositionAt(s + t) - c;
            if (Mathf.Abs(Vector3.Dot(p, right)) > maxLateral)
                return false;
        }
        // 立柱脚下：不是障碍，脚下高度一致，而且不高于站点所在的面（立柱可以往下接长到地板，见 Place）
        const float foot = 0.13f;
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sy in postY > 0f ? new[] { -1f, 1f } : new[] { 0f })
        {
            Vector3 p = c + right * (sx * postX) + fm * (sy * postY);
            float footSupport = g.Support(RoomLayout.XZ(p));
            if (footSupport > deckSupport + 0.01f)
                return false;
            foreach (var o in new[] { new Vector2(0, 0), new Vector2(foot, foot), new Vector2(-foot, foot), new Vector2(foot, -foot), new Vector2(-foot, -foot) })
            {
                Vector2 q = RoomLayout.XZ(p) + o;
                if (g.Hard(q) || Mathf.Abs(g.Support(q) - footSupport) > 0.01f)
                    return false;
            }
        }
        return true;
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward;
    }
}
