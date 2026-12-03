using UnityEngine;

/// <summary>
/// 商店的传送门：火车到终点后，房间里立起一个门框。玩家用自己的身体走过去进商店（<see cref="NightMarket"/>），
/// 在里面再走回来就出来，然后下一局开始。
///
/// 这一版是最小的接法（用户 2026-11-12）：还没有一局五关、结算钟和钱包，
/// 到终点 → 出现传送门 → 进去逛 → 出来 → 重新开局。一直不进去的话过 skipSeconds 秒自己重新开局。
///
/// 门洞是透的（用户 2026-11-12）：在房间里隔着门洞直接看到夜市，在夜市里隔着门洞看到房间。
/// 不用第二个相机，用模板缓冲：门洞是一张只写模板的四边形（和墙洞的遮罩同一个着色器，晚一拍画，盖在墙洞遮罩上面）。
///   在房间里：门洞写 3 —— 夜市的东西和小镇的夜晚替身（ShopDoor 层，模板 = 3 才画）在门洞里画出来，
///             墙在模板 = 3 的地方不画，所以门后面的墙不会挡住。墙洞外的小镇还是白天。
///   在夜市里：门洞写 4 —— 小镇和夜市的东西（模板 = 1 才画）在门洞里都不画，透出真实房间；
///             房间的墙只在门洞里画，墙洞的遮罩把 4 改成 5，那里画小镇的白天替身（见 BreakableWall.SetMarketView）。
///
/// 什么时候切换（用户 2026-11-11）：不等头穿过门面。门洞占满两只眼睛的画面时就切换 —— 这时画面里本来就全是
/// 门那边的东西，切换看不出来。以前是头越过门面 12 厘米才切换，眼睛一过门面门洞就到了身后，那 12 厘米里看到的是这边。
/// 一直没占满（侧着头、贴着门框走）的话，眼睛离门面不到 fallbackDistance 时也切换。
/// 进了夜市之后人还在门前：门洞先不显示，走过门面之后才显示（回头看到的是房间）；
/// 要离开门 rearmDistance 以外，门才重新可以穿（不然刚进来、门洞又占满画面，会马上被送回去）。
///
/// 门的位置：一块离墙、家具、铁轨都够远的空地，尽量在玩家附近但不贴脸；门面朝着出现时玩家站的方向。
/// </summary>
public class ShopPortal : MonoBehaviour
{
    public TrackStations stations;
    public NightMarket market;
    public MinionDirector director;
    [Tooltip("关和关之间换铁轨的（没有的话到终点直接立传送门，出来后原路重新开局）。")]
    public TrackRebuilder rebuilder;
    [Tooltip("一局五关的总管。最后一关结束时不立传送门，由它结束这一局。为空时每一关都开商店、一直玩下去。")]
    public GameRun run;
    public Material paletteMaterial;
    [Tooltip("只写模板的遮罩材质（Assets/Spikes/WallBreak/WallHoleMask.mat，和墙洞用的是同一个）。")]
    public Material maskMaterial;
    public Material glowBodyMaterial, glowMaterial;
    [Tooltip("金币面板的材质（Assets/Shop/M_CoinHud.mat）。")]
    public Material hudMaterial;

    public float width = 0.95f, height = 2.05f;
    [Tooltip("门洞一直没占满画面的话，眼睛离门面不到这么远（米）也切换。")]
    public float fallbackDistance = 0.10f;
    [Tooltip("判断门洞占没占满画面时，画面四个角往里收到这个比例（头显镜片看不到画面的四个角）。四条边的中点不收。")]
    public float cornerFraction = 0.85f;
    [Tooltip("进了夜市之后，头离门这么远以外，门才重新可以穿（米）。")]
    public float rearmDistance = 0.5f;
    [Tooltip("进了夜市、走过门面、还没走远就原路退回来：头退过门面这么远算出来（米）。")]
    public float hysteresis = 0.12f;
    [Tooltip("到终点后玩家一直不进商店，过这么多秒自己重新开局。")]
    public float skipSeconds = 30f;

    /// <summary>传送门现在立着。</summary>
    public bool Open { get; private set; }

