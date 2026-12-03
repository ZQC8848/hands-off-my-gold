using UnityEngine;

/// <summary>
/// 把 DemoXRHands 的竞技场（NewLevel）和天空球摆在真实房间周围，只从墙和天花板的洞里露出来。
/// 竞技场原点（DemoXRHands 里玩家站的位置）对准房间的最小外接圆圆心，原点周围约 14 m 半径是空地，房间放在里面。
///
/// 竞技场在 Arena 层上，URP 渲染器的常规绘制排除了这一层，再由两个 Render Objects（ArenaOpaque、
/// ArenaTransparent）只在 stencil = 1 的地方画它。BreakableWall 背面的洞口遮罩写 stencil，完好碎块写深度挡住它，
/// 所以竞技场只出现在洞里。第一次打出洞之前竞技场保持未激活（没有 draw call，也没有碰撞体）。
///
/// 改写自 2026-10-27 的 ArenaPortal（当时洞口用 stencil 遮罩直接挖洞，现在改成碎块深度遮挡）。
/// </summary>
public class ArenaPortal : MonoBehaviour
{
    public GameObject arenaRoot;
    public string arenaLayer = "Arena";
    [Tooltip("竞技场坐标里要对准真实房间地板中心的点。")]
    public Vector3 arenaCenter = Vector3.zero;

    [Tooltip("竞技场里落在房间占地范围内（外扩这么多米）、且高出地板的物体会被隐藏，否则它们会挡在真实墙前面。")]
    public float roomMargin = 0.3f;

    [Tooltip("这些节点下面的渲染器不参与\"房间范围内隐藏\"。合并过的网格包围盒很大，会盖到房间上，但里面的东西其实都在房间外。")]
    public Transform[] neverHide;

    [Tooltip("小镇烘焙时假设玩家的眼睛离房间中心不超过这么远（米，DesertTownBuilder.ViewRadius），更远的地方可能看到被删掉的面。房间比这大就报警告。")]
    public float bakedViewRadius = 8.5f;

    int _layer;
    bool _placed;
    RoomWalls.RoomInfo _room;

    void Awake()
    {
        _layer = LayerMask.NameToLayer(arenaLayer);
        if (_layer < 0)
            Debug.LogError($"[ArenaPortal] 缺少 '{arenaLayer}' 层");
        arenaRoot.SetActive(false);
        RoomWalls.RoomReady += OnRoomReady;
        BreakableWall.FirstBreach += OnFirstBreach;
    }

    void OnDestroy()
    {
        RoomWalls.RoomReady -= OnRoomReady;
        BreakableWall.FirstBreach -= OnFirstBreach;
    }

    void OnRoomReady(RoomWalls.RoomInfo room)
    {
        _placed = true;
        _room = room;
        Place();
        var yaw = arenaRoot.transform.rotation;
        if (room.EnclosingRadius > bakedViewRadius)
            Debug.LogWarning($"[ArenaPortal] 房间半径 {room.EnclosingRadius:F2} m 超过了小镇烘焙时假设的 {bakedViewRadius:F1} m，靠墙角的洞里可能看到房子缺面。调大 DesertTownBuilder.ViewRadius 重新搭建");
        Debug.Log($"[ArenaPortal] 竞技场放在 {arenaRoot.transform.position:F2}，朝向 {yaw.eulerAngles.y:F0}°");
    }

    /// <summary>
    /// 编辑器里预览用：把竞技场摆到运行时会在的位置（按 RoomWalls 的快照算）。不进运行模式时，场景里画的房间线框是快照的位置，
    /// 而竞技场还在它存在场景里的位置，两者对不上是正常的；执行这个之后场景视图里看到的就和运行时一样。
    /// 运行时 OnRoomReady 还是会按真实房间重新摆。
    /// </summary>
    [ContextMenu("对准快照房间（编辑器预览）")]
    public bool AlignToSnapshot()
    {
        var walls = FindFirstObjectByType<RoomWalls>();
        if (walls == null || arenaRoot == null || !walls.TryPreviewPlacement(out var center, out var along, out float radius))
            return false;
        var yaw = Quaternion.LookRotation(along, Vector3.up);
        arenaRoot.transform.SetPositionAndRotation(center - yaw * arenaCenter, yaw);
        Debug.Log($"[ArenaPortal] 预览：竞技场对准快照房间，放在 {arenaRoot.transform.position:F2}，朝向 {yaw.eulerAngles.y:F0}°，房间半径 {radius:F2} m");
        return true;
    }

