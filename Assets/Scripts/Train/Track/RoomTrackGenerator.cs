using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 按真实房间生成整条铁轨：读房间快照 → <see cref="TrackPlanner"/> 规划路线和高度 → 用 <see cref="TrackBuilder"/> 生成钢轨和枕木，
/// 架空段加纵梁和桥墩。本物体要放在 tracking 原点（快照坐标）下，局部坐标就是快照坐标。
/// 实现 <see cref="ITrackPath"/>，<see cref="TrackRunner"/> 可以直接让列车沿它跑。
/// 真机上以后改成从 <see cref="RoomWalls"/> 拿实时数据；编辑器里用快照反复调试。
/// </summary>
public class RoomTrackGenerator : ProceduralMesh, ITrackPath
{
    public RailSpec rail;
    [Tooltip("RoomWalls 在真机上导出的 room_snapshot.json。")]
    public TextAsset snapshot;
    public TrackPlanner.Settings settings = TrackPlanner.Settings.Default;
    [Tooltip("用第二版规划器（片段搜索：S 弯、绕环、桌面上的站位、按房间大小浮动的离墙距离）。关掉就用第一版（沿房间内侧绕一圈）。")]
    public bool useGrowPlanner = true;
    public TrackGrowPlanner.Settings growSettings = TrackGrowPlanner.Settings.Default;
    public RoomLayout.Classification classification = RoomLayout.Classification.Default;
    [Tooltip("钢轨挤出时，中心线简化的容差（米）。越小弯道越圆，面数越多。")]
    public float railSimplifyTolerance = 0.004f;

    // 只在运行时设置；不能被序列化（进 Play 模式重载脚本时 Unity 会把它变成一个空快照，导致规划失败）
    [System.NonSerialized] RoomWalls.RoomSnapshot _runtimeSnapshot;
    [System.NonSerialized] Vector2? _startHint;
    [System.NonSerialized] TrackGrowPlanner.StartPose? _fixedStart;

    /// <summary>下一次生成从这个位置和朝向出发（下一关从上一关的终点接着铺）。传 null 取消。只对第二版规划器有效。</summary>
    public void SetFixedStart(TrackGrowPlanner.StartPose? start) => _fixedStart = start;
    /// <summary>房间大小检查的结果（第二版规划器）。被拒绝时 LastPlan.path 是 null。</summary>
    public RoomFit Fit => LastPlan?.fit;

    public TrackPlanner.Result LastPlan { get; private set; }
    /// <summary>上一次规划用时（毫秒）。</summary>
    public float PlanMilliseconds { get; private set; }

    /// <summary>运行时用实时房间数据生成（优先于 snapshot 资源）。startHint 是玩家所在位置（本物体局部 XZ），起点放在离它近的那头。</summary>
    public void SetRoom(RoomWalls.RoomSnapshot room, Vector2? startHint)
    {
        _runtimeSnapshot = room;
        _startHint = startHint;
        _appliedPlan = null;
        Rebuild();
    }

    // 已经算好的路线（下一关的路线在后台线程里提前算好，见 PlanNextAsync）：不为空时 Build 直接用它，不再规划
    [System.NonSerialized] TrackPlanner.Result _appliedPlan;

