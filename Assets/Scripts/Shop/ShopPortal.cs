using UnityEngine;

/// <summary>
/// 商店的传送门：火车到终点后，房间里立起一个门框。玩家用自己的身体走过去，头穿过门洞的那一刻进商店
/// （<see cref="NightMarket"/>），在里面再穿回来就出来，然后下一局开始。
///
/// 这一版是最小的接法（用户 2026-11-12）：还没有一局五关、结算钟和钱包，
/// 到终点 → 出现传送门 → 进去逛 → 出来 → 重新开局。一直不进去的话过 skipSeconds 秒自己重新开局。
///
/// 门洞是透的（用户 2026-11-12）：在房间里隔着门洞直接看到夜市，在夜市里隔着门洞看到真实房间。
/// 不用第二个相机，用模板缓冲：门洞是一张只写模板的四边形（和墙洞的遮罩同一个着色器，晚一拍画，盖在墙洞遮罩上面）。
///   在房间里：门洞写 3 —— 小镇（模板 ≥ 1 就画）和夜市的东西（ShopDoor 层，模板 = 3 才画）在门洞里画出来，
///             墙的着色器在模板 = 3 的地方不画，所以门后面的墙不会挡住。
///   在夜市里：门洞写 0 —— 小镇和夜市的东西（ShopInside 层，模板 = 1 才画）在门洞里都不画，透出真实房间。
/// 天只在玩家进了门之后才变成夜晚（用户 2026-11-11）：在房间里时墙洞外的小镇还是白天。同一帧里画不出两个时间的小镇，
/// 所以门洞里的夜色是假的：门洞上盖一张深蓝的相乘四边形（DoorNightTint），把门洞里的白天小镇和摊位压成夜色。
///
/// 门的位置：一块离墙、家具、铁轨都够远的空地，尽量在玩家附近但不贴脸；门面朝着出现时玩家站的方向。
/// 穿过的判断：头在门洞宽度以内，从门面的一侧到了另一侧（中间留一点余量，站在门框正中不会来回闪）。
/// </summary>
public class ShopPortal : MonoBehaviour
{
    public TrackStations stations;
    public NightMarket market;
    public MinionDirector director;
    public Material paletteMaterial;
    [Tooltip("只写模板的遮罩材质（Assets/Spikes/WallBreak/WallHoleMask.mat，和墙洞用的是同一个）。")]
    public Material maskMaterial;
    public Material glowBodyMaterial, glowMaterial;
    [Tooltip("门洞上的夜色（Assets/Shop/DoorNightTint.mat）。玩家在房间里时盖在门洞上。")]
    public Material nightTintMaterial;

    public float width = 0.95f, height = 2.05f;
    [Tooltip("头离门面这么远以外才算在某一侧（米）。")]
    public float hysteresis = 0.12f;
    [Tooltip("到终点后玩家一直不进商店，过这么多秒自己重新开局。")]
    public float skipSeconds = 30f;

    /// <summary>传送门现在立着。</summary>
    public bool Open { get; private set; }

    Transform _door;
    Renderer _doorMask;
    GameObject _tint;
    Material _maskFromRoom, _maskFromMarket;
    int _side;          // 头在门面的哪一侧：+1 / -1，0 = 还没定
    float _waited;
    bool _entered;

    void OnEnable()
    {
        if (stations != null)
            stations.Finished += OnFinished;
    }

    void OnDisable()
    {
        if (stations != null)
            stations.Finished -= OnFinished;
    }

    void OnFinished()
    {
        if (market == null || director == null || director.track == null || director.track.Room == null)
            return;
        stations.holdRestart = true;
        Show();
    }

