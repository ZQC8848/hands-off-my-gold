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
        var snap = _runtimeSnapshot ?? JsonUtility.FromJson<RoomWalls.RoomSnapshot>(snapshot.text);
        Room = RoomLayout.FromSnapshot(snap, classification);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        LastPlan = useGrowPlanner
            ? TrackGrowPlanner.Plan(Room, growSettings, _startHint, _fixedStart)
            : TrackPlanner.Plan(Room, settings, _startHint);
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
        foreach (int i in keep)
            railFrames.Add(dense[i]);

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
