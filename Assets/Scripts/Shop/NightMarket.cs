using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 商店：同一个地方的夜晚（用户 2026-11-12）。进去之后墙不见了，玩家站在小镇广场中央：
/// 天是星空，镇上每扇窗都亮着灯；真实的墙的位置是一圈矮栅栏和灯笼绳，真实家具的位置是夜市的摊位和货堆
/// （看到的东西和伸手摸到的东西对得上）。火车和铁轨留在原地。
///
/// 家具怎么变（都按包围盒程序化生成，见 <see cref="ShopProps"/>）：
///   桌子 → 带布篷的摊位、不带篷的柜台或一堆木箱（随机）；柜子 → 一摞货箱；沙发 → 铺着毯子的货堆；
///   椅子 → 木桶；窗帘和屏幕不做替身；别的 → 一堆木箱。
/// 商人直接站在离墙最远的那张桌子（柜台）上，旁边放着他的小宝箱，一直水平转向玩家；没有桌子就站在一块空地上。
///
/// 光都是假的（不用后处理 bloom，也不用实时点光源）：灯笼、火焰、亮窗用不受光照的材质，
/// 外面叠一张颜色相加的光晕（CallMeMerlin/AdditiveGlow），地上再铺一张光斑。
///
/// 三种显示方式（<see cref="View"/>）：
///   Hidden —— 平时，夜市不显示；
///   Door —— 传送门立着、玩家还在房间里：夜市只在门洞里看得见（门洞的模板值是 3），而且只画门后面的那些东西；
///   Inside —— 玩家在夜市里：到处都画，只有门洞里不画（门洞的模板值是 4）。门洞里是房间：真实画面（透视），
///             加上房间的墙（裂纹、破洞），破洞外面是白天的小镇（模板值 5，画的是小镇的白天替身）。
/// 靠三个渲染层实现：ShopDoor 层只在模板 = 3 的地方画，ShopInside 层只在模板 = 1 的地方画，
/// ShopDay 层只在模板 = 5 的地方画（ShopSetup 配的渲染通道）。
/// 透视一直开着：在夜市里，门洞以外的画面被小镇和天空盖满。
///
/// 这一版只有场景，没有买卖。
/// </summary>
public class NightMarket : MonoBehaviour
{
    public MinionDirector director;
    public RoomWalls roomWalls;
    public ArenaPortal arena;
    [Tooltip("Assets/Train/TrainPalette.mat（受光照的调色板材质）。")]
    public Material paletteMaterial;
    [Tooltip("调色板的不受光照版本：灯笼的灯身、火焰、星星。")]
    public Material glowBodyMaterial;
    [Tooltip("光晕和地上的光斑（CallMeMerlin/AdditiveGlow）。")]
    public Material glowMaterial;
    [Tooltip("夜晚的天空（DesertSky 的深蓝版本）。")]
    public Material nightSkyMaterial;
    [Tooltip("夜晚亮着灯的窗户（不受光照的暖黄色）。")]
    public Material nightWindowMaterial;
    [Tooltip("商人的预制体（戴礼帽的小人，Idle / Win / Lose）。")]
    public GameObject merchantPrefab;
    [Tooltip("封住商品的球、锁链、锁的材质（CallMeMerlin/ShopSeal）。")]
    public Material sealMaterial;

    [Header("夜晚")]
    public Color moonColor = new Color(0.55f, 0.66f, 1f);
    [Tooltip("夜里太阳（月亮）的亮度是白天的几分之几。")]
    public float moonIntensity = 0.4f;
    public Color nightAmbient = new Color(0.32f, 0.35f, 0.52f);
    public Color nightFog = new Color(0.04f, 0.06f, 0.15f);
    public Color lanternLight = new Color(1f, 0.62f, 0.22f);

    public enum View { Hidden, Door, Inside }
    public View Current { get; private set; }

    /// <summary>玩家现在在商店里。</summary>
    public bool Inside { get; private set; }
    /// <summary>商人（没有预制体或者还没搭时是 null）。</summary>
    public Transform Merchant { get; private set; }
    /// <summary>货架（商品、价格、钱包）。夜市搭好之后才有。</summary>
    public ShopGoods Goods { get; private set; }
    /// <summary>夜市的东西现在在哪个层上（玩家在夜市里是 ShopInside，隔着门洞看是 ShopDoor）。</summary>
    public int GoodsLayer => Current == View.Inside ? _insideLayer : _doorLayer;
    /// <summary>每个柜台：台面中心（夜市根节点的局部坐标）、台面尺寸、朝向、能不能摆商品（上面有屏幕的、商人站的那张不摆）。</summary>
    public readonly List<(Vector3 top, Vector2 size, float yaw, bool goods)> Stalls = new();