    Transform _door;
    Renderer _doorMask;
    Material _maskFromRoom, _maskFromMarket;
    float _waited;
    bool _entered;
    int _entrySide;     // 进夜市时头在门面的哪一侧：+1 / -1
    bool _crossed;      // 进夜市之后已经走过门面
    bool _armed;        // 进夜市之后已经离开过门，门现在可以穿
    readonly Plane[] _planes = new Plane[6];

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

    SfxLoop _torchSfx, _humSfx;

    void OnFinished()
    {
        Sfx.Play2D("level_complete");
        if (market == null || director == null || director.track == null || director.track.Room == null)
            return;
        stations.holdRestart = true;
        // 火车到终点：不再放新的敌人进来；场上剩下的敌人离场或者被打倒之后这一关才算结束 ——
        // 这时雇佣兵欢呼，传送门立起来（用户 2026-11-12）。
        // 等敌人的同时拆铁轨（只留火车停着的那一小节）：拆完之后能放门的地方多得多。
        director.SpawnsStopped = true;
        // 用户 2026-11-23：不等敌人自己走了 —— 到终点的这一刻场上的敌人全部原地消失，各留一团烟
        director.VanishEnemies();
        _pending = true;
        _pendingTime = 0f;
        _dismantled = rebuilder == null;
        if (rebuilder != null)
            rebuilder.FinishLevel(() => _dismantled = true);
        // 金币面板：到终点时出现在视野左上角，数字从 0 滚到矿车里的金币数（用户 2026-11-12）
        if (hudMaterial != null)
        {
            if (_hud == null)
            {
                _hud = gameObject.AddComponent<CoinHud>();
                _hud.material = hudMaterial;
            }
            _hud.Show(() => market != null && market.Goods != null ? market.Goods.Wallet : 0);
        }
    }

    /// <summary>把传送门立起来（测试时也可以直接调用）。</summary>
    public void Show()
    {
        if (_door == null)
            BuildDoor();
        var cam = Camera.main;
        Vector2 player = cam != null ? director.ToRoom(cam.transform.position) : Vector2.zero;
        if (!FindSpot(player, out Vector2 spot, out float yaw, out int blocked))
        {
            Debug.LogWarning("[ShopPortal] 找不到放传送门的空地，这次不开商店");
            stations.holdRestart = false;
            if (_hud != null) _hud.HideLater();
            NextRun();
            return;
        }
        Vector2 face = player - spot;
        _door.localPosition = new Vector3(spot.x, director.FloorY, spot.y);
        _door.localRotation = Quaternion.Euler(0f, yaw, 0f);
        _door.gameObject.SetActive(true);
        _door.localScale = new Vector3(0.6f, 0.001f, 0.6f);
        Sfx.Play("portal_rise", _door.position);
        _rise = 0f;
        _doorMask.sharedMaterial = _maskFromRoom;
        market.ShowThroughDoor();
        Open = true;
        _entered = false;
        _waited = 0f;
        _doorMask.enabled = true;
        Debug.Log($"[ShopPortal] 传送门立在 {spot:F2}（离玩家 {face.magnitude:F1} m，朝向 {yaw:F0}°，门前门后被挡住的采样点 {blocked} 个）");
    }

    CoinHud _hud;
    public CoinHud Hud => _hud;

    /// <summary>门框顶上正中（世界坐标），提示文字挂在这里。门没立起来时是零。</summary>
    public Vector3 DoorTop => _door != null ? _door.TransformPoint(new Vector3(0f, height, 0f)) : Vector3.zero;
    /// <summary>这次立起来之后玩家进过商店了。</summary>
    public bool Entered => _entered;

    void Close(bool restart)
    {
        Open = false;
        _pending = false;
        if (_hud != null)
            _hud.HideLater();   // 离开商店（或者没进去）几秒后淡出
        if (_door != null)
            _door.gameObject.SetActive(false);
        if (market != null)
            market.Hide();
        if (stations != null)
        {
            stations.holdRestart = false;
            if (restart)
                NextRun();
        }
    }

    /// <summary>下一关：有换铁轨的就换上新铁轨再发车，没有就原路重新开局。</summary>
    void NextRun()
    {
        if (rebuilder != null)
            rebuilder.StartNextLevel();
        else if (stations != null)
            stations.RestartNow();
    }