    Vector3 _placedCenter;
    Vector3 _placedAlong;

    /// <summary>
    /// 把竞技场摆到房间现在的位置：按房间最长的墙对齐（每次启动朝向都一样），对准能包住整个房间的最小圆的圆心
    /// （小镇是圆的，这样四周离墙最匀），高度对准房间地板。
    /// 位置每次都从房间根节点现算：根节点挂在头显的跟踪空间下面，房间搭好之后还会被整体抬高或挪动，
    /// 只在房间就绪那一刻摆一次的话，小镇的地面会和真实地板差出一截。
    /// </summary>
    void Place()
    {
        Vector3 center = _room.LiveEnclosingCenter, along = _room.LiveAlong;
        if (along.sqrMagnitude < 1e-6f)
            return;
        var yaw = Quaternion.LookRotation(along, Vector3.up);
        arenaRoot.transform.SetPositionAndRotation(center - yaw * arenaCenter, yaw);
        _placedCenter = center;
        _placedAlong = along;
    }

    void LateUpdate()
    {
        // 房间挪了（哪怕只有几毫米的高度变化）就跟着重新摆
        if (!_placed || _room.Root == null)
            return;
        if ((_room.LiveEnclosingCenter - _placedCenter).sqrMagnitude > 1e-6f || Vector3.Angle(_room.LiveAlong, _placedAlong) > 0.05f)
        {
            Place();
            Debug.Log($"[ArenaPortal] 房间位置变了，竞技场跟着挪到 {arenaRoot.transform.position:F2}（地板高度 {_room.LiveFloorY:F2}）");
        }
    }

    bool Kept(Transform x)
    {
        if (neverHide != null)
            foreach (var k in neverHide)
                if (k != null && x.IsChildOf(k)) return true;
        return false;
    }

    void Start()
    {
        // 小镇网格的碰撞数据提前算好（这时候画面还是黑的），第一次破洞加碰撞体时就不卡
        if (neverHide == null)
            return;
        foreach (var k in neverHide)
            if (k != null)
                foreach (var mf in k.GetComponentsInChildren<MeshFilter>(true))
                    if (mf.sharedMesh != null)
                        Physics.BakeMesh(mf.sharedMesh.GetInstanceID(), false);
    }

    /// <summary>
    /// 小镇的碰撞：房子、树、石头按网格碰撞（Arena 层，只有法杖的瞄准射线会碰它）；
    /// 地面是一大块和地板同层的盒子，顶面在镇上的地面高度，金币、碎块、被扔出去的小人掉在墙外时落在上面。
    /// </summary>
    int BuildTownColliders()
    {
        int n = 0;
        if (neverHide != null)
            foreach (var k in neverHide)
                if (k != null)
                    foreach (var mf in k.GetComponentsInChildren<MeshFilter>(true))
                        if (mf.sharedMesh != null && mf.GetComponent<Collider>() == null)
                        {
                            mf.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                            n++;
                        }
        if (arenaRoot.transform.Find("OutsideFloor") == null)
        {
            Transform ground = null;
            foreach (var t in arenaRoot.GetComponentsInChildren<Transform>(true))
                if (t.name == "Ground") { ground = t; break; }
            var go = new GameObject("OutsideFloor");
            go.transform.SetParent(arenaRoot.transform, false);
            float y = ground != null ? arenaRoot.transform.InverseTransformPoint(ground.position).y : 0f;
            go.transform.localPosition = new Vector3(0f, y - 0.1f, 0f);
            if (SpellLayers.RoomFloor >= 0)
                go.layer = SpellLayers.RoomFloor;
            go.AddComponent<BoxCollider>().size = new Vector3(400f, 0.2f, 400f);
            n++;
        }
        return n;
    }