    Transform _root, _stars, _stencil;
    bool _built, _night;
    // 夜市里的每一件东西（一个摊位、一段栅栏……）：按"在门的哪一侧"单独开关
    readonly List<(GameObject go, Vector3 center)> _pieces = new();
    int _doorLayer, _insideLayer, _dayLayer;
    // 白天的样子：第一次立起传送门时记下来，变回白天时恢复，白天替身也按它画
    bool _dayCaptured;
    Light _sun;
    Color _sunColor, _ambient, _fogColor;
    float _sunIntensity, _fogStart, _fogEnd;
    UnityEngine.Rendering.AmbientMode _ambientMode;
    UnityEngine.Rendering.SphericalHarmonicsL2 _dayProbe;
    Material _daySky;
    Renderer _skyDome;
    readonly List<(Renderer r, Material day)> _windows = new();
    readonly List<BreakableWall> _marketWalls = new();
    readonly List<Collider> _standInColliders = new();
    // 小镇的两份替身：夜晚的（在房间里隔着门洞看）和白天的（在夜市里隔着门洞、再透过墙洞看）
    Transform _doorNight, _doorDay;
    MaterialPropertyBlock _nightBlock, _dayBlock;
    bool _roomWindow;

    // ---------------------------------------------------------------- 显示、进出

    /// <summary>传送门立起来了：夜市在门洞里看得见。天还是白天（墙洞外的小镇不变），进了门才变成夜晚。</summary>
    public void ShowThroughDoor()
    {
        if (director == null || director.track == null || director.track.Room == null)
            return;
        bool fresh = !_built;
        if (!_built)
            Build();
        if (arena != null)
            arena.EnsureActive();
        CaptureDay();
        if (Current == View.Hidden)
        {
            // 每次逛商店都重新搭一遍（用户 2026-12-03）：火车停的位置、传送门的位置每关都不一样，
            // 商人和商品要按这一次的情况避开它们，不能沿用第一次摆的位置
            if (!fresh)
                Build();
            // 新的一次逛商店：价格按现在的算，上一次买走的重新上货
            if (Goods != null)
                Goods.BeginVisit();
            SetView(View.Door);
        }
    }

    /// <summary>传送门收起来了：天变回白天，夜市不显示。</summary>
    public void Hide()
    {
        if (Inside)
            Exit();
        SetNight(false);
        SetView(View.Hidden);
    }

