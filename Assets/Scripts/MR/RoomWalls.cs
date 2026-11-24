using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ByteDance.PICO.XR;
using Unity.XR.CoreUtils;
using UnityEngine;

/// <summary>
/// 读取 PICO 的房间数据，在每面墙和天花板上生成一个叠加模式的 <see cref="BreakableWall"/>。
///
/// - Wall 和 VirtualWall（Box2D）、天花板（多边形，取外接矩形）都可破坏。VirtualWall 常和真实墙重叠在同一个位置，
///   和某面 Wall 共面且落在它范围内的 VirtualWall 会被丢掉，避免一次命中开两个洞。
/// - 门、窗等嵌在墙上的 Box2D 不单独处理：它们在墙的矩形里，和墙一起被切成碎块。
/// - 家具（Box3D）等其他标签一律不生成任何东西。
/// - 地板多边形生成一块碰撞体（RoomFloor 层），给掉落的碎块落地用。
///
/// 墙厚 wallThickness 往墙外长：碎块的正面和真实墙面重合并朝向房间，背面在墙外。
/// 锚点位姿在 tracking 空间里，所以全部挂在 XR Origin 的 TrackablesParent 下；每次启动 tracking 原点会变，
/// 所以每次都重新查询、重新搭建。
///
/// 快照：真机上查到的锚点数据会写到 persistentDataPath/room_snapshot.json。把它拉进项目、赋给 snapshot 后，
/// 编辑器里 Scene 视图会用 Gizmos 画出整个房间（不用 Play），Play 时也用它搭建真实墙，方便在编辑器里复现真机的房间。
/// 查询流程沿用 2026-10-27 在 Swan 上验证过的 RoomSurfaces：StartSenseDataProvider(SceneCapture) →
/// QuerySceneAnchorAsync（ERROR_LIMIT_REACHED 时重试）→ 房间没扫描过时拉起系统的房间扫描。
/// </summary>
public class RoomWalls : MonoBehaviour
{
    public struct RoomInfo
    {
        public Vector3 FloorCenter;       // 世界坐标，地板高度。是地板多边形顶点的平均值，墙角多的一侧会把它拉过去，不是几何中心
        /// <summary>能包住整个房间（地板轮廓和所有竖直墙的两端）的最小圆的圆心，世界坐标，地板高度。要把东西摆在房间正中、四周留得最匀，用这个。</summary>
        public Vector3 EnclosingCenter;
        /// <summary>上面那个圆的半径（米）：房间里离圆心最远的墙角有多远。</summary>
        public float EnclosingRadius;
        public float FloorY;
        public Vector3 LongestWallAlong;  // 水平方向，世界坐标
        /// <summary>房间在地面上的占地矩形：坐标系原点是 FloorCenter，x 轴沿 LongestWallAlong（米）。</summary>
        public Rect Footprint;
        public IReadOnlyList<BreakableWall> Walls;

        /// <summary>
        /// 房间的根节点，和上面几个量在它的局部坐标里的值。根节点挂在头显的跟踪空间（XROrigin.TrackablesParent）下面，
        /// 这个空间在房间搭好之后还会动（启动后被整体抬高一个相机偏移量、重新定位时平移旋转），墙和铁轨跟着它走，
        /// 而上面那几个"世界坐标"是搭房间那一刻记下的，之后就不准了（2026-11-12：墙外的小镇因此比真实地板低了一截）。
        /// 要摆东西、判断高度时用下面的 Live* 现算。
        /// </summary>
        public Transform Root;
        public Vector3 LocalFloorCenter, LocalEnclosingCenter, LocalAlong;
        public Vector3 LiveFloorCenter => Root != null ? Root.TransformPoint(LocalFloorCenter) : FloorCenter;
        public Vector3 LiveEnclosingCenter => Root != null ? Root.TransformPoint(LocalEnclosingCenter) : EnclosingCenter;
        public Vector3 LiveAlong => Root != null ? Vector3.ProjectOnPlane(Root.TransformDirection(LocalAlong), Vector3.up).normalized : LongestWallAlong;
        public float LiveFloorY => LiveFloorCenter.y;
    }

    // ── 快照数据（JsonUtility）──────────────────────────────────────────────

    [Serializable]
    public class AnchorData
    {
        public string label;
        public string handle;
        public Vector3 position;
        public Quaternion rotation;
        public bool hasBox2D;
        public Vector2 box2DOffset, box2DExtent;
        public bool hasBox3D;
        public Vector3 box3DCenter, box3DExtent;
        public Vector2[] polygon;
    }

    [Serializable]
    public class RoomSnapshot
    {
        public string capturedAt;
        public List<AnchorData> anchors = new();
    }