    bool _pending, _dismantled;
    float _pendingTime, _rise = 1f;
    [Tooltip("火车到终点后最多等这么久（秒）让剩下的敌人离场；到时间还没走完的直接清掉。")]
    public float clearTimeout = 20f;
    [Tooltip("传送门从地上长出来用多久（秒）。")]
    public float riseSeconds = 0.7f;

    /// <summary>火车到终点了，还在等敌人走完、铁轨拆完。</summary>
    public bool Pending => _pending;

    void Update()
    {
        if (_pending)
        {
            _pendingTime += Time.deltaTime;
            int enemies = director.EnemyCount;
            if (_dismantled && (enemies == 0 || _pendingTime >= clearTimeout))
            {
                _pending = false;
                if (enemies > 0)
                {
                    Debug.Log($"[ShopPortal] 等了 {_pendingTime:F0} 秒还有 {enemies} 个敌人没走，直接清掉");
                    director.ClearEnemies();
                }
                Debug.Log($"[ShopPortal] 这一关结束（到终点后 {_pendingTime:F1} 秒）：雇佣兵欢呼，立传送门");
                director.Celebrate(3.5f);
                // 最后一关：没有商店，这一局结束（GameRun 显示结算）
                if (run != null && run.IsFinalLevel)
                {
                    if (_hud != null) _hud.HideLater();
                    run.EndRun();
                }
                else
                    Show();
            }
            return;
        }
        if (!Open)
            return;
        if (_rise < 1f)
        {
            // 传送门从地上长出来：竖直方向从 0 拉到 1，略带一点过冲
            _rise = Mathf.Min(1f, _rise + Time.deltaTime / Mathf.Max(0.05f, riseSeconds));
            float e = 1f - (1f - _rise) * (1f - _rise);
            float y = e + Mathf.Sin(_rise * Mathf.PI) * 0.12f;
            _door.localScale = new Vector3(Mathf.Lerp(0.6f, 1f, e), Mathf.Max(0.001f, y), Mathf.Lerp(0.6f, 1f, e));
        }
        if (Camera.main != null)
            Tick(Camera.main);
    }

    /// <summary>每帧一次：按相机（玩家的头）现在的位置决定进、出、门洞显示什么。测试也直接调。</summary>
    public void Tick(Camera cam)
    {
        if (!Open)
            return;
        Vector3 local = _door.InverseTransformPoint(cam.transform.position);
        if (!market.Inside)
        {
            if (!_doorMask.enabled) _doorMask.enabled = true;
            if (_doorMask.sharedMaterial != _maskFromRoom) _doorMask.sharedMaterial = _maskFromRoom;
            if (ShouldSwitch(cam, local))
            {
                market.Enter();
                Sfx.Play2D("portal_enter");
                _entered = true;
                _entrySide = local.z >= 0f ? 1 : -1;
                _crossed = false;
                _armed = false;
                _doorMask.sharedMaterial = _maskFromMarket;
                _doorMask.enabled = false;
                Debug.Log($"[ShopPortal] 进商店：头离门面 {Mathf.Abs(local.z):F2} m");
                return;
            }
            market.CullForDoor(_door, cam.transform.position);
            // 门立着的时候：两边火把的火苗声和门洞的低鸣
            Sfx.Hold(ref _torchSfx, true, "amb_torch", _door);
            Sfx.Hold(ref _humSfx, true, "amb_portal_hum", _door);
            if (!_entered)
            {
                _waited += Time.deltaTime;
                if (_waited > skipSeconds)
                {
                    Debug.Log("[ShopPortal] 玩家没进商店，重新开局");
                    Sfx.Play("portal_close", _door.position);
                    Close(true);
                }
            }
            return;
        }

        // 在夜市里。zs > 0：头还在进来时的那一侧
        float zs = local.z * _entrySide;
        if (!_crossed && zs < -0.05f)
            _crossed = true;
        if (!_armed && (Mathf.Abs(local.z) > rearmDistance || Mathf.Abs(local.x) > width * 0.5f + 0.6f))
            _armed = true;
        bool exit = _armed ? ShouldSwitch(cam, local) : _crossed && zs > hysteresis;
        if (exit)
        {
            Debug.Log($"[ShopPortal] 出商店：头离门面 {Mathf.Abs(local.z):F2} m");
            market.Exit();
            Sfx.Play2D("portal_exit");
            Close(true);    // 逛完出来：下一局开始
            return;
        }
        // 门洞（通往房间）：走过门面之后、或者离开过门之后才显示
        bool show = _crossed || _armed;
        if (_doorMask.enabled != show) _doorMask.enabled = show;
        if (_doorMask.sharedMaterial != _maskFromMarket) _doorMask.sharedMaterial = _maskFromMarket;
        // 门洞在视野里时才画房间墙洞外的白天小镇
        market.SetRoomWindow(show && InView(cam));
    }