    /// <summary>玩家进了夜市。</summary>
    public void Enter()
    {
        if (Inside || director == null || director.track == null || director.track.Room == null)
            return;
        ShowThroughDoor();
        SetNight(true);
        NightAmbience.Set(true);
        Inside = true;
        float t0 = Time.realtimeSinceStartup;
        // 整个画面都算"洞"：小镇到处都画。房间的墙不关掉，改成只在传送门的门洞里画、不挡东西
        // （隔着门洞回头看房间时，要看到墙上的裂纹、破洞和破洞外面白天的小镇，见 BreakableWall.SetMarketView）
        _marketWalls.Clear();
        if (roomWalls != null && roomWalls.IsReady)
            foreach (var w in roomWalls.Info.Walls)
                if (w != null && w.gameObject.activeSelf) { w.SetMarketView(true); _marketWalls.Add(w); }
        _stencil.gameObject.SetActive(true);
        SetView(View.Inside);
        director.ShopPaused = true;
        director.ClearEnemies();
        Debug.Log($"[NightMarket] 进商店：墙 {_marketWalls.Count} 面改成只在门洞里画，用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
    }

    /// <summary>玩家回到房间。夜市还在门洞里看得见，直到传送门收起来（<see cref="Hide"/>）。</summary>
    public void Exit()
    {
        if (!Inside)
            return;
        Inside = false;
        NightAmbience.Set(false);
        foreach (var w in _marketWalls)
            if (w != null) w.SetMarketView(false);
        _marketWalls.Clear();
        _stencil.gameObject.SetActive(false);
        SetNight(false);
        SetView(View.Door);
        director.ShopPaused = false;
        Debug.Log("[NightMarket] 出商店");
    }

    void OnDisable()
    {
        if (_built)
            Hide();
    }

    void SetNight(bool on)
    {
        if (_night == on)
            return;
        _night = on;
        Night(on);
    }

    void SetView(View view)
    {
        Current = view;
        if (_root == null)
            return;
        _root.gameObject.SetActive(view != View.Hidden);
        int layer = view == View.Inside ? _insideLayer : _doorLayer;
        if (layer >= 0)
            foreach (var t in _root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;
        if (view == View.Inside)
            foreach (var (go, _) in _pieces)
                go.SetActive(true);
        SetDoorNight(view == View.Door);
        if (view != View.Inside)
            SetRoomWindow(false);
        if (Goods != null)
            Goods.OnViewChanged();
        // 替身的碰撞体（挡法术用）只在玩家进了夜市之后才有：在房间里时那些位置是真实的家具，法术要穿过去
        foreach (var c in _standInColliders)
            if (c != null) c.enabled = view == View.Inside;
    }

    /// <summary>记下白天的灯光（太阳、环境光、雾）。只在还是白天的时候记一次。</summary>
    void CaptureDay()
    {
        if (_dayCaptured || _night)
            return;
        _dayCaptured = true;
        _sun = RenderSettings.sun;
        if (_sun == null)
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { _sun = l; break; }
        if (_sun != null) { _sunColor = _sun.color; _sunIntensity = _sun.intensity; }
        else { _sunColor = Color.white; _sunIntensity = 1f; }
        _ambientMode = RenderSettings.ambientMode; _ambient = RenderSettings.ambientLight;
        _fogColor = RenderSettings.fogColor; _fogStart = RenderSettings.fogStartDistance; _fogEnd = RenderSettings.fogEndDistance;
        _dayProbe = RenderSettings.ambientProbe;

        // 两个"另一个时间"的渲染通道要用的灯光（见 NightDoorFeature）
        var night = NightDoorFeature.Looks[(int)NightDoorFeature.Slot.NightThroughDoor];
        night.light = moonColor.linear * (_sunIntensity * moonIntensity);
        night.fog = nightFog; night.fogStart = NightFogStart; night.fogEnd = NightFogEnd;
        var day = NightDoorFeature.Looks[(int)NightDoorFeature.Slot.DayThroughDoor];
        day.light = _sunColor.linear * _sunIntensity;
        day.fog = _fogColor; day.fogStart = _fogStart; day.fogEnd = _fogEnd;
    }

    // 夜里雾退远：星星和远处的灯不被雾吃掉
    const float NightFogStart = 70f, NightFogEnd = 1100f;

    /// <summary>
    /// 让一个渲染器用指定的环境光，不管场景现在的环境光是什么。环境光（球谐系数）是引擎按物体填的，渲染通道里换不了，
    /// 只能按渲染器给：光照探针改成"自己提供"，系数放在 MaterialPropertyBlock 里。block 为 null 时换回默认。
    /// </summary>
    static void SetAmbient(Renderer r, MaterialPropertyBlock block)
    {
        r.lightProbeUsage = block != null ? UnityEngine.Rendering.LightProbeUsage.CustomProvided : UnityEngine.Rendering.LightProbeUsage.BlendProbes;
        r.SetPropertyBlock(block);
    }

    /// <summary>夜晚的环境光是一个纯色：球谐系数只有常数项。</summary>
    MaterialPropertyBlock NightBlock()
    {
        if (_nightBlock != null)
            return _nightBlock;
        _nightBlock = new MaterialPropertyBlock();
        Color a = nightAmbient.linear;
        _nightBlock.SetVector("unity_SHAr", new Vector4(0f, 0f, 0f, a.r));
        _nightBlock.SetVector("unity_SHAg", new Vector4(0f, 0f, 0f, a.g));
        _nightBlock.SetVector("unity_SHAb", new Vector4(0f, 0f, 0f, a.b));
        _nightBlock.SetVector("unity_SHBr", Vector4.zero);
        _nightBlock.SetVector("unity_SHBg", Vector4.zero);
        _nightBlock.SetVector("unity_SHBb", Vector4.zero);
        _nightBlock.SetVector("unity_SHC", Vector4.zero);
        return _nightBlock;
    }

    /// <summary>白天的环境光是场景的环境光探针（天空算出来的）：按引擎往着色器里传球谐系数的那套换算放进去。</summary>
    MaterialPropertyBlock DayBlock()
    {
        if (_dayBlock != null)
            return _dayBlock;
        _dayBlock = new MaterialPropertyBlock();
        var sh = _dayProbe;
        string[] a = { "unity_SHAr", "unity_SHAg", "unity_SHAb" }, b = { "unity_SHBr", "unity_SHBg", "unity_SHBb" };
        for (int c = 0; c < 3; c++)
        {
            _dayBlock.SetVector(a[c], new Vector4(sh[c, 3], sh[c, 1], sh[c, 2], sh[c, 0] - sh[c, 6]));
            _dayBlock.SetVector(b[c], new Vector4(sh[c, 4], sh[c, 5], sh[c, 6] * 3f, sh[c, 7]));
        }
        _dayBlock.SetVector("unity_SHC", new Vector4(sh[0, 8], sh[1, 8], sh[2, 8], 1f));
        return _dayBlock;
    }

    /// <summary>
    /// 玩家在房间里、隔着门洞看：门洞里是夜晚，墙洞外还是白天（用户 2026-11-11，方案 C）。
    /// 小镇在门洞里要按夜晚再画一遍。主光和雾是全局的，<see cref="NightDoorFeature"/> 画之前换掉就行；
    /// 环境光、天空、窗户的材质是跟着物体走的，一个物体在一帧里只能有一种。所以门洞里画的不是小镇本身，
    /// 而是它的一份夜晚替身（同样的网格，ShopDoor 层，只在门洞里画）：环境光用夜晚的，天空和窗户换成夜晚的材质。
    /// 替身只在"传送门立着、玩家在房间里"时打开；白天的小镇照常只在墙洞里画。
    /// </summary>
    void SetDoorNight(bool on)
    {
        NightDoorFeature.Looks[(int)NightDoorFeature.Slot.NightThroughDoor].active = on;
        var town = arena != null && arena.arenaRoot != null ? arena.arenaRoot.transform : null;
        if (on && _doorNight == null && town != null && !_night)
        {
            // 两份替身都在白天搭（这时小镇的天空和窗户还是白天的材质）
            _doorNight = BuildTownCopies(town, "DoorNight", _doorLayer, true, NightBlock(), out int nightCopies, out int windows);
            _doorDay = BuildTownCopies(town, "DoorDay", _dayLayer, false, DayBlock(), out int dayCopies, out _);
            _doorDay.gameObject.SetActive(false);
            if (_stars == null)
                BuildStars(town);
            Debug.Log($"[NightMarket] 小镇的替身：夜晚 {nightCopies} 个（其中亮窗 {windows} 个），白天 {dayCopies} 个");
        }
        if (_doorNight != null)
            _doorNight.gameObject.SetActive(on);
        // 夜市自己的东西：门洞里看时用夜晚的环境光（进门之后场景的环境光本来就是夜晚的，换回默认）
        if (_root != null)
            foreach (var r in _root.GetComponentsInChildren<MeshRenderer>(true))
                SetAmbient(r, on ? NightBlock() : null);
        if (_stars != null && town != null)
        {
            int layer = on ? _doorLayer : town.gameObject.layer;
            foreach (var t in _stars.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = layer;
            _stars.gameObject.SetActive(on || _night);
        }
    }

    /// <summary>
    /// 玩家在夜市里，传送门的门洞现在看得见（<see cref="ShopPortal"/> 每帧告诉）：门洞里是房间，房间墙洞外是白天的小镇。
    /// 这时场景已经是夜晚，所以墙洞里画的是小镇的白天替身（ShopDay 层，只在模板 = 5 的地方画，
    /// 见 BreakableWall.SetMarketView）。门洞不在视野里时替身关掉，不花开销。
    /// </summary>
    public void SetRoomWindow(bool on)
    {
        on &= Inside && _doorDay != null;
        if (_roomWindow == on)
            return;
        _roomWindow = on;
        NightDoorFeature.Looks[(int)NightDoorFeature.Slot.DayThroughDoor].active = on;
        if (_doorDay != null)
            _doorDay.gameObject.SetActive(on);
    }

    /// <summary>
    /// 小镇的一份替身：每个开着的渲染器复制一个（同样的网格和材质，不投阴影），放在指定的层上，环境光自己带。
    /// night 为真时天空和窗户换成夜晚的材质。必须在白天调用（小镇本身的天空和窗户这时是白天的材质）。
    /// </summary>
    Transform BuildTownCopies(Transform town, string rootName, int layer, bool night, MaterialPropertyBlock ambient, out int copies, out int windows)
    {
        var root = new GameObject(rootName).transform;
        root.SetParent(town, false);
        copies = 0; windows = 0;
        foreach (var r in town.GetComponentsInChildren<MeshRenderer>(false))
        {
            var mf = r.GetComponent<MeshFilter>();
            if (!r.enabled || mf == null || mf.sharedMesh == null || Under(r.transform, root) || Under(r.transform, _doorNight) || Under(r.transform, _doorDay) || Under(r.transform, _stars))
                continue;
            var mats = r.sharedMaterials;
            bool window = false;
            if (night)
            {
                bool sky = r.name == "SkyDome" && nightSkyMaterial != null;
                for (int i = 0; i < mats.Length; i++)
                    if (sky) mats[i] = nightSkyMaterial;
                    else if (nightWindowMaterial != null && mats[i] != null && mats[i].name.StartsWith("M_window")) { mats[i] = nightWindowMaterial; window = true; }
            }
            var go = new GameObject(r.name + (night ? " (night)" : " (day)"));
            go.layer = layer;
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            var ls = r.transform.lossyScale;
            var ts = town.lossyScale;
            go.transform.localScale = new Vector3(ls.x / ts.x, ls.y / ts.y, ls.z / ts.z);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var nr = go.AddComponent<MeshRenderer>();
            nr.sharedMaterials = mats;
            nr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            nr.receiveShadows = r.receiveShadows;
            SetAmbient(nr, ambient);
            copies++;
            if (window) windows++;
        }
        return root;

        static bool Under(Transform t, Transform parent) => parent != null && t.IsChildOf(parent);
    }

    /// <summary>
    /// 玩家在房间里、隔着门洞看夜市时每帧调用：只留门后面的东西（门前面的那些本来就不该从门洞里看见，
    /// 画出来会浮在门前）。door 是门的位置和朝向，viewer 是玩家的头。
    /// </summary>
    public void CullForDoor(Transform door, Vector3 viewer)
    {
        if (Current != View.Door || _root == null)
            return;
        float side = Vector3.Dot(viewer - door.position, door.forward) >= 0f ? 1f : -1f;
        foreach (var (go, center) in _pieces)
        {
            Vector3 world = _root.TransformPoint(center);
            bool beyond = Vector3.Dot(world - door.position, door.forward) * side < -0.05f;
            if (go.activeSelf != beyond)
                go.SetActive(beyond);
        }
    }

    /// <summary>白天和夜晚之间切换：月光、环境光、雾、天空、窗户、星星。</summary>
    void Night(bool on)
    {
        if (on)
        {
            CaptureDay();
            if (_sun != null) { _sun.color = moonColor; _sun.intensity = _sunIntensity * moonIntensity; }
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = nightAmbient;
            RenderSettings.fogColor = nightFog;
            RenderSettings.fogStartDistance = NightFogStart;
            RenderSettings.fogEndDistance = NightFogEnd;

            var town = arena != null ? arena.arenaRoot.transform : null;
            _windows.Clear();
            if (town != null)
            {
                foreach (var r in town.GetComponentsInChildren<Renderer>(true))
                {
                    var m = r.sharedMaterial;
                    if (m == null || (_doorNight != null && r.transform.IsChildOf(_doorNight)) || (_doorDay != null && r.transform.IsChildOf(_doorDay)))
                        continue;
                    if (r.name == "SkyDome") { _skyDome = r; _daySky = m; if (nightSkyMaterial != null) r.sharedMaterial = nightSkyMaterial; }
                    else if (nightWindowMaterial != null && m.name.StartsWith("M_window")) { _windows.Add((r, m)); r.sharedMaterial = nightWindowMaterial; }
                }
                if (_stars == null)
                    BuildStars(town);
            }
            if (_stars != null) _stars.gameObject.SetActive(true);
        }
        else
        {
            if (_sun != null) { _sun.color = _sunColor; _sun.intensity = _sunIntensity; }
            RenderSettings.ambientMode = _ambientMode; RenderSettings.ambientLight = _ambient;
            RenderSettings.fogColor = _fogColor; RenderSettings.fogStartDistance = _fogStart; RenderSettings.fogEndDistance = _fogEnd;
            if (_skyDome != null && _daySky != null) _skyDome.sharedMaterial = _daySky;
            foreach (var (r, day) in _windows)
                if (r != null) r.sharedMaterial = day;
            _windows.Clear();
            if (_stars != null) _stars.gameObject.SetActive(false);
        }
    }

    // ---------------------------------------------------------------- 搭建

    /// <summary>按现在的房间搭一遍夜市（搭好之后是隐藏的）。可以重复调用，旧的会拆掉。</summary>
    public void Build()
    {
        if (_root != null)
            Destroy(_root.gameObject);
        Stalls.Clear();
        _pieces.Clear();
        _standInColliders.Clear();
        Merchant = null;
        _doorLayer = LayerMask.NameToLayer("ShopDoor");
        _insideLayer = LayerMask.NameToLayer("ShopInside");
        _dayLayer = LayerMask.NameToLayer("ShopDay");
        if (_doorLayer < 0 || _insideLayer < 0 || _dayLayer < 0)
            Debug.LogError("[NightMarket] 缺少 ShopDoor / ShopInside / ShopDay 层，先运行 CallMeMerlin/Setup Night Market");
        var room = director.track.Room;
        float t0 = Time.realtimeSinceStartup;
        _root = new GameObject("NightMarket").transform;
        _root.SetParent(director.Room, false);
        _root.localPosition = new Vector3(0f, room.floorY, 0f);   // 下面的坐标：x、离地板的高度、z

        int merchantTable = PickMerchantTable(room);
        int standIns = BuildStandIns(room, merchantTable, out Vector3 merchantAt, out float merchantYaw, out bool hasMerchantSpot);
        int spans = BuildFence(room);
        BuildMerchant(room, hasMerchantSpot, merchantAt, merchantYaw);

        // 进商店时整个画面都算"洞"：一个把房间包在里面的大盒子，只写模板，小镇就到处都画得出来
        if (_stencil == null)
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(s.GetComponent<Collider>());
            s.name = "ShopStencil";
            _stencil = s.transform;
            _stencil.SetParent(director.Room, false);
            _stencil.localScale = Vector3.one * 60f;
            var r = s.GetComponent<MeshRenderer>();
            r.sharedMaterial = roomWalls != null ? roomWalls.holeMaskMaterial : null;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            s.SetActive(false);
        }
        // 货架：把商品摆上柜台
        Goods = GetComponent<ShopGoods>();
        if (Goods == null) Goods = gameObject.AddComponent<ShopGoods>();
        Goods.market = this;
        Goods.Populate();
        _built = true;
        SetView(View.Hidden);
        Debug.Log($"[NightMarket] 搭好了：家具替身 {standIns} 件（柜台 {Stalls.Count} 个），栅栏 {spans} 段，" +
                  $"商人 {(Merchant != null ? "有" : "没有")}，用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
    }

    /// <summary>给货架用：在夜市里加一件东西（见 <see cref="NewPiece"/>）。</summary>
    public Transform AddPiece(string name, Vector3 center) => NewPiece(name, center);
    /// <summary>夜市所有东西的根节点（商品的位置都相对它）。</summary>
    public Transform Root => _root;

    /// <summary>新的一件东西：一个空物体，下面挂它的网格。center 是它在夜市里的位置（判断在门的哪一侧用）。</summary>
    Transform NewPiece(string name, Vector3 center)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_root, false);
        _pieces.Add((go, center));
        return go.transform;
    }

    GameObject AddMesh(string name, MeshBuilder b, Material material, Transform parent)
    {
        if (b.TriangleCount == 0)
            return null;
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var mesh = new Mesh { name = name };
        b.WriteTo(mesh);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go;
    }

    void AddGlow(GlowBuilder glow, Transform parent)
    {
        if (glow.Count == 0)
            return;
        var g = new GameObject("Glow");
        g.transform.SetParent(parent, false);
        g.AddComponent<MeshFilter>().sharedMesh = glow.ToMesh();
        var r = g.AddComponent<MeshRenderer>();
        r.sharedMaterial = glowMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>点到地板轮廓（墙）的最近距离。</summary>
    internal static float WallDistance(RoomLayout room, Vector2 p)
    {
        float best = float.MaxValue;
        int n = room.floor.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = room.floor[i], b = room.floor[(i + 1) % n], ab = b - a;
            float t = ab.sqrMagnitude > 1e-8f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
        }
        return best;
    }

    /// <summary>
    /// 商人用哪张桌子：离墙最远的那张；铁轨从上面经过的不选，先要台面不太矮的（0.5 米以上），都矮就不挑了。
    /// 返回 room.boxes 里的序号，没有合适的桌子返回 -1。
    /// </summary>
    int PickMerchantTable(RoomLayout room)
    {
        int pick = -1;
        float best = -1f;
        for (int pass = 0; pass < 2 && pick < 0; pass++)
            for (int i = 0; i < room.boxes.Count; i++)
            {
                var box = room.boxes[i];
                if (box.label != "Table" || box.kind == RoomLayout.BoxKind.Ignored)
                    continue;
                if (pass == 0 && box.topY - room.floorY < 0.5f)
                    continue;
                if (TrackOver(box.center, Mathf.Max(box.half.x, box.half.y)))
                    continue;
                float d = WallDistance(room, box.center);
                if (d > best) { best = d; pick = i; }
            }
        return pick;
    }

    int BuildStandIns(RoomLayout room, int merchantTable, out Vector3 merchantAt, out float merchantYaw, out bool hasMerchantSpot)
    {
        merchantAt = Vector3.zero;
        merchantYaw = 0f;
        hasMerchantSpot = false;
        int count = 0;
        for (int index = 0; index < room.boxes.Count; index++)
        {
            var box = room.boxes[index];
            // 窗帘和屏幕不做替身；挂在高处、不占地面的东西也不做
            if (box.label == "Curtain" || box.label == "Screen" || box.kind == RoomLayout.BoxKind.Ignored)
                continue;
            float w = box.half.x * 2f, d = box.half.y * 2f, h = Mathf.Max(0.15f, box.topY - room.floorY);
            if (w < 0.05f || d < 0.05f)
                continue;
            // 盒子自己的 x 轴朝 axisX；柜台的后面（有布篷的一侧，局部 -z）朝离墙近的那一边
            float yaw = Mathf.Atan2(-box.axisX.y, box.axisX.x) * Mathf.Rad2Deg;
            Vector2 zDir = new Vector2(-box.axisX.y, box.axisX.x);
            if (box.label == "Table" && WallDistance(room, box.center - zDir * (box.half.y + 0.3f)) > WallDistance(room, box.center + zDir * (box.half.y + 0.3f)))
                yaw += 180f;
            var rng = new System.Random(box.label.GetHashCode() ^ Mathf.RoundToInt(box.center.x * 100f) * 73856093 ^ Mathf.RoundToInt(box.center.y * 100f) * 19349663);
            var b = new MeshBuilder();
            var bright = new MeshBuilder();
            var glow = new GlowBuilder();
            string name;
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 origin = new Vector3(box.center.x, 0f, box.center.y);
            switch (box.label)
            {
                case "Table":
                {
                    // 桌子变成什么带一点随机（用户 2026-11-12：带篷的摊位太多了）：
                    // 带布篷的摊位、不带篷的柜台、一堆木箱。商人的那张一定是不带篷的柜台；铁轨从上面经过的不搭篷。
                    bool bridged = TrackOver(box.center, Mathf.Max(box.half.x, box.half.y));
                    double roll = rng.NextDouble();
                    int style = index == merchantTable ? 1
                              : bridged ? (roll < 0.55 ? 1 : 2)
                              : roll < 0.3 ? 0 : roll < 0.65 ? 1 : 2;
                    // 上面立着屏幕的柜台不摆商品（屏幕不做替身，伸手会碰到）
                    bool screen = false;
                    foreach (var o in room.boxes)
                        if (o.label == "Screen" && box.Contains(o.center, 0.15f))
                            screen = true;
                    Vector3 top = origin + Vector3.up * (h + 0.03f);
                    if (style == 2)
                    {
                        name = "Crates";
                        ShopProps.Crates(b, w, h, d, rng, false);
                        // 木箱堆顶上也摆商品（用户 2026-11-24：货位不够，商品都挤在商人旁边）
                        Stalls.Add((top, new Vector2(w, d), yaw, !screen));
                        break;
                    }
                    name = style == 0 ? "Stall" : "Counter";
                    Vector3 hang = ShopProps.Stall(b, w, h, d, rng, style == 0 ? 2.05f : 0f);
                    if (index == merchantTable)
                    {
                        merchantAt = top;
                        merchantYaw = yaw;
                        hasMerchantSpot = true;
                    }
                    Stalls.Add((top, new Vector2(w, d), yaw, !screen && index != merchantTable));
                    if (style == 0)
                    {
                        // 布篷下面挂一盏灯笼
                        Vector3 lantern = origin + rot * hang;
                        ShopProps.LanternGlow(bright, lantern, 0.15f);
                        glow.Billboard(lantern + Vector3.down * 0.14f, 0.75f, lanternLight, 0.9f);
                    }
                    // 台面上和柜台前面的地上各一片暖光
                    glow.Floor(origin + Vector3.up * (h + 0.035f), Mathf.Max(w, d) * 1.1f, lanternLight, 0.35f);
                    glow.Floor(origin + rot * new Vector3(0f, 0.012f, d * 0.5f + 0.5f), 2.2f, lanternLight, 0.3f);
                    break;
                }
                case "Cabinet":
                    name = "CrateStack";
                    ShopProps.Crates(b, w, h, d, rng, true);
                    // 不太高的柜子顶上也摆商品（太高的够不着）
                    if (h <= 1.25f)
                        Stalls.Add((origin + Vector3.up * (h + 0.03f), new Vector2(w, d), yaw, true));
                    break;
                case "Sofa":
                    name = "BlanketPile";
                    ShopProps.BlanketPile(b, w, h, d, rng);
                    break;
                case "Chair":
                    name = "Barrels";
                    ShopProps.Barrels(b, w, h, d, rng);
                    break;
                default:
                    name = "Crates";
                    ShopProps.Crates(b, w, h, d, rng, false);
                    if (h <= 1.25f)
                        Stalls.Add((origin + Vector3.up * (h + 0.03f), new Vector2(w, d), yaw, true));
                    break;
            }
            // 替身的网格挂在转好的子物体上；灯笼和光晕用的是夜市的坐标，直接挂在这件东西下面
            var piece = NewPiece($"{name}_{box.label}", origin);
            var body = AddMesh("Body", b, paletteMaterial, piece);
            body.transform.localPosition = origin;
            body.transform.localRotation = rot;
            // 夜市里法术和特效打在箱子、柜台上（用户 2026-11-12）：按这件家具的包围盒放一个碰撞体。
            // 小人的寻路用的本来就是这些家具的包围盒（桌面能上去），不用另外处理
            if (body != null)
            {
                var col = body.AddComponent<BoxCollider>();
                col.center = new Vector3(0f, h * 0.5f, 0f);
                col.size = new Vector3(w, h, d);
                col.enabled = false;
                _standInColliders.Add(col);
            }
            AddMesh("Lights", bright, glowBodyMaterial, piece);
            AddGlow(glow, piece);
            count++;
        }
        return count;
    }

    /// <summary>
    /// 沿真实墙的位置围一圈栅栏：每面墙按不超过 2.6 米分成几段，每段两头是高柱，高柱之间拉一根挂着灯笼的绳子。
    /// 栅栏往房间里收 6 厘米（墙面上是真实的墙）。每一段是单独的一件东西。
    /// </summary>
    int BuildFence(RoomLayout room)
    {
        int n = room.floor.Count, spans = 0;
        if (n < 3)
            return 0;
        float area = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = room.floor[i], b = room.floor[(i + 1) % n];
            area += a.x * b.y - b.x * a.y;
        }
        for (int i = 0; i < n; i++)
        {
            Vector2 a = room.floor[i], b = room.floor[(i + 1) % n], e = b - a;
            float len = e.magnitude;
            if (len < 0.25f)
                continue;
            e /= len;
            // 朝房间里的方向：轮廓逆时针时是边的左手边
            Vector2 inward = area > 0f ? new Vector2(-e.y, e.x) : new Vector2(e.y, -e.x);
            a += inward * 0.06f; b += inward * 0.06f;
            int parts = Mathf.Max(1, Mathf.CeilToInt(len / 2.6f));
            for (int k = 0; k < parts; k++)
            {
                Vector2 p = Vector2.Lerp(a, b, k / (float)parts), q = Vector2.Lerp(a, b, (k + 1) / (float)parts);
                var lit = new MeshBuilder();
                var bright = new MeshBuilder();
                var glow = new GlowBuilder();
                var (from, to) = ShopProps.Fence(lit, new Vector3(p.x, 0f, p.y), new Vector3(q.x, 0f, q.y));
                float span = Vector2.Distance(p, q);
                int lanterns = Mathf.Clamp(Mathf.RoundToInt(span / 0.65f) - 1, 1, 4);
                foreach (var hang in ShopProps.Rope(lit, from, to, lanterns))
                {
                    ShopProps.LanternCaps(lit, hang);
                    ShopProps.LanternGlow(bright, hang);
                    glow.Billboard(hang + Vector3.down * 0.13f, 0.55f, lanternLight, 0.8f);
                }
                // 这一段下面的地上一片暖光
                Vector2 mid = (p + q) * 0.5f, pool = mid + inward * 0.5f;
                glow.Floor(new Vector3(pool.x, 0.012f, pool.y), Mathf.Max(1.8f, span * 1.1f), lanternLight, 0.32f);
                var piece = NewPiece("Fence", new Vector3(mid.x, 0f, mid.y));
                AddMesh("Body", lit, paletteMaterial, piece);
                AddMesh("Lights", bright, glowBodyMaterial, piece);
                AddGlow(glow, piece);
                spans++;
            }
        }
        return spans;
    }