    /// <summary>把传送门立起来（测试时也可以直接调用）。</summary>
    public void Show()
    {
        if (_door == null)
            BuildDoor();
        var cam = Camera.main;
        Vector2 player = cam != null ? director.ToRoom(cam.transform.position) : Vector2.zero;
        if (!FindSpot(player, out Vector2 spot))
        {
            Debug.LogWarning("[ShopPortal] 找不到放传送门的空地，这次不开商店");
            stations.holdRestart = false;
            stations.RestartNow();
            return;
        }
        Vector2 face = player - spot;
        float yaw = face.sqrMagnitude > 1e-4f ? Mathf.Atan2(face.x, face.y) * Mathf.Rad2Deg : 0f;
        _door.localPosition = new Vector3(spot.x, director.FloorY, spot.y);
        _door.localRotation = Quaternion.Euler(0f, yaw, 0f);
        _door.gameObject.SetActive(true);
        _doorMask.sharedMaterial = _maskFromRoom;
        market.ShowThroughDoor();
        Open = true;
        _entered = false;
        _waited = 0f;
        _side = 0;
        Debug.Log($"[ShopPortal] 传送门立在 {spot:F2}（离玩家 {face.magnitude:F1} m）");
    }

    void Close(bool restart)
    {
        Open = false;
        if (_door != null)
            _door.gameObject.SetActive(false);
        if (market != null)
            market.Hide();
        if (stations != null)
        {
            stations.holdRestart = false;
            if (restart)
                stations.RestartNow();
        }
    }

    void Update()
    {
        if (!Open)
            return;
        var cam = Camera.main;
        if (cam == null)
            return;
        Vector3 local = _door.InverseTransformPoint(cam.transform.position);
        if (PassHead(local))
        {
            if (!market.Inside)
            {
                market.Enter();
                _entered = true;
                _doorMask.sharedMaterial = _maskFromMarket;
            }
            else
            {
                market.Exit();
                Close(true);    // 逛完出来：下一局开始
                return;
            }
        }
        // 门洞写什么模板值跟着"玩家在哪边"走（每帧设一次，别的脚本直接调 Enter / Exit 也不会错）
        var mask = market.Inside ? _maskFromMarket : _maskFromRoom;
        if (_doorMask.sharedMaterial != mask)
            _doorMask.sharedMaterial = mask;
        if (_tint != null && _tint.activeSelf == market.Inside)
            _tint.SetActive(!market.Inside);
        if (!market.Inside)
            market.CullForDoor(_door, cam.transform.position);
        if (!_entered)
        {
            _waited += Time.deltaTime;
            if (_waited > skipSeconds)
            {
                Debug.Log("[ShopPortal] 玩家没进商店，重新开局");
                Close(true);
            }
        }
    }

    /// <summary>喂一个头的位置（门自己的坐标），返回这一下是不是穿过了门洞。测试也用它。</summary>
    public bool PassHead(Vector3 local)
    {
        // 只在门附近才记"在哪一侧"：离门远了就忘掉，免得玩家从旁边绕到门后面也被当成穿过去了
        if (Mathf.Abs(local.z) > 1.2f || Mathf.Abs(local.x) > width * 0.5f + 0.6f)
        {
            _side = 0;
            return false;
        }
        int side = local.z > hysteresis ? 1 : local.z < -hysteresis ? -1 : 0;
        if (side == 0)
            return false;
        bool through = _side != 0 && side != _side && Mathf.Abs(local.x) < width * 0.5f && local.y < height + 0.3f;
        _side = side;
        return through;
    }