    /// <summary>
    /// 在后台线程里规划下一条路线（从 start 出发），不占主线程。规划只读房间布局、只做计算，不碰任何 Unity 物体。
    /// 规划一条要半秒左右（Swan 实测 515 ms），放在主线程会卡住画面。算完用 <see cref="ApplyPlan"/> 换上。
    /// </summary>
    public System.Threading.Tasks.Task<TrackPlanner.Result> PlanNextAsync(TrackGrowPlanner.StartPose? start, Vector2? startHint, int seed)
    {
        var room = Room;
        var st = growSettings;
        st.seed = seed;
        return System.Threading.Tasks.Task.Run(() =>
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var plan = TrackGrowPlanner.Plan(room, st, startHint, start);
            plan.log.Add($"后台规划用时 {watch.Elapsed.TotalMilliseconds:F0} ms");
            return plan;
        });
    }

    /// <summary>换上一条已经算好的路线，重新生成铁轨的模型（主线程）。</summary>
    public void ApplyPlan(TrackPlanner.Result plan)
    {
        _appliedPlan = plan;
        Rebuild();
    }
    public RoomLayout Room { get; private set; }

    RailSpec ITrackPath.Rail => rail;
    public float Length => LastPlan?.path?.Length ?? 0f;
    public Pose PoseAt(float s) => LastPlan?.path?.PoseAt(s) ?? new Pose(Vector3.zero, Quaternion.identity);

    protected override void Build(MeshBuilder b)
    {
        LastPlan = null;
        if (rail == null || (_runtimeSnapshot == null && snapshot == null))
            return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        if (_appliedPlan != null && Room != null)
            LastPlan = _appliedPlan;
        else
        {
            var snap = _runtimeSnapshot ?? RoomWalls.Parse(snapshot.text);
            Room = RoomLayout.FromSnapshot(snap, classification);
            LastPlan = useGrowPlanner
                ? TrackGrowPlanner.Plan(Room, growSettings, _startHint, _fixedStart)
                : TrackPlanner.Plan(Room, settings, _startHint);
        }
        PlanMilliseconds = (float)watch.Elapsed.TotalMilliseconds;
        var path = LastPlan.path;
        if (path == null)
        {
            Debug.LogWarning($"[RoomTrackGenerator] 规划失败：{string.Join("；", LastPlan.log)}（{(LastPlan.fit != null ? LastPlan.fit.Message : "")} " +
                             $"地板 {Room.floor.Count} 点，墙 {Room.walls.Count}，家具 {Room.boxes.Count}，runtime={_runtimeSnapshot != null}）");
            return;
        }

        // 密集标架（每个采样点一个），枕木和纵梁用；钢轨用简化后的标架
        int n = path.Points.Count;
        var dense = new Pose[n];
        for (int i = 0; i < n; i++)
            dense[i] = path.PoseAt(path.CumulativeAt(i));
        var keep = Simplify3D(path.Points, railSimplifyTolerance);
        var railFrames = new List<Pose>(keep.Count);
        // 直线上简化之后一段钢轨可以很长；铁轨要切成一节一节做动画，所以每隔不到半节再留一个标架
        float maxGap = Mathf.Max(0.05f, sectionLength * 0.5f);
        int last = -1;
        foreach (int i in keep)
        {
            if (last >= 0)
                for (int k = last + 1; k < i; k++)
                    if (path.CumulativeAt(k) - path.CumulativeAt(last) >= maxGap)
                    {
                        railFrames.Add(dense[k]);
                        last = k;
                    }
            railFrames.Add(dense[i]);
            last = i;
        }

        TrackBuilder.BuildRails(b, rail, railFrames);
        TrackBuilder.BuildSleepers(b, rail, dense);
        BuildStringers(b, dense, LastPlan.heights);
        foreach (var pier in LastPlan.piers)
            BuildPier(b, pier);
        BuildBuffer(b, path.PoseAt(path.Length - 0.05f), 1f);
        BuildBuffer(b, path.PoseAt(0.05f), -1f);
    }

    /// <summary>轨道尽头的车挡：两根短柱 + 一道红色横梁（和挂钩同高）+ 两根往外撑的斜撑。outward = +1 表示朝前进方向那头。</summary>
    void BuildBuffer(MeshBuilder b, Pose pose, float outward)
    {
        Vector3 fwd = pose.forward;
        fwd.y = 0f;
        var rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
        Vector3 right = rot * Vector3.right, f = rot * Vector3.forward * outward, up = Vector3.up;
        Vector3 p = pose.position;
        float beamY = rail.RailTop + 0.12f; // 挂钩高度
        foreach (float sx in new[] { -1f, 1f })
        {
            Vector3 foot = p + right * (sx * rail.gauge * 0.5f);
            b.AddBox(foot + up * (beamY * 0.5f + 0.01f), new Vector3(0.05f, beamY + 0.02f, 0.05f), rot, TrainColor.Slate);
            b.AddBeam(foot + up * (beamY - 0.01f) + f * 0.02f, foot + f * 0.2f + up * 0.012f, 0.04f, 0.04f, right, TrainColor.DarkWood);
        }
        b.AddBox(p + up * beamY - f * 0.035f, new Vector3(rail.gauge + 0.16f, 0.07f, 0.05f), rot, TrainColor.RedBrown);
        b.AddBox(p + up * beamY - f * 0.065f, new Vector3(rail.gauge + 0.04f, 0.04f, 0.012f), rot, TrainColor.White);
    }

    /// <summary>架空段每根钢轨下面一道纵梁，把枕木托住。</summary>
    void BuildStringers(MeshBuilder b, Pose[] dense, List<float> heights)
    {
        const int stride = 4;
        float w = 0.035f, h = 0.035f;
        int i = 0;
        while (i < dense.Length)
        {
            if (heights[i] <= 0.02f)
            {
                i++;
                continue;
            }
            int e = i;
            while (e < dense.Length && heights[e] > 0.02f)
                e++;
            var frames = new List<Pose>();
            for (int k = i; k < e; k += stride)
                frames.Add(dense[k]);
            frames.Add(dense[e - 1]);
            if (frames.Count >= 2)
                foreach (float side in new[] { -1f, 1f })
                {
                    float x = side * rail.gauge * 0.5f;
                    var profile = new[] { new Vector2(x - w * 0.5f, -h), new Vector2(x + w * 0.5f, -h), new Vector2(x + w * 0.5f, 0f), new Vector2(x - w * 0.5f, 0f) };
                    b.ExtrudeConvexProfile(profile, frames, TrainColor.DarkWood);
                }
            i = e;
        }
    }

    /// <summary>栈桥式桥墩：两根立柱（在两根钢轨正下方）加一道横梁，立在支撑面（地板或桌面）上。</summary>
    void BuildPier(MeshBuilder b, TrackPlanner.Pier pier)
    {
        Vector3 fwd = pier.forward;
        fwd.y = 0f;
        var rot = Quaternion.LookRotation(fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward, Vector3.up);
        float capTop = pier.top.y - 0.035f; // 纵梁底面
        float capH = 0.03f;
        float legTop = capTop - capH;
        float legH = legTop - pier.bottomY;
        Vector3 right = rot * Vector3.right;
        b.AddBox(new Vector3(pier.top.x, capTop - capH * 0.5f, pier.top.z), new Vector3(rail.gauge + 0.12f, capH, 0.05f), rot, TrainColor.DarkWood);
        if (legH <= 0.005f)
            return;
        foreach (float side in new[] { -1f, 1f })
        {
            Vector3 c = new Vector3(pier.top.x, pier.bottomY + legH * 0.5f, pier.top.z) + right * side * rail.gauge * 0.5f;
            b.AddBox(c, new Vector3(0.04f, legH, 0.04f), rot, TrainColor.Wood);
        }
        // 底座
        b.AddBox(new Vector3(pier.top.x, pier.bottomY + 0.01f, pier.top.z), new Vector3(rail.gauge + 0.1f, 0.02f, 0.07f), rot, TrainColor.DarkWood);
    }

    // ---------------------------------------------------------------- 一节一节：拆轨和长轨的动画

    [Header("拆轨、长轨的动画")]
    [Tooltip("铁轨切成多长一节（米）。")]
    public float sectionLength = 0.3f;

    class Section
    {
        public Transform t;
        public Vector3 rest, velocity, spin;
        public float s, start = -1f;
    }

    enum Motion { None, Dismantle, Grow }

    readonly List<Section> _sections = new();
    readonly List<Mesh> _sectionMeshes = new();
    Transform _sectionRoot;
    Motion _motion;
    System.Action _motionDone;
    const float DismantleSeconds = 0.45f, GrowSeconds = 0.3f;

    /// <summary>拆轨或长轨的动画正在播。</summary>
    public bool Animating => _motion != Motion.None;
    public int SectionCount => _sections.Count;

    /// <summary>
    /// 把刚生成的整条铁轨切成一节一节：每个三角面归到离它最近的那段路线上。每节一个子物体，平时关着
    /// （画的是整条的那一个网格，省绘制调用），只在拆轨、长轨的动画期间打开。
    /// </summary>
    protected override void OnBuilt(MeshBuilder b)
    {
        if (!Application.isPlaying)
            return;
        ClearSections();
        var path = LastPlan?.path;
        if (path == null || b.TriangleCount == 0)
            return;
        int count = Mathf.Max(1, Mathf.CeilToInt(path.Length / Mathf.Max(0.05f, sectionLength)));
        float len = path.Length / count;
        // 路线上的采样点按格子存起来，找"最近的采样点"时只看附近几格
        const float cell = 0.2f;
        var buckets = new Dictionary<long, List<int>>();
        long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
        var pts = path.Points;
        for (int i = 0; i < pts.Count; i++)
        {
            long k = Key(Mathf.FloorToInt(pts[i].x / cell), Mathf.FloorToInt(pts[i].z / cell));
            if (!buckets.TryGetValue(k, out var list))
                buckets[k] = list = new List<int>();
            list.Add(i);
        }
        int GroupOf(Vector3 p)
        {
            int cx = Mathf.FloorToInt(p.x / cell), cz = Mathf.FloorToInt(p.z / cell);
            int best = -1;
            float bestD = float.MaxValue;
            for (int ring = 1; ring <= 6 && best < 0; ring++)
                for (int x = cx - ring; x <= cx + ring; x++)
                    for (int z = cz - ring; z <= cz + ring; z++)
                        if (buckets.TryGetValue(Key(x, z), out var list))
                            foreach (int i in list)
                            {
                                float d = (pts[i] - p).sqrMagnitude;
                                if (d < bestD) { bestD = d; best = i; }
                            }
            return best < 0 ? 0 : Mathf.Min(count - 1, Mathf.FloorToInt(path.CumulativeAt(best) / len));
        }
        _sectionRoot = new GameObject("Sections").transform;
        _sectionRoot.SetParent(transform, false);
        var pivots = new Vector3[count];
        for (int g = 0; g < count; g++)
        {
            float mid = (g + 0.5f) * len;
            pivots[g] = path.PositionAt(mid);
            var mesh = new Mesh { name = "TrackSection", hideFlags = HideFlags.DontSave };
            _sectionMeshes.Add(mesh);
            var go = new GameObject("Section " + g);
            go.transform.SetParent(_sectionRoot, false);
            go.transform.localPosition = pivots[g];
            go.layer = gameObject.layer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = paletteMaterial;
            go.SetActive(false);
            _sections.Add(new Section { t = go.transform, rest = pivots[g], s = mid });
        }
        b.WriteSplit(GroupOf, count, pivots, _sectionMeshes);
        _motion = Motion.None;
        GetComponent<MeshRenderer>().enabled = true;
    }

    void ClearSections()
    {
        if (_sectionRoot != null)
            Destroy(_sectionRoot.gameObject);
        foreach (var m in _sectionMeshes)
            if (m != null) Destroy(m);
        _sectionMeshes.Clear();
        _sections.Clear();
        _motion = Motion.None;
    }

    protected override void OnDestroy()
    {
        ClearSections();
        base.OnDestroy();
    }

    /// <summary>画一节一节的（动画期间），还是画整条的那一个网格（平时）。</summary>
    void ShowSections(bool on)
    {
        GetComponent<MeshRenderer>().enabled = !on;
        if (!on)
            foreach (var sec in _sections)
                sec.t.gameObject.SetActive(false);
    }

    /// <summary>
    /// 拆轨（用户 2026-11-12）：从起点开始一节一节散架 —— 弹起来、翻滚、缩小消失，拆到 keepFromS 为止，
    /// 后面的（终点附近、火车停着的那一小节）留着。seconds 是从第一节到最后一节开始拆的总时间。
    /// </summary>
    public void Dismantle(float keepFromS, float seconds, System.Action done)
    {
        if (_sections.Count == 0)
        {
            done?.Invoke();
            return;
        }
        ShowSections(true);
        float now = Time.time;
        foreach (var sec in _sections)
        {
            sec.t.gameObject.SetActive(true);
            sec.t.localPosition = sec.rest;
            sec.t.localRotation = Quaternion.identity;
            sec.t.localScale = Vector3.one;
            if (sec.s >= keepFromS)
            {
                sec.start = -1f;
                continue;
            }
            sec.start = now + seconds * (sec.s / Mathf.Max(0.01f, keepFromS));
            Vector3 side = Random.insideUnitSphere;
            side.y = 0f;
            sec.velocity = Vector3.up * Random.Range(0.5f, 0.9f) + side * 0.45f;
            sec.spin = Random.insideUnitSphere * 420f;
        }
        _motion = Motion.Dismantle;
        _motionDone = done;
    }

    /// <summary>
    /// 长轨：新铁轨从起点开始一节一节从 0 弹到正常大小（略带过冲），像沿着路线铺过去。
    /// shownUntilS 之前的（火车脚下的那一小节）直接就在。长完之后换回整条的网格。
    /// </summary>
    public void GrowIn(float shownUntilS, float seconds, System.Action done)
    {
        if (_sections.Count == 0)
        {
            done?.Invoke();
            return;
        }
        ShowSections(true);
        float now = Time.time, total = Mathf.Max(0.01f, Length - shownUntilS);
        foreach (var sec in _sections)
        {
            sec.t.gameObject.SetActive(true);
            sec.t.localPosition = sec.rest;
            sec.t.localRotation = Quaternion.identity;
            bool shown = sec.s <= shownUntilS;
            sec.t.localScale = shown ? Vector3.one : Vector3.zero;
            sec.start = shown ? -1f : now + seconds * ((sec.s - shownUntilS) / total);
        }
        _motion = Motion.Grow;
        _motionDone = done;
    }

    /// <summary>只显示 shownUntilS 之前的那一小节（火车脚下的），后面的先藏着，等 <see cref="GrowIn"/> 再长出来。</summary>
    public void HideBeyond(float shownUntilS)
    {
        if (_sections.Count == 0)
            return;
        ShowSections(true);
        foreach (var sec in _sections)
        {
            sec.t.gameObject.SetActive(true);
            sec.t.localPosition = sec.rest;
            sec.t.localRotation = Quaternion.identity;
            sec.t.localScale = sec.s <= shownUntilS ? Vector3.one : Vector3.zero;
            sec.start = -1f;
        }
        _motion = Motion.None;
    }

    /// <summary>这一帧有几节刚开始动（给手柄震动用）。</summary>
    public int SectionsStartedThisFrame { get; private set; }

    int _popCount;
    float _popAt = -10f;

    protected override void Update()
    {
        base.Update();
        SectionsStartedThisFrame = 0;
        if (_motion == Motion.None)
            return;
        float now = Time.time, dt = Time.deltaTime;
        bool busy = false;
        foreach (var sec in _sections)
        {
            if (sec.start < 0f)
                continue;
            if (now < sec.start)
            {
                busy = true;
                continue;
            }
            if (now - dt < sec.start)
            {
                SectionsStartedThisFrame++;
                // 一节一节的"哒"：长出来时越往后越高，拆的时候越往后越低
                _popCount = Time.unscaledTime - _popAt > 1f ? 0 : _popCount + 1;
                _popAt = Time.unscaledTime;
                float step = Mathf.Min(_popCount, 40) * 0.012f;
                Sfx.Play(_motion == Motion.Dismantle ? Sfx.Or("track_piece_remove", "track_piece_pop") : "track_piece_pop", sec.t.position, 1f,
                    _motion == Motion.Dismantle ? 1.4f - step : 0.9f + step);
            }
            float tau = now - sec.start;
            if (_motion == Motion.Dismantle)
            {
                float k = Mathf.Clamp01(tau / DismantleSeconds);
                sec.t.localPosition = sec.rest + sec.velocity * tau + Vector3.down * (1.2f * tau * tau);
                sec.t.localRotation = Quaternion.Euler(sec.spin * tau);
                sec.t.localScale = Vector3.one * (1f - k * k);
                if (k >= 1f)
                {
                    sec.t.gameObject.SetActive(false);
                    sec.start = -1f;
                }
                else
                    busy = true;
            }
            else
            {
                float k = Mathf.Clamp01(tau / GrowSeconds);
                // 弹出来：先冲过一点再回到 1
                float e = 1f - (1f - k) * (1f - k);
                sec.t.localScale = Vector3.one * (e + Mathf.Sin(k * Mathf.PI) * 0.18f);
                if (k >= 1f)
                {
                    sec.t.localScale = Vector3.one;
                    sec.start = -1f;
                }
                else
                    busy = true;
            }
        }
        if (busy)
            return;
        var finished = _motion;
        _motion = Motion.None;
        if (finished == Motion.Grow)
        {
            ShowSections(false);    // 长完了：换回整条的网格
            Sfx.Play2D("track_complete");
        }
        var done = _motionDone;
        _motionDone = null;
        done?.Invoke();
    }

    static List<int> Simplify3D(IReadOnlyList<Vector3> pts, float tol)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (s, e) = stack.Pop();
            Vector3 a = pts[s], ab = pts[e] - a;
            float len2 = ab.sqrMagnitude;
            float maxD = 0f;
            int idx = -1;
            for (int i = s + 1; i < e; i++)
            {
                float t = len2 > 1e-12f ? Mathf.Clamp01(Vector3.Dot(pts[i] - a, ab) / len2) : 0f;
                float d = Vector3.Distance(pts[i], a + ab * t);
                if (d > maxD)
                {
                    maxD = d;
                    idx = i;
                }
            }
            if (idx >= 0 && maxD > tol)
            {
                keep[idx] = true;
                stack.Push((s, idx));
                stack.Push((idx, e));
            }
        }
        var r = new List<int>();
        for (int i = 0; i < pts.Count; i++)
            if (keep[i])
                r.Add(i);
        return r;
    }
}