    [Header("墙")]
    [Tooltip("墙面材质（VoronoiCrackWall）。")]
    public Material crackMaterial;
    [Tooltip("切面材质（碎块脱落后露出的断面）。")]
    public Material insideMaterial;
    [Tooltip("还连在墙上的碎块的切面材质（WallInside 着色器：商店传送门的门洞里不画）。为空时用 insideMaterial。")]
    public Material insideAttachedMaterial;
    [Tooltip("写 stencil 的洞口遮罩材质（StencilHoleMask），竞技场只从洞里露出来。")]
    public Material holeMaskMaterial;
    [Tooltip("墙厚（米），从真实墙面往墙外长。")]
    public float wallThickness = 0.08f;
    [Tooltip("网格边长（米），约等于碎块大小。")]
    public float cellSize = 0.45f;
    [Tooltip("天花板的网格边长（米）。天花板面积大，碎块放大一些控制数量。")]
    public float ceilingCellSize = 0.8f;
    [Tooltip("天花板可破坏，破洞后看到竞技场的天空。")]
    public bool breakableCeiling = true;
    [Tooltip("把扫描整理成闭合、端正的柱体（墙首尾相接、竖直、一样高，地板和天花板水平）。关掉就用扫描原样的墙。")]
    public bool regularizeRoom = true;
    [Tooltip("VirtualWall 和 Wall 的距离小于这个值、且朝向一致时，视为同一面墙，丢掉 VirtualWall。")]
    public float duplicateWallDistance = 0.25f;

    [Header("其他")]
    [Tooltip("拿到真实墙以后要关掉的编辑器原型墙。")]
    public GameObject prototypeWall;
    [Tooltip("房间从没扫描过时，自动拉起系统的房间扫描。")]
    public bool launchRoomCaptureWhenEmpty = true;

    [Header("快照（编辑器）")]
    [Tooltip("从真机拉回来的 room_snapshot.json。编辑器里用 Gizmos 画出来；Play 时用它搭建真实墙。")]
    public TextAsset snapshot;
    [Tooltip("编辑器 Play 时用快照搭建房间（会关掉原型墙）。")]
    public bool buildFromSnapshotInEditor = true;
    public bool drawSnapshotGizmos = true;

    public static event Action<RoomInfo> RoomReady;

    public bool IsReady { get; private set; }
    public RoomInfo Info { get; private set; }
    /// <summary>搭建房间用的锚点数据（真机上是实时查到的，编辑器里是快照）。铁轨生成器读它。</summary>
    public RoomSnapshot Snapshot { get; private set; }

    /// <summary>
    /// 读一份存下来的房间扫描，并整理成闭合、端正的柱体（见 <see cref="RoomRegularizer"/>）。
    /// 编辑器里用到快照的地方（搭墙、画线框、预览小镇位置、生成铁轨）都走这里，和真机上看到的是同一个房间。
    /// </summary>
    public static RoomSnapshot Parse(string json) => RoomRegularizer.Apply(JsonUtility.FromJson<RoomSnapshot>(json), out _);
    /// <summary>锚点坐标系的根节点（挂在 XR Origin 的 TrackablesParent 下）。快照里的坐标都相对它。</summary>
    public Transform Root { get; private set; }

    readonly List<BreakableWall> _walls = new();
    bool _querying, _queryPending;

    async void Start()
    {
        if (Application.isEditor)
        {
            if (snapshot != null && buildFromSnapshotInEditor)
                Build(JsonUtility.FromJson<RoomSnapshot>(snapshot.text));   // Build 里面整理
            else
                Debug.Log("[RoomWalls] 编辑器里没有房间数据，保留原型墙");
            return;
        }
        PXR_Manager.SceneAnchorDataUpdated += OnSceneAnchorDataUpdated;
        var start = await PXR_MixedReality.StartSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
        Debug.Log($"[RoomWalls] StartSenseDataProvider(SceneCapture) = {start}");
        if (start == PxrResult.SUCCESS)
            await Load(launchRoomCaptureWhenEmpty);
        // 启动时头显没戴着、还没定位好，房间数据可能读不到（2026-11-10：用 adb 远程启动后，戴上只看到原型墙，没有铁轨也不刷怪）。
        // 房间没建好就每隔两秒再试一次，直到读到为止；重试时不再弹房间扫描。
        while (!IsReady && this != null)
        {
            await Task.Delay(2000);
            if (this == null || IsReady)
                break;
            if (start != PxrResult.SUCCESS)
            {
                start = await PXR_MixedReality.StartSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
                Debug.Log($"[RoomWalls] retry StartSenseDataProvider(SceneCapture) = {start}");
                if (start != PxrResult.SUCCESS)
                    continue;
            }
            await Load(false);
        }
    }

    // ── 回到游戏时重新对齐 ───────────────────────────────────────────────────
    // 应用退到后台再回来，系统可能重定位或重置 tracking 原点：锚点在 tracking 空间里的位姿变了，
    // 而铁轨、火车、小人都是按启动时的位姿摆在世界坐标里的，于是虚拟场景和真实房间错开。
    // 做法：回来后重新查询锚点，用新旧位姿算出 tracking 空间的偏移（只取水平转角和平移），
    // 把 XR Origin 挪过去抵消它；世界里的东西都不动。Room 根节点挂在 Origin 下面，所以反向补偿一次。

    bool _realigning;

    void OnApplicationPause(bool paused)
    {
        if (!paused && IsReady && !Application.isEditor && !_realigning)
            _ = RealignAfterResume();
    }