    /// <summary>
    /// 商人：直接站在那张大桌子（柜台）的台面上，旁边放着他的小宝箱，一直水平转向玩家（用户 2026-11-12）。
    /// 没有合适的桌子就站在离墙最远、能站人、没有铁轨的空地上。
    /// </summary>
    void BuildMerchant(RoomLayout room, bool hasSpot, Vector3 at, float yaw)
    {
        if (!hasSpot)
        {
            float best = -1f;
            var grid = director.Grid;
            Vector2 min = room.floor[0], max = room.floor[0];
            foreach (var p in room.floor) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
            for (float x = min.x; x <= max.x; x += 0.25f)
            for (float z = min.y; z <= max.y; z += 0.25f)
            {
                var p = new Vector2(x, z);
                if (!room.InsideFloor(p) || (grid != null && !grid.Walkable(p)) || TrackOver(p, 0.5f))
                    continue;
                float dWall = WallDistance(room, p);
                if (dWall > best) { best = dWall; at = new Vector3(x, 0f, z); }
            }
            if (best < 0f)
                return;
        }
        var rot = Quaternion.Euler(0f, yaw, 0f);
        var piece = NewPiece("Merchant", at);
        var chest = new MeshBuilder();
        ShopProps.MerchantChest(chest);
        var chestGo = AddMesh("Chest", chest, paletteMaterial, piece);
        chestGo.transform.localPosition = at + rot * new Vector3(0.24f, 0f, 0.02f);
        chestGo.transform.localRotation = rot;
        var glow = new GlowBuilder();
        glow.Floor(at + Vector3.up * 0.006f, 0.9f, lanternLight, 0.45f);
        AddGlow(glow, piece);
        if (merchantPrefab == null)
            return;
        var m = Instantiate(merchantPrefab, piece);
        m.name = "MerchantMinion";
        m.transform.localPosition = at;
        m.transform.localRotation = rot;
        m.transform.localScale = Vector3.one * director.minionScale;
        m.AddComponent<LookAtPlayer>();
        Merchant = m.transform;
    }