    /// <summary>还没破过洞也把竞技场放出来（进商店时要看到整个小镇）。</summary>
    public void EnsureActive()
    {
        if (!arenaRoot.activeSelf)
            OnFirstBreach(null);
    }

    void OnFirstBreach(BreakableWall wall)
    {
        if (wall != null)
            Sfx.Play2D("town_reveal");
        if (!_placed && !Application.isEditor)
            Debug.LogWarning("[ArenaPortal] 房间还没就绪就破洞了，竞技场保持场景里的位置");
        float t0 = Time.realtimeSinceStartup;
        arenaRoot.SetActive(true);
        // Photon 的 LayerSetter 之类的组件会在 Awake（激活时）改层，所以激活后再统一设一次。
        if (_layer >= 0)
            SetLayerRecursively(arenaRoot.transform, _layer);
        if (_placed)
        {
            Place();
            HideInsideRoom();
        }
        // 竞技场里别的东西只用来看，碰撞体关掉；小镇（neverHide 下面的）留着碰撞：法杖的法球打在房子和地上，金币掉在镇上的地面上。
        int disabled = 0;
        foreach (var c in arenaRoot.GetComponentsInChildren<Collider>())
            if (c.enabled && !Kept(c.transform)) { c.enabled = false; disabled++; }
        int added = BuildTownColliders();
        Debug.Log($"[ArenaPortal] 关闭竞技场碰撞体 {disabled} 个，小镇加碰撞体 {added} 个");
        Debug.Log($"[ArenaPortal] {(wall != null ? wall.name : "商店")} 第一次破洞，激活竞技场，用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
    }

    /// <summary>
    /// 竞技场只用 stencil 限定在墙的屏幕范围内，比墙更靠近相机的竞技场物体（落在真实房间里的柱子、墙）
    /// 照样会画出来，挡在真实墙前面。所以把占地落在房间内、又高出地板的渲染器关掉；地面这类低于地板的保留。
    /// </summary>
    void HideInsideRoom()
    {
        var inv = Quaternion.Inverse(Quaternion.LookRotation(_room.LiveAlong, Vector3.up));
        float floorY = _room.LiveFloorY;
        Vector3 floorCenter = _room.LiveFloorCenter;
        var rect = _room.Footprint;
        rect.xMin -= roomMargin; rect.yMin -= roomMargin; rect.xMax += roomMargin; rect.yMax += roomMargin;
        int hiddenRenderers = 0;

        bool Inside(Bounds b)
        {
            if (b.min.y <= floorY + 0.05f)
                return false; // 地面
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                var corner = new Vector3(i % 2 == 0 ? b.min.x : b.max.x, 0f, i < 2 ? b.min.z : b.max.z);
                var local = inv * (corner - floorCenter);
                minX = Mathf.Min(minX, local.x); maxX = Mathf.Max(maxX, local.x);
                minZ = Mathf.Min(minZ, local.z); maxZ = Mathf.Max(maxZ, local.z);
            }
            return Rect.MinMaxRect(minX, minZ, maxX, maxZ).Overlaps(rect);
        }

        foreach (var r in arenaRoot.GetComponentsInChildren<Renderer>())
            if (r.gameObject.name != "SkyDome" && !Kept(r.transform) && Inside(r.bounds)) { r.enabled = false; hiddenRenderers++; }
        Debug.Log($"[ArenaPortal] 隐藏房间范围内的竞技场物体：渲染器 {hiddenRenderers}");
    }

    static void SetLayerRecursively(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform child in t)
            SetLayerRecursively(child, layer);
    }
}