    void BuildDoor()
    {
        _door = new GameObject("ShopPortal").transform;
        _door.SetParent(director.Room, false);
        var b = new MeshBuilder();
        ShopProps.PortalFrame(b, width, height);
        // 门两边各一支火把
        var bright = new MeshBuilder();
        var glow = new NightMarket.GlowBuilder();
        foreach (float sx in new[] { -1f, 1f })
        {
            Vector3 flame = ShopProps.TorchPole(b, new Vector3(sx * (width * 0.5f + 0.55f), 0f, 0f));
            ShopProps.Flame(bright, flame);
            glow.Billboard(flame + Vector3.up * 0.1f, 0.9f, new Color(1f, 0.6f, 0.2f), 1f);
            glow.Floor(new Vector3(sx * (width * 0.5f + 0.55f), 0.012f, 0f), 2.2f, new Color(1f, 0.6f, 0.2f), 0.4f);
        }
        Add("Frame", b, paletteMaterial);
        Add("Lights", bright, glowBodyMaterial);
        var g = new GameObject("Glow");
        g.transform.SetParent(_door, false);
        g.AddComponent<MeshFilter>().sharedMesh = glow.ToMesh();
        g.AddComponent<MeshRenderer>().sharedMaterial = glowMaterial;
        // 门洞：一张只写模板的四边形。比墙洞的遮罩晚一拍画（渲染队列 +1），盖在它们上面
        var face = GameObject.CreatePrimitive(PrimitiveType.Quad);
        Destroy(face.GetComponent<Collider>());
        face.name = "DoorMask";
        face.transform.SetParent(_door, false);
        face.transform.localPosition = new Vector3(0f, height * 0.5f, 0f);
        face.transform.localScale = new Vector3(width, height, 1f);
        _doorMask = face.GetComponent<MeshRenderer>();
        _doorMask.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _maskFromRoom = new Material(maskMaterial) { name = "DoorMask (from room, stencil 3)" };
        _maskFromRoom.SetInt("_StencilRef", 3);
        _maskFromRoom.renderQueue = maskMaterial.renderQueue + 1;
        _maskFromMarket = new Material(maskMaterial) { name = "DoorMask (from market, stencil 0)" };
        _maskFromMarket.SetInt("_StencilRef", 0);
        _maskFromMarket.renderQueue = maskMaterial.renderQueue + 1;
        _doorMask.sharedMaterial = _maskFromRoom;
        if (nightTintMaterial != null)
        {
            _tint = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(_tint.GetComponent<Collider>());
            _tint.name = "NightTint";
            _tint.transform.SetParent(_door, false);
            _tint.transform.localPosition = face.transform.localPosition;
            _tint.transform.localScale = face.transform.localScale;
            var tr = _tint.GetComponent<MeshRenderer>();
            tr.sharedMaterial = nightTintMaterial;
            tr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        _door.gameObject.SetActive(false);

        void Add(string name, MeshBuilder mb, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_door, false);
            var mesh = new Mesh { name = name };
            mb.WriteTo(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    /// <summary>
    /// 找放门的地方（房间坐标）：能站人，离墙和家具 0.9 米以上，不压着铁轨，离玩家 1.2–3.5 米里最好；
    /// 这样的没有就放宽到整个房间里离玩家最近的合格位置。
    /// </summary>
    bool FindSpot(Vector2 player, out Vector2 spot)
    {
        spot = default;
        var room = director.track.Room;
        var grid = director.Grid;
        var track = director.track;
        Vector2 min = room.floor[0], max = room.floor[0];
        foreach (var p in room.floor) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        float best = float.MaxValue;
        bool found = false;
        for (float x = min.x; x <= max.x; x += 0.2f)
        for (float z = min.y; z <= max.y; z += 0.2f)
        {
            var p = new Vector2(x, z);
            if (!room.InsideFloor(p) || (grid != null && !grid.Walkable(p)))
                continue;
            float d = Vector2.Distance(p, player);
            float score = d < 1.2f ? 10f + (1.2f - d) : Mathf.Abs(d - 2f);
            if (score >= best)
                continue;
            // 离墙
            bool ok = true;
            int n = room.floor.Count;
            for (int i = 0; i < n && ok; i++)
            {
                Vector2 a = room.floor[i], b = room.floor[(i + 1) % n], ab = b - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                ok = Vector2.Distance(p, a + ab * t) >= 0.9f;
            }
            // 离家具
            foreach (var box in room.boxes)
                if (ok && box.kind != RoomLayout.BoxKind.Ignored && box.Contains(p, 0.9f))
                    ok = false;
            // 离车站和门架的立柱
            if (ok && stations != null)
                foreach (var foot in stations.PostFeet)
                    if ((foot - p).sqrMagnitude < 1.0f * 1.0f) { ok = false; break; }
            // 离铁轨
            for (float s = 0f; ok && s <= track.Length; s += 0.2f)
            {
                Vector3 q = track.PoseAt(s).position;
                ok = (new Vector2(q.x, q.z) - p).sqrMagnitude >= 0.85f * 0.85f;
            }
            if (!ok)
                continue;
            best = score;
            spot = p;
            found = true;
        }
        return found;
    }
}