    /// <summary>铁轨是不是从这个位置（房间坐标）上面经过。</summary>
    bool TrackOver(Vector2 p, float radius)
    {
        var track = director.track;
        float len = track.Length;
        for (float s = 0f; s <= len; s += 0.15f)
        {
            Vector3 q = track.PoseAt(s).position;
            if ((new Vector2(q.x, q.z) - p).sqrMagnitude < (radius + 0.3f) * (radius + 0.3f))
                return true;
        }
        return false;
    }

    /// <summary>星星：贴在天空里面的一堆小方片（几百颗小的、几颗大的带光晕），跟着小镇走。</summary>
    void BuildStars(Transform town)
    {
        float radius = 300f;
        if (_skyDome != null)
            radius = Mathf.Max(_skyDome.bounds.extents.x, _skyDome.bounds.extents.z) * 0.8f;
        var b = new MeshBuilder();
        var glow = new GlowBuilder();
        var rng = new System.Random(20261112);
        float R() => (float)rng.NextDouble();
        for (int i = 0; i < 420; i++)
        {
            // 只在地平线上面
            float y = 0.06f + 0.94f * R(), a = R() * Mathf.PI * 2f, r = Mathf.Sqrt(1f - y * y);
            Vector3 dir = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r), p = dir * radius;
            bool big = i < 9;
            float size = radius * (big ? 0.006f : 0.0013f + 0.0016f * R());
            // 转 45° 摆成菱形，小方片看着更像星星
            Vector3 e1 = Vector3.Cross(dir, Vector3.up).normalized, e2 = Vector3.Cross(dir, e1).normalized;
            Vector3 u = (e1 + e2).normalized * size, v = (e1 - e2).normalized * size;
            b.AddQuad(p - u - v, p + u - v, p + u + v, p - u + v, -dir, TrainColor.White);
            if (big)
                glow.Quad(p * 0.995f, u * 9f, v * 9f, new Color(0.75f, 0.85f, 1f), 0.7f);
        }
        _stars = new GameObject("NightStars").transform;
        _stars.SetParent(town, false);
        AddMesh("Stars", b, glowBodyMaterial, _stars);
        AddGlow(glow, _stars);
        foreach (var t in _stars.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = town.gameObject.layer;
    }

