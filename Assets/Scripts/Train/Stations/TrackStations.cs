using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 在生成好的房间轨道上布置一局的站点，并安排列车的行程：
///   起点门架 → 装金币站 1（约 40%）→ 装金币站 2（约 75%）→ 终点门架。
///
/// 站点只放在"地面、平直、立柱脚下是空地"的位置：从目标位置开始前后搜索，找到第一个合格的点。
///  - 起点门架：列车车头停在起点线后 gateGap 处，开局矿车是空的。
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
    public float[] stationFractions = { 0.4f, 0.75f };
    [Tooltip("开局车头离起点线多远（米）。")]
    public float gateGap = 0.1f;
    [Tooltip("车头过终点线多少米后停下。")]
    public float finishOvershoot = 0.3f;
    public float minSpacing = 1.5f;
    [Tooltip("目标位置前后最多搜索多远（米）。")]
    public float searchRange = 30f;

    [Header("行程")]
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

    public void Build()
    {
        foreach (var go in _spawned)
            if (go != null)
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

        // 起点门架：只往前找
        float s0 = Search(runner.MinLead + frontZ + gateGap, +1, 0.3f, 0.3f, 0.62f, 0f, taken, max: runner.MinLead + frontZ + gateGap + 2f);
        if (s0 < 0f)
        {
            s0 = runner.MinLead + frontZ + gateGap;
            log.Append("起点门架没有合格位置，放在最前面；");
        }
        StartGateS = s0;
        _startLead = s0 - frontZ - gateGap;
        Place(gateModel, s0, "StartGate", 0.62f, 0f);
        taken.Add(s0);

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
            float target = stationFractions[i] * L;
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

        log.Insert(0, $"轨道 {L:F1} m：起点门架 s={s0:F1}，终点门架 s={sf:F1}，装金币站 [{string.Join(", ", _stations.ConvertAll(x => x.s.ToString("F1")))}]。");
        Debug.Log("[TrackStations] " + log);

        ResetRun();
        runner.SetStops(stops, OnFinished);
        BuildVersion++;
        runner.Restart(_startLead);
    }

    void ResetRun()
    {
        Lost = LostAimedAtRim = 0;
        Coin.RecycleAll();            // 地上散落的、手里拿着的都清掉
        if (coins != null)
            coins.Clear();            // 开局空车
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
        if (loop)
            Invoke(nameof(RestartRun), finishHold);
    }

    /// <summary>火车停进一个装金币站、开始倒金币时。</summary>
    public event System.Action StationPoured;

    /// <summary>重新开局时（到终点后循环，或者失败后）。</summary>
    public event System.Action RunRestarted;

    /// <summary>车上的金币被偷光：这一局失败，过一会儿重新开局。</summary>
    public void FailRun()
    {
        Debug.Log($"[TrackStations] 金币被偷光，失败。撒出 {Lost} 枚");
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
        _spawned.Add(holder.gameObject);
        return holder.gameObject;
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
        // 地面
        for (int i = path.IndexAt(a); i <= Mathf.Min(path.IndexAt(b) + 1, plan.heights.Count - 1); i++)
            if (plan.heights[i] > 0f)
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
        // 立柱脚下：不是障碍、不是家具顶面
        var g = plan.grid;
        const float foot = 0.13f;
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sy in postY > 0f ? new[] { -1f, 1f } : new[] { 0f })
        {
            Vector3 p = c + right * (sx * postX) + fm * (sy * postY);
            foreach (var o in new[] { new Vector2(0, 0), new Vector2(foot, foot), new Vector2(-foot, foot), new Vector2(foot, -foot), new Vector2(-foot, -foot) })
            {
                Vector2 q = RoomLayout.XZ(p) + o;
                if (g.Hard(q) || g.Support(q) > 0f)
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