    bool InView(Camera cam)
    {
        GeometryUtility.CalculateFrustumPlanes(cam, _planes);
        var b = _doorMask.bounds;
        b.Expand(0.6f);     // 两只眼睛的视野比中间这个相机的宽一点
        return GeometryUtility.TestPlanesAABB(_planes, b);
    }

    /// <summary>现在该不该切换到门那边：门洞占满了画面，或者眼睛快到门面了。local 是头在门自己坐标里的位置。</summary>
    public bool ShouldSwitch(Camera cam, Vector3 local)
    {
        float d = Mathf.Abs(local.z);
        if (d < fallbackDistance && Mathf.Abs(local.x) < width * 0.5f && local.y > 0f && local.y < height + 0.3f)
            return true;
        return d < 1.5f && FillsView(cam);
    }

    /// <summary>门洞是不是占满了相机（两只眼睛）的画面。</summary>
    public bool FillsView(Camera cam)
    {
        if (cam.stereoEnabled)
            return Fills(cam.GetStereoProjectionMatrix(Camera.StereoscopicEye.Left), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left))
                && Fills(cam.GetStereoProjectionMatrix(Camera.StereoscopicEye.Right), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right));
        return Fills(cam.projectionMatrix, cam.worldToCameraMatrix);
    }

    static readonly Vector2[] k_Edge = { new(1f, 0f), new(-1f, 0f), new(0f, 1f), new(0f, -1f) };
    static readonly Vector2[] k_Corner = { new(1f, 1f), new(-1f, 1f), new(1f, -1f), new(-1f, -1f) };

    /// <summary>
    /// 一只眼睛：画面四条边的中点和四个角（角往里收一点）发出去的视线，是不是都从门洞里穿过去。
    /// 八个点围成的八边形近似镜片里看得到的范围；门洞投到画面上是个凸四边形，八个点都在里面，整个八边形就在里面。
    /// </summary>
    bool Fills(Matrix4x4 projection, Matrix4x4 view)
    {
        var inverse = (projection * view).inverse;
        foreach (var e in k_Edge)
            if (!Through(inverse, e)) return false;
        foreach (var c in k_Corner)
            if (!Through(inverse, c * cornerFraction)) return false;
        return true;
    }

    bool Through(Matrix4x4 inverseViewProjection, Vector2 ndc)
    {
        // 画面上这个点对应的视线：近平面上一点到远处一点（投影矩阵是 OpenGL 的约定，深度 -1 到 1）
        Vector3 a = _door.InverseTransformPoint(inverseViewProjection.MultiplyPoint(new Vector3(ndc.x, ndc.y, -1f)));
        Vector3 b = _door.InverseTransformPoint(inverseViewProjection.MultiplyPoint(new Vector3(ndc.x, ndc.y, 0.5f)));
        Vector3 dir = b - a;
        // 视线要朝着门面走
        if (Mathf.Abs(dir.z) < 1e-6f || a.z * dir.z >= 0f)
            return false;
        Vector3 hit = a + dir * (-a.z / dir.z);
        return Mathf.Abs(hit.x) <= width * 0.5f && hit.y >= 0f && hit.y <= height;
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
        _maskFromMarket = new Material(maskMaterial) { name = "DoorMask (from market, stencil 4)" };
        _maskFromMarket.SetInt("_StencilRef", 4);
        _maskFromMarket.renderQueue = maskMaterial.renderQueue + 1;
        _doorMask.sharedMaterial = _maskFromRoom;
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
    /// 找放门的地方和门的朝向（房间坐标）。
    /// 位置：离墙和家具 0.9 米以上，不压着铁轨（铁轨拆过之后只算留下的那一小节）和立柱，离玩家 1.2–3.5 米里最好。
    /// 朝向（用户 2026-11-12）：门前门后各要有一条能走的通道 —— 沿门的法线前后各 corridor 米、和门差不多宽的范围里，
    /// 不能有墙、家具、铁轨。每个位置试八个朝向，先比被挡住的采样点少，再比离玩家合适、门面朝着玩家。
    /// 一个采样点都不挡的找不到时，用挡得最少的。blocked 返回选中的那个被挡住几个点。
    /// </summary>
    bool FindSpot(Vector2 player, out Vector2 spot, out float yawDeg, out int blocked)
    {
        spot = default;
        yawDeg = 0f;
        blocked = 0;
        var room = director.track.Room;
        var track = director.track;
        float keptFrom = rebuilder != null && rebuilder.Dismantled ? rebuilder.KeptFromS : 0f;
        // 留着的铁轨上的点
        var rail = new System.Collections.Generic.List<Vector2>();
        for (float s = keptFrom; s <= track.Length; s += 0.2f)
        {
            Vector3 q = track.PoseAt(s).position;
            rail.Add(new Vector2(q.x, q.z));
        }
        int n = room.floor.Count;
        float WallDistance(Vector2 p)
        {
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                Vector2 a = room.floor[i], b = room.floor[(i + 1) % n], ab = b - a;
                float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
                best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
            }
            return best;
        }
        // 一个点能不能站人、走过去：在房间里，离墙、家具、铁轨、立柱有 margin 的距离
        bool Free(Vector2 p, float margin, float railMargin)
        {
            if (!room.InsideFloor(p) || WallDistance(p) < margin)
                return false;
            foreach (var box in room.boxes)
                if (box.kind != RoomLayout.BoxKind.Ignored && box.Contains(p, margin))
                    return false;
            foreach (var q in rail)
                if ((q - p).sqrMagnitude < railMargin * railMargin)
                    return false;
            if (stations != null)
                foreach (var foot in stations.PostFeet)
                    if ((foot - p).sqrMagnitude < (margin + 0.15f) * (margin + 0.15f))
                        return false;
            return true;
        }
        Vector2 min = room.floor[0], max = room.floor[0];
        foreach (var p in room.floor) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        float best = float.MaxValue;
        bool found = false;
        for (float x = min.x; x <= max.x; x += 0.2f)
        for (float z = min.y; z <= max.y; z += 0.2f)
        {
            var p = new Vector2(x, z);
            if (!Free(p, 0.9f, 0.85f))
                continue;
            float d = Vector2.Distance(p, player);
            float distanceScore = d < 1.2f ? 10f + (1.2f - d) : Mathf.Abs(d - 2f);
            if (distanceScore >= best)
                continue;   // 就算通道全通也比不过已经找到的
            Vector2 toPlayer = (player - p).normalized;
            float baseYaw = Mathf.Atan2(toPlayer.x, toPlayer.y) * Mathf.Rad2Deg;
            for (int k = 0; k < 8; k++)
            {
                // 朝着玩家的方向开始，左右各偏 22.5°、45°……到 90°（门两面都能进，再偏就重复了）
                float offset = ((k + 1) / 2) * 22.5f * (k % 2 == 0 ? 1f : -1f);
                if (Mathf.Abs(offset) > 90f)
                    continue;
                float yaw = baseYaw + offset;
                Vector2 f = new Vector2(Mathf.Sin(yaw * Mathf.Deg2Rad), Mathf.Cos(yaw * Mathf.Deg2Rad)), right = new Vector2(f.y, -f.x);
                int hit = 0;
                for (float along = 0.3f; along <= corridor + 1e-3f; along += 0.2f)
                    foreach (float side in new[] { -0.3f, 0f, 0.3f })
                    {
                        if (!Free(p + f * along + right * side, 0.25f, 0.3f)) hit++;
                        if (!Free(p - f * along + right * side, 0.25f, 0.3f)) hit++;
                    }
                // 挡住一个采样点的代价比什么都大；其次是离玩家的距离；最后才是门面偏离玩家多少
                float score = hit * 100f + distanceScore + Mathf.Abs(offset) / 90f * 0.4f;
                if (score >= best)
                    continue;
                best = score;
                spot = p;
                yawDeg = yaw;
                blocked = hit;
                found = true;
            }
        }
        return found;
    }

    [Tooltip("门前门后各要留出这么长的通道（米）。")]
    public float corridor = 1.1f;
}