    /// <summary>光晕和光斑的网格：每张四边形带 0–1 的 uv（着色器按到中心的距离衰减）和顶点色（光的颜色，alpha 是强度）。</summary>
    public class GlowBuilder
    {
        readonly List<Vector3> _v = new();
        readonly List<Vector2> _uv = new();
        readonly List<Color> _c = new();
        readonly List<int> _t = new();
        public int Count => _t.Count / 6;

        public void Quad(Vector3 center, Vector3 halfU, Vector3 halfV, Color color, float strength)
        {
            int s = _v.Count;
            _v.Add(center - halfU - halfV); _v.Add(center + halfU - halfV); _v.Add(center + halfU + halfV); _v.Add(center - halfU + halfV);
            _uv.Add(new Vector2(0f, 0f)); _uv.Add(new Vector2(1f, 0f)); _uv.Add(new Vector2(1f, 1f)); _uv.Add(new Vector2(0f, 1f));
            color.a = strength;
            for (int i = 0; i < 4; i++) _c.Add(color);
            _t.Add(s); _t.Add(s + 1); _t.Add(s + 2); _t.Add(s); _t.Add(s + 2); _t.Add(s + 3);
        }

        /// <summary>竖着的光晕：两张互相垂直的片，从哪边看都有。</summary>
        public void Billboard(Vector3 center, float size, Color color, float strength)
        {
            float h = size * 0.5f;
            Quad(center, Vector3.right * h, Vector3.up * h, color, strength * 0.6f);
            Quad(center, Vector3.forward * h, Vector3.up * h, color, strength * 0.6f);
        }

        /// <summary>平铺在地上（或台面上）的光斑。</summary>
        public void Floor(Vector3 center, float size, Color color, float strength)
        {
            float h = size * 0.5f;
            Quad(center, Vector3.right * h, Vector3.forward * h, color, strength);
        }

        public Mesh ToMesh()
        {
            var mesh = new Mesh { name = "Glow" };
            mesh.indexFormat = _v.Count > 65535 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(_v);
            mesh.SetUVs(0, _uv);
            mesh.SetColors(_c);
            mesh.SetTriangles(_t, 0);
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