    async Task RealignAfterResume()
    {
        _realigning = true;
        try
        {
            // 重定位需要一点时间，所以回来后的几秒里对几次
            foreach (int wait in new[] { 300, 700, 1500, 2500 })
            {
                await Task.Delay(wait);
                if (this == null)
                    return;
                var query = await PXR_MixedReality.QuerySceneAnchorAsync((PxrSemanticLabel[])null);
                if (query.result != PxrResult.SUCCESS || query.anchorHandleList == null)
                {
                    Debug.Log($"[RoomWalls] realign: query = {query.result}");
                    continue;
                }
                var fresh = new Dictionary<string, Pose>();
                foreach (ulong h in query.anchorHandleList)
                    if (PXR_MixedReality.LocateAnchor(h, out var pos, out var rot) == PxrResult.SUCCESS)
                        fresh[h.ToString()] = new Pose(pos, rot);
                Realign(fresh);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[RoomWalls] realign failed: {e.Message}");
        }
        finally
        {
            _realigning = false;
        }
    }

    /// <summary>
    /// 用锚点现在的位姿（tracking 空间，按句柄对应快照里的锚点）重新对齐。返回算出的偏移（米、度），没法对齐时返回 false。
    /// </summary>
    public bool Realign(Dictionary<string, Pose> fresh) => Realign(fresh, out _, out _);

    public bool Realign(Dictionary<string, Pose> fresh, out float shift, out float yaw)
    {
        shift = yaw = 0f;
        var origin = FindFirstObjectByType<XROrigin>();
        if (origin == null || Snapshot == null || Root == null)
            return false;
        // 对应的锚点：旧位置 a、新位置 b；转角取各锚点水平转角的平均
        Vector3 meanA = Vector3.zero, meanB = Vector3.zero;
        float sin = 0f, cos = 0f;
        int n = 0;
        foreach (var a in Snapshot.anchors)
        {
            if (!fresh.TryGetValue(a.handle, out Pose b))
                continue;
            meanA += a.position;
            meanB += b.position;
            Vector3 f = a.rotation * Quaternion.Inverse(b.rotation) * Vector3.forward;
            float angle = Mathf.Atan2(f.x, f.z);
            sin += Mathf.Sin(angle);
            cos += Mathf.Cos(angle);
            n++;
        }
        if (n < 3)
        {
            Debug.Log($"[RoomWalls] realign: 只对上 {n} 个锚点，跳过");
            return false;
        }
        meanA /= n;
        meanB /= n;
        yaw = Mathf.Atan2(sin, cos) * Mathf.Rad2Deg;
        // D 把新的 tracking 坐标变回旧的：a = D · b
        Quaternion dRot = Quaternion.Euler(0f, yaw, 0f);
        Vector3 dPos = meanA - dRot * meanB;
        // 检查：对齐后各锚点还差多少。差得多说明房间被重新扫描过或者数据不对，不动
        float worst = 0f;
        foreach (var a in Snapshot.anchors)
            if (fresh.TryGetValue(a.handle, out Pose b))
                worst = Mathf.Max(worst, Vector3.Distance(a.position, dPos + dRot * b.position));
        if (worst > 0.15f)
        {
            Debug.Log($"[RoomWalls] realign: 对齐后最大误差 {worst:F2} m，跳过");
            return false;
        }
        Matrix4x4 d = Matrix4x4.TRS(dPos, dRot, Vector3.one);
        // Room 根节点在世界里的位置就是"锚点原来在哪"（它从不在世界里移动）。
        // 让 TrackablesParent 的矩阵变成 Room 的世界矩阵 × D：Origin 新矩阵 = 目标 × 现在的逆 × Origin 现在的
        Transform tp = origin.TrackablesParent, ot = origin.transform;
        Matrix4x4 target = Root.localToWorldMatrix * d;
        Matrix4x4 current = tp.localToWorldMatrix;
        Vector3 before = tp.position;
        Matrix4x4 o = target * current.inverse * ot.localToWorldMatrix;
        Vector3 fwd = o.GetColumn(2), up = o.GetColumn(1);
        ot.SetPositionAndRotation(o.GetColumn(3), Quaternion.LookRotation(fwd, up));
        // Room 根节点跟着 Origin 动了，反向补偿，让墙留在原来的世界位置
        Matrix4x4 inv = d.inverse;
        Root.SetLocalPositionAndRotation(inv.GetColumn(3), Quaternion.LookRotation(inv.GetColumn(2), inv.GetColumn(1)));
        shift = Vector3.Distance(before, tp.position);
        Debug.Log($"[RoomWalls] realign: {n} 个锚点，tracking 偏移 {dPos.magnitude:F3} m / {yaw:F1}°，这次挪了 {shift:F3} m，残差 {worst:F3} m");
        return true;
    }

    void OnDestroy()
    {
        if (Application.isEditor)
            return;
        PXR_Manager.SceneAnchorDataUpdated -= OnSceneAnchorDataUpdated;
        PXR_MixedReality.StopSenseDataProvider(PxrSenseDataProviderType.SceneCapture);
    }

    async void OnSceneAnchorDataUpdated()
    {
        // 重建会丢掉玩家已经打出的洞，所以只在房间还没建好之前响应。
        if (!IsReady)
            await Load(false);
    }

    /// <summary>
    /// 玩家在暂停菜单里要求重新扫描房间（用户 2026-11-23）：拉起系统的房间扫描，扫完返回 true。
    /// 调用的人随后重新载入场景，按新的扫描从头搭房间；这里不重建（重建要连铁轨、小镇、寻路一起重来）。
    /// 编辑器里没有系统扫描，直接返回 true，用来走一遍重新载入。
    /// </summary>
    public async Task<bool> Rescan()
    {
        if (Application.isEditor)
            return true;
        var capture = await PXR_MixedReality.StartSceneCaptureAsync();
        Debug.Log($"[RoomWalls] 重新扫描 StartSceneCaptureAsync = {capture}");
        return capture == PxrResult.SUCCESS;
    }

    // PICO 不接受重叠的场景查询（ERROR_LIMIT_REACHED），而 SceneAnchorDataUpdated 启动时会触发好几次，所以排队一个个来。
    async Task Load(bool allowRoomCapture)
    {
        if (_querying)
        {
            _queryPending = true;
            return;
        }
        _querying = true;
        try
        {
            do
            {
                _queryPending = false;
                await QueryAndBuild(allowRoomCapture);
                allowRoomCapture = false;
            } while (_queryPending && !IsReady);
        }
        finally
        {
            _querying = false;
        }
    }

    async Task QueryAndBuild(bool allowRoomCapture)
    {
        (PxrResult result, List<ulong> anchorHandleList) query = default;
        for (int attempt = 0; attempt < 5; attempt++)
        {
            query = await PXR_MixedReality.QuerySceneAnchorAsync((PxrSemanticLabel[])null);
            if (query.result != PxrResult.ERROR_LIMIT_REACHED)
                break;
            await Task.Delay(500);
        }
        Debug.Log($"[RoomWalls] QuerySceneAnchorAsync = {query.result}, anchors = {query.anchorHandleList?.Count ?? 0}");
        if (query.result != PxrResult.SUCCESS || IsReady)
            return;

        if (query.anchorHandleList.Count == 0)
        {
            if (allowRoomCapture)
            {
                var capture = await PXR_MixedReality.StartSceneCaptureAsync();
                Debug.Log($"[RoomWalls] StartSceneCaptureAsync = {capture}");
                if (capture == PxrResult.SUCCESS)
                    await QueryAndBuild(false);
            }
            return;
        }

        var snap = Capture(query.anchorHandleList);
        try
        {
            var path = Path.Combine(Application.persistentDataPath, "room_snapshot.json");
            File.WriteAllText(path, JsonUtility.ToJson(snap, true));
            Debug.Log($"[RoomWalls] 房间快照已保存：{path}（{snap.anchors.Count} 个锚点）");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[RoomWalls] 房间快照保存失败：{e.Message}");
        }
        Build(snap);
    }

    /// <summary>把锚点的标签、位姿和几何读成快照。</summary>
    static RoomSnapshot Capture(List<ulong> handles)
    {
        var snap = new RoomSnapshot { capturedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") };
        foreach (var handle in handles)
        {
            PXR_MixedReality.GetSceneSemanticLabel(handle, out var label);
            PXR_MixedReality.LocateAnchor(handle, out var pos, out var rot);
            var a = new AnchorData { label = label.ToString(), handle = handle.ToString(), position = pos, rotation = rot };
            if (PXR_MixedReality.GetSceneBox2DData(handle, out var offset2, out var extent2) == PxrResult.SUCCESS)
            {
                a.hasBox2D = true; a.box2DOffset = offset2; a.box2DExtent = extent2;
            }
            if (PXR_MixedReality.GetSceneBox3DData(handle, out var center3, out _, out var extent3) == PxrResult.SUCCESS)
            {
                a.hasBox3D = true; a.box3DCenter = center3; a.box3DExtent = extent3;
            }
            if (PXR_MixedReality.GetScenePolygonData(handle, out var verts) == PxrResult.SUCCESS)
                a.polygon = verts;
            snap.anchors.Add(a);
        }
        return snap;
    }

    // ── 房间解析（搭建和 Gizmos 共用）────────────────────────────────────────

    public enum SurfaceKind { Wall, VirtualWall, DuplicateVirtualWall, Ceiling, Floor, Ignored }

    public struct Surface
    {
        public AnchorData anchor;
        public Matrix4x4 local;        // 锚点 → Room 根节点
        public SurfaceKind kind;
        public Vector2 offset, extent; // 墙面矩形（锚点 x-y 平面）
    }

    /// <summary>把快照分类成墙、天花板、地板和忽略的锚点，并标出重复的 VirtualWall。</summary>
    public List<Surface> Classify(RoomSnapshot snap)
    {
        var result = new List<Surface>();
        foreach (var a in snap.anchors)
        {
            var s = new Surface { anchor = a, local = Matrix4x4.TRS(a.position, a.rotation, Vector3.one), kind = SurfaceKind.Ignored };
            bool hasPoly = a.polygon != null && a.polygon.Length >= 3;
            if ((a.label == "Wall" || a.label == "VirtualWall") && a.hasBox2D)
            {
                s.kind = a.label == "Wall" ? SurfaceKind.Wall : SurfaceKind.VirtualWall;
                s.offset = a.box2DOffset; s.extent = a.box2DExtent;
            }
            else if (a.label == "Ceiling" && hasPoly && breakableCeiling)
            {
                s.kind = SurfaceKind.Ceiling;
                var min = new Vector2(a.polygon.Min(v => v.x), a.polygon.Min(v => v.y));
                var max = new Vector2(a.polygon.Max(v => v.x), a.polygon.Max(v => v.y));
                s.offset = (min + max) * 0.5f; s.extent = max - min;
            }
            else if (a.label == "Floor" && hasPoly)
            {
                s.kind = SurfaceKind.Floor;
            }
            result.Add(s);
        }

        // VirtualWall 和某面 Wall 共面、且中心落在它范围内 → 重复。
        var real = result.Where(x => x.kind == SurfaceKind.Wall).ToList();
        for (int i = 0; i < result.Count; i++)
        {
            var v = result[i];
            if (v.kind != SurfaceKind.VirtualWall)
                continue;
            Vector3 vCenter = v.local.MultiplyPoint3x4(v.offset);
            Vector3 vNormal = v.local.MultiplyVector(Vector3.forward);
            bool duplicate = real.Any(w =>
            {
                if (Mathf.Abs(Vector3.Dot(vNormal, w.local.MultiplyVector(Vector3.forward))) < 0.95f)
                    return false;
                Vector3 p = w.local.inverse.MultiplyPoint3x4(vCenter);
                return Mathf.Abs(p.z) < duplicateWallDistance &&
                       Mathf.Abs(p.x - w.offset.x) <= w.extent.x * 0.5f + duplicateWallDistance &&
                       Mathf.Abs(p.y - w.offset.y) <= w.extent.y * 0.5f + duplicateWallDistance;
            });
            if (duplicate)
            {
                v.kind = SurfaceKind.DuplicateVirtualWall;
                result[i] = v;
            }
        }
        return result;
    }

    /// <summary>
    /// 包住所有点的最小圆（近似）：从 start 出发，每一步朝当前最远的点挪一小段，步长越来越小，最后停在最小圆的圆心附近。
    /// 2000 步之后离真正的圆心在毫米量级。没有点时返回 start、半径 0。
    /// </summary>
    static Vector2 EnclosingCircle(List<Vector2> points, Vector2 start, out float radius)
    {
        radius = 0f;
        if (points.Count == 0)
            return start;
        Vector2 c = start;
        for (int i = 1; i <= 2000; i++)
        {
            Vector2 far = points[0];
            float best = -1f;
            foreach (var p in points)
            {
                float d = (p - c).sqrMagnitude;
                if (d > best) { best = d; far = p; }
            }
            c += (far - c) / (i + 1);
        }
        foreach (var p in points)
            radius = Mathf.Max(radius, (p - c).magnitude);
        return c;
    }

    /// <summary>
    /// 不进运行模式，直接从快照算出运行时小镇会摆在哪：房间的最小外接圆圆心（世界坐标，地板高度）和最长墙的方向。
    /// 编辑器里预览用（ArenaPortal.AlignToSnapshot）。算法和 Build 里的一样；没有快照或者快照里没有墙返回 false。
    /// </summary>
    public bool TryPreviewPlacement(out Vector3 center, out Vector3 along, out float radius)
    {
        center = Vector3.zero; along = Vector3.forward; radius = 0f;
        if (snapshot == null)
            return false;
        var snap = Parse(snapshot.text);
        var origin = FindFirstObjectByType<XROrigin>();
        Matrix4x4 root = origin != null && origin.TrackablesParent != null
            ? origin.TrackablesParent.localToWorldMatrix
            : origin != null ? origin.transform.localToWorldMatrix : Matrix4x4.identity;
        var surfaces = Classify(snap);
        Vector3 floorCenter = root.MultiplyPoint3x4(FloorCenterOf(surfaces, out _));
        var outline = new List<Vector2>();
        var floorSurface = surfaces.FirstOrDefault(s => s.kind == SurfaceKind.Floor);
        if (floorSurface.anchor != null)
            foreach (var v in floorSurface.anchor.polygon)
            {
                var w = root.MultiplyPoint3x4(floorSurface.local.MultiplyPoint3x4(v));
                outline.Add(new Vector2(w.x, w.z));
            }
        float longest = -1f;
        foreach (var s in surfaces)
        {
            if (s.kind != SurfaceKind.Wall && s.kind != SurfaceKind.VirtualWall)
                continue;
            var m = root * Matrix4x4.TRS(s.anchor.position, s.anchor.rotation, Vector3.one);
            foreach (float sx in new[] { -0.5f, 0.5f })
            {
                var w = m.MultiplyPoint3x4(new Vector3(s.offset.x + sx * s.extent.x, s.offset.y, 0f));
                outline.Add(new Vector2(w.x, w.z));
            }
            if (s.extent.x > longest)
            {
                longest = s.extent.x;
                along = Vector3.ProjectOnPlane(m.MultiplyVector(Vector3.right), Vector3.up).normalized;
            }
        }
        if (longest < 0f)
            return false;
        Vector2 c = EnclosingCircle(outline, new Vector2(floorCenter.x, floorCenter.z), out radius);
        center = new Vector3(c.x, floorCenter.y, c.y);
        return true;
    }

    static Vector3 FloorCenterOf(List<Surface> surfaces, out bool hasFloor)
    {
        var floor = surfaces.FirstOrDefault(s => s.kind == SurfaceKind.Floor);
        hasFloor = floor.anchor != null;
        if (hasFloor)
        {
            var c = floor.anchor.polygon.Aggregate(Vector2.zero, (a, v) => a + v) / floor.anchor.polygon.Length;
            return floor.local.MultiplyPoint3x4(c);
        }
        var walls = surfaces.Where(s => s.kind == SurfaceKind.Wall || s.kind == SurfaceKind.VirtualWall).ToList();
        var center = walls.Count > 0 ? walls.Aggregate(Vector3.zero, (a, w) => a + w.local.MultiplyPoint3x4(w.offset)) / walls.Count : Vector3.zero;
        center.y = 0f;
        return center;
    }

    /// <summary>
    /// 把每面墙的洞口遮罩在墙角处加宽，让相邻的遮罩叠上（见 <see cref="BreakableWall.ExtendHoleMask"/>）。
    /// 侧墙：左右两端各看一下，加宽出去的那一块如果落在房间里面（L 形房间往里凸的墙角），那一端就不加；上沿总是加（和天花板的遮罩叠上），
    /// 下沿不加（下面是真实地板，加了会在墙根露出一条）。天花板四边都加。
    /// </summary>
    void ExtendHoleMasks(Transform root, Surface floorSurface)
    {
        float extra = wallThickness * 1.5f + 0.02f;
        var poly = new List<Vector2>();
        if (floorSurface.anchor != null && floorSurface.anchor.polygon != null)
            foreach (var v in floorSurface.anchor.polygon)
            {
                Vector3 p = floorSurface.local.MultiplyPoint3x4(v);
                poly.Add(new Vector2(p.x, p.z));
            }
        bool InsideRoom(Vector3 world)
        {
            if (poly.Count < 3)
                return false;
            Vector3 l = root.InverseTransformPoint(world);
            bool inside = false;
            for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                if ((poly[i].y > l.z) != (poly[j].y > l.z) &&
                    l.x < (poly[j].x - poly[i].x) * (l.z - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            return inside;
        }
        foreach (var w in _walls)
        {
            if (w == null)
                continue;
            if (w.Horizontal)
            {
                w.ExtendHoleMask(extra, extra, extra, extra);
                continue;
            }
            var b = w.LocalBounds;
            float midY = b.center.y, z = b.max.z;
            bool minIn = InsideRoom(w.transform.TransformPoint(new Vector3(b.min.x - extra * 0.6f, midY, z)));
            bool maxIn = InsideRoom(w.transform.TransformPoint(new Vector3(b.max.x + extra * 0.6f, midY, z)));
            w.ExtendHoleMask(minIn ? 0f : extra, maxIn ? 0f : extra, 0f, extra);
        }
    }

    // ── 搭建 ────────────────────────────────────────────────────────────────

    void Build(RoomSnapshot snap)
    {
        float t0 = Time.realtimeSinceStartup;
        var origin = FindFirstObjectByType<XROrigin>();
        var root = new GameObject("Room").transform;
        if (origin != null)
            root.SetParent(origin.TrackablesParent, false);
        Root = root;
        // 先把扫描整理成闭合、端正的柱体，后面搭墙、铁轨、小镇用的都是整理过的这一份
        if (regularizeRoom)
        {
            snap = RoomRegularizer.Apply(snap, out string report);
            Debug.Log("[RoomWalls] " + report);
        }
        Snapshot = snap;

        var surfaces = Classify(snap);
        Transform AnchorObject(Surface s)
        {
            var t = new GameObject($"{s.anchor.label}_{s.anchor.handle}").transform;
            t.SetParent(root, false);
            t.SetLocalPositionAndRotation(s.anchor.position, s.anchor.rotation);
            return t;
        }

        // 房间中心（Room 根节点坐标）→ 世界坐标。
        Vector3 floorCenter = root.TransformPoint(FloorCenterOf(surfaces, out bool hasFloor));
        float floorY = hasFloor ? floorCenter.y : 0f;
        Vector3 roomPoint = floorCenter + Vector3.up;

        var built = new List<(Surface s, Transform anchor)>();
        foreach (var s in surfaces)
        {
            switch (s.kind)
            {
                case SurfaceKind.Wall:
                case SurfaceKind.VirtualWall:
                case SurfaceKind.Ceiling:
                    var anchor = AnchorObject(s);
                    _walls.Add(CreateWall(anchor, s, roomPoint, s.kind == SurfaceKind.Ceiling ? ceilingCellSize : cellSize));
                    built.Add((s, anchor));
                    break;
                case SurfaceKind.Floor:
                    AddFloorCollider(AnchorObject(s), s.anchor.polygon);
                    break;
            }
        }

        if (_walls.Count > 0 && prototypeWall != null)
            prototypeWall.SetActive(false);

        var vertical = built.Where(b => b.s.kind != SurfaceKind.Ceiling).ToList();
        var longest = vertical.OrderByDescending(b => b.s.extent.x).FirstOrDefault();
        var along = longest.anchor != null ? Vector3.ProjectOnPlane(longest.anchor.right, Vector3.up).normalized : Vector3.right;

        // 占地矩形：所有竖直墙两端在"沿最长墙"坐标系里的范围。
        var inv = Quaternion.Inverse(Quaternion.LookRotation(along, Vector3.up));
        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        foreach (var (s, anchor) in vertical)
        {
            foreach (float sx in new[] { -0.5f, 0.5f })
            {
                var world = anchor.TransformPoint(new Vector3(s.offset.x + sx * s.extent.x, s.offset.y, 0f));
                var local = inv * (world - floorCenter);
                minX = Mathf.Min(minX, local.x); maxX = Mathf.Max(maxX, local.x);
                minZ = Mathf.Min(minZ, local.z); maxZ = Mathf.Max(maxZ, local.z);
            }
        }
        var footprint = vertical.Count > 0 ? Rect.MinMaxRect(minX, minZ, maxX, maxZ) : new Rect(-2f, -2f, 4f, 4f);

        // 房间的轮廓点：地板多边形的顶点，加上每面竖直墙的两端
        var outline = new List<Vector2>();
        var floorSurface = surfaces.FirstOrDefault(s => s.kind == SurfaceKind.Floor);
        if (floorSurface.anchor != null)
            foreach (var v in floorSurface.anchor.polygon)
            {
                var w = root.TransformPoint(floorSurface.local.MultiplyPoint3x4(v));
                outline.Add(new Vector2(w.x, w.z));
            }
        foreach (var (s, anchor) in vertical)
            foreach (float sx in new[] { -0.5f, 0.5f })
            {
                var w = anchor.TransformPoint(new Vector3(s.offset.x + sx * s.extent.x, s.offset.y, 0f));
                outline.Add(new Vector2(w.x, w.z));
            }
        Vector2 circle = EnclosingCircle(outline, new Vector2(floorCenter.x, floorCenter.z), out float circleRadius);
        var enclosingCenter = new Vector3(circle.x, floorCenter.y, circle.y);

        ExtendHoleMasks(root, floorSurface);

        Info = new RoomInfo
        {
            FloorCenter = floorCenter, EnclosingCenter = enclosingCenter, EnclosingRadius = circleRadius,
            FloorY = floorY, LongestWallAlong = along, Footprint = footprint, Walls = _walls,
            Root = root,
            LocalFloorCenter = root.InverseTransformPoint(floorCenter),
            LocalEnclosingCenter = root.InverseTransformPoint(enclosingCenter),
            LocalAlong = root.InverseTransformDirection(along),
        };
        Debug.Log($"[RoomWalls] 最小外接圆：圆心离顶点平均的中心 {Vector3.Distance(enclosingCenter, floorCenter):F2} m，半径 {circleRadius:F2} m");
        IsReady = true;
        string Count(SurfaceKind k) => surfaces.Count(s => s.kind == k).ToString();
        string ignored = string.Join(", ", surfaces.Where(s => s.kind == SurfaceKind.Ignored).GroupBy(s => s.anchor.label).Select(g => $"{g.Key}x{g.Count()}"));
        Debug.Log($"[RoomWalls] 房间就绪：Wall {Count(SurfaceKind.Wall)}，VirtualWall {Count(SurfaceKind.VirtualWall)}" +
                  $"（丢掉重复 {Count(SurfaceKind.DuplicateVirtualWall)}），天花板 {Count(SurfaceKind.Ceiling)}，地板 {Count(SurfaceKind.Floor)}，" +
                  $"碎块共 {_walls.Sum(w => w.PieceCount)} 块，中心 {floorCenter:F2}，占地 {footprint.width:F1}x{footprint.height:F1}m，" +
                  $"忽略 [{ignored}]，用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
        RoomReady?.Invoke(Info);
    }

    BreakableWall CreateWall(Transform anchor, Surface s, Vector3 roomPoint, float cell)
    {
        // BreakableWall 的正面朝局部 -z、墙厚沿 +z。锚点的 z 轴是墙面法线，但不一定朝房间：
        // 房间在锚点 +z 一侧时把墙绕 y 转 180°（局部 x 随之反向）。
        bool roomOnPlusZ = anchor.InverseTransformPoint(roomPoint).z > 0f;
        var go = new GameObject($"BreakableWall_{s.kind}");
        go.transform.SetParent(anchor, false);
        go.transform.localRotation = roomOnPlusZ ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;

        var center = new Vector3(roomOnPlusZ ? -s.offset.x : s.offset.x, s.offset.y, wallThickness * 0.5f);
        var bounds = new Bounds(center, new Vector3(s.extent.x, s.extent.y, wallThickness));

        var wall = go.AddComponent<BreakableWall>();
        wall.crackMaterial = crackMaterial;
        wall.insideMaterial = insideMaterial;
        wall.insideAttachedMaterial = insideAttachedMaterial;
        wall.holeMaskMaterial = holeMaskMaterial;
        wall.overlayOnRealSurface = true;
        wall.cellSize = cell;
        // 限制在 24 位：种子以 float 传进 shader，超过 2^24 会被舍入，shader 的图案就和切块对不上。
        wall.patternSeed = s.anchor.handle.GetHashCode() & 0x00FFFFFF; // 每面墙图案不同，同一面墙每次相同
        wall.Build(bounds);
        return wall;
    }

    void AddFloorCollider(Transform anchor, Vector2[] verts)
    {
        var min = new Vector2(verts.Min(v => v.x), verts.Min(v => v.y));
        var max = new Vector2(verts.Max(v => v.x), verts.Max(v => v.y));
        var go = new GameObject("FloorCollider");
        go.transform.SetParent(anchor, false);
        if (SpellLayers.RoomFloor >= 0)
            go.layer = SpellLayers.RoomFloor; // 只给掉落的碎块落地用，法术不碰它
        var box = go.AddComponent<BoxCollider>();
        // 多边形在锚点的 x-y 平面。碰撞体整个放在地板平面下面，顶面正好是地板：
        // 以前厚度对称地放在平面两侧，顶面比地板高 10 厘米，金币和碎块都悬在离地 10 厘米的地方。
        // 锚点的 z 轴朝上还是朝下看它现在的朝向。碎块用 ContinuousDynamic 碰撞检测，0.2m 厚足够接住。
        float down = Vector3.Dot(anchor.forward, Vector3.up) >= 0f ? -0.1f : 0.1f;
        box.center = new Vector3((min.x + max.x) * 0.5f, (min.y + max.y) * 0.5f, down);
        box.size = new Vector3(max.x - min.x + 2f, max.y - min.y + 2f, 0.2f);
    }

    // ── 编辑器可视化 ─────────────────────────────────────────────────────────

#if UNITY_EDITOR
    RoomSnapshot _gizmoSnapshot;
    TextAsset _gizmoSource;

    void OnDrawGizmos()
    {
        if (!drawSnapshotGizmos || snapshot == null || (Application.isPlaying && IsReady))
            return;
        if (_gizmoSource != snapshot)
        {
            _gizmoSnapshot = Parse(snapshot.text);
            _gizmoSource = snapshot;
        }
        var origin = FindFirstObjectByType<XROrigin>();
        Matrix4x4 rootMatrix = origin != null && origin.TrackablesParent != null
            ? origin.TrackablesParent.localToWorldMatrix
            : origin != null ? origin.transform.localToWorldMatrix : Matrix4x4.identity;

        foreach (var s in Classify(_gizmoSnapshot))
        {
            var m = rootMatrix * s.local;
            Color c = s.kind switch
            {
                SurfaceKind.Wall => new Color(0.2f, 1f, 0.3f),
                SurfaceKind.VirtualWall => new Color(1f, 0.85f, 0.2f),
                SurfaceKind.DuplicateVirtualWall => new Color(1f, 0.25f, 0.25f),
                SurfaceKind.Ceiling => new Color(0.3f, 0.6f, 1f),
                SurfaceKind.Floor => new Color(0.7f, 0.7f, 0.7f),
                _ => new Color(1f, 1f, 1f, 0.5f),
            };
            Gizmos.color = c;
            Gizmos.matrix = m;
            var a = s.anchor;
            if (s.kind is SurfaceKind.Wall or SurfaceKind.VirtualWall or SurfaceKind.DuplicateVirtualWall or SurfaceKind.Ceiling)
            {
                Gizmos.DrawWireCube(s.offset, new Vector3(s.extent.x, s.extent.y, 0f));
                Gizmos.color = new Color(c.r, c.g, c.b, 0.12f);
                Gizmos.DrawCube((Vector3)s.offset + Vector3.forward * wallThickness * 0.5f, new Vector3(s.extent.x, s.extent.y, wallThickness));
                Gizmos.color = c;
                Gizmos.DrawLine(s.offset, (Vector3)s.offset + Vector3.forward * 0.3f); // 锚点 +z（墙面法线）
            }
            if (a.polygon != null && a.polygon.Length >= 2)
                for (int i = 0; i < a.polygon.Length; i++)
                    Gizmos.DrawLine(a.polygon[i], a.polygon[(i + 1) % a.polygon.Length]);
            if (a.hasBox3D)
                Gizmos.DrawWireCube(a.box3DCenter, a.box3DExtent);
            if (s.kind == SurfaceKind.Ignored && a.hasBox2D)
                Gizmos.DrawWireCube(a.box2DOffset, new Vector3(a.box2DExtent.x, a.box2DExtent.y, 0f));

            Vector3 labelPos = a.hasBox3D ? a.box3DCenter : (Vector3)(a.hasBox2D ? a.box2DOffset : Vector2.zero);
            UnityEditor.Handles.color = c;
            UnityEditor.Handles.Label(m.MultiplyPoint3x4(labelPos), s.kind == SurfaceKind.Ignored ? a.label : $"{s.kind} {s.extent.x:F1}x{s.extent.y:F1}");
        }
        Gizmos.matrix = Matrix4x4.identity;
    }
#endif
}
