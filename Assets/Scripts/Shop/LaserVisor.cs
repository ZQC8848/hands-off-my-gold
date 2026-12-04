using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 激光墨镜（设计文档 §12.10 / §12.12；用户 2026-11-24 定的规则）。夜市里买，买下后悬在球原来的位置。
///
/// 拿：手靠近镜框按住握键。左手抓在左边镜框上，右手抓在右边镜框上（"左右"是戴的人的左右）。
/// 戴：拿到脸前松开握键就戴住；别处松手悬在原地。戴着时两只手是空的，可以照常用别的道具。
/// 摘：手伸到脸的同一侧（左手左边、右手右边）按握键，墨镜回到手里。
/// 戴着时：
///  - 整个画面蒙一层淡红（<see cref="filterMaterial"/>，和镜片同一种有色玻璃的混合）；
///  - 视线看到哪里，指示圈画在哪里（Swan 的眼动追踪，<see cref="EyeGaze"/>；拿不到视线时用头的朝向，圈变成虚线）；
///    指着小人时圈套在它身上；
///  - 两种开火（用户 2026-12-03）：
///      自动 —— 指示圈锁住一个敌人、连续看着它 <see cref="autoFireDelay"/> 秒后自己开火，不用按键；这段时间里圈从外往里收紧，收到头就开火；
///              视线挪到另一个敌人身上要重新等。玩家关不掉自动。
///      手动 —— 没锁住敌人时（打墙、打地面），按住 A 或 X（哪只手都行；扳机和握键留给别的道具）。
///    开火时从眼睛朝指示圈持续射出两道激光：打中的敌人持续掉血，雇佣兵不受影响；
///  - 红色就是过热条：射得越久画面越红，圈里的弧也跟着涨；到头强制停下，要等凉到一定程度才能再射。
/// 原来设想的"瞪大眼发射"做不了：Swan 的睁眼程度只有 0 和 1，正常睁眼就是 1（2026-11-24 用探针量的）。
///
/// 这个物体自己的坐标：+z 镜片朝的方向，+x 戴的人的右边，+y 上，原点在镜框正中。
/// </summary>
public class LaserVisor : MonoBehaviour
{
    static readonly List<LaserVisor> s_All = new();
    public static IReadOnlyList<LaserVisor> All => s_All;

    public static LaserVisor HeldIn(bool left)
    {
        foreach (var v in s_All)
            if (v.Held && v.leftHand == left)
                return v;
        return null;
    }

    /// <summary>拳心是不是正靠在某副悬着的墨镜的镜框上。</summary>
    public static bool NearGrip(Vector3 palm)
    {
        foreach (var v in s_All)
            if (v.owned && !v.Held && !v.Worn && v.DistanceToFrame(palm) <= v.grabRadius)
                return true;
        return false;
    }

    /// <summary>现在戴着的那一副（没戴是 null）。</summary>
    public static LaserVisor WornNow
    {
        get
        {
            foreach (var v in s_All)
                if (v.Worn)
                    return v;
            return null;
        }
    }

    [Header("模型")]
    public GameObject model;
    public Material bodyMaterial, lensMaterial, beamMaterial, filterMaterial, scorchMaterial;

    [Header("归属")]
    public bool owned;
    public int price = 45;

    [Header("拿、戴、摘")]
    [Tooltip("镜框两头能抓的位置（墨镜自己的坐标）：x 为负的是戴的人的左边，左手抓这头。")]
    public Vector3 gripLeft = new Vector3(-0.082f, 0f, -0.012f), gripRight = new Vector3(0.082f, 0f, -0.012f);
    public float grabRadius = 0.10f;
    [Tooltip("握着时墨镜相对手柄的朝向：镜框竖的方向顺着手柄的握把，镜片朝拳头前面（和弓一样）。")]
    public Vector3 holdEuler = new Vector3(68f, 0f, 0f);
    [Tooltip("墨镜正中离脸前这个点（头前方 faceForward 米）多近算拿到了脸前，这时松手就戴上。")]
    public float wearRadius = 0.14f, faceForward = 0.07f;
    [Tooltip("戴着时，手离脸的同一侧（头旁边 faceSide 米）多近、按握键算摘下。")]
    public float takeRadius = 0.16f, faceSide = 0.085f;
    public float floatRange = 0.012f, floatSpeed = 1.0f, floatSpin = 14f;

    [Header("瞄准")]
    [Tooltip("激光能打多远：不设上限（用户 2026-11-24），这里只是一个足够大的数。地板和家具只在 floorRange 米以内找（屋子外面没有地板的数据）。")]
    public float range = 300f;
    public float floorRange = 14f;
    [Tooltip("视线方向的平滑（每秒跟上多少；越大越跟手、越抖）。")]
    public float aimSmooth = 16f;
    [Tooltip("视线离小人的身体中心这么近（米）就算指着它，圈套在它身上。")]
    public float snapRadius = 0.22f;
    [Tooltip("锁住一个敌人后连续看着它多久自动开火（秒）。")]
    public float autoFireDelay = 0.25f;
    /// <summary>自动开火的进度（0–1）：锁住了敌人、还在等的时候往上涨，到 1 开火。没锁住是 0。</summary>
    public float LockProgress => _aimMinion != null && _aimMinion == _lockTimed ? Mathf.Clamp01(_lockTime / Mathf.Max(0.01f, autoFireDelay)) : 0f;
    /// <summary>现在是不是自动开的火（测试用）。</summary>
    public bool AutoFiring { get; private set; }
    Minion _lockTimed;
    float _lockTime;

    [Header("激光")]
    [Tooltip("每秒伤害；每隔 tick 秒结算一次。")]
    public float damagePerSecond = 45f, tick = 0.12f;
    [Tooltip("激光有多粗（米）：离光束这么近的敌人都算打中。")]
    public float beamRadius = 0.13f;
    [Tooltip("对墙：每秒的峰值伤害（碎块强度是 25，所以对着一处照大约 0.4 秒打穿）和范围 σ（米）。")]
    public float wallPerSecond = 65f, wallSigma = 0.11f;
    [Tooltip("焦痕（打在地板、家具顶面上）：一个圆斑多大（米）、隔多远留一个、留多少秒、最后几秒淡出、余烬亮多少秒；最多同时留多少个。")]
    public float scorchSize = 0.075f, scorchSpacing = 0.03f, scorchSeconds = 10f, scorchFade = 2.5f, emberSeconds = 1.2f;
    public int scorchMax = 320;
    [Tooltip("发射键的提示牌在视野里的位置：头前方 0.85 米处，往右、往上各偏多少米（右上角；太靠边在头显里看不清）。")]
    public Vector2 hintOffset = new Vector2(0.34f, 0.22f);
    [Tooltip("连续射多少秒过热、从满到凉透多少秒、过热后凉到多少才能再射。")]
    public float heatSeconds = 2.5f, coolSeconds = 3f, resumeAt = 0.35f;   // heatSeconds 原来是 4，用户 2026-12-03 要更快到上限

    [Header("红色滤镜")]
    [Tooltip("视野中间的红色浓度：没有热量时、热量到顶时。用户 2026-12-03：凉的时候中间不红，到顶时比原来的 0.5 更浓。上限别超过 0.75：始终要看得见真实的房间。")]
    public float filterBase = 0f, filterHot = 0.68f;
    [Tooltip("视野边缘的红色浓度：没有热量时（只有边缘一点点泛红）、热量到顶时。")]
    public float filterEdge = 0.2f, filterEdgeHot = 0.75f;
    [Tooltip("边缘从视线偏离正前方多少度开始泛红、到多少度最浓（度）。Swan 的视野半角大约 50°。")]
    public float filterInnerDeg = 23f, filterOuterDeg = 46f;
    public float filterFade = 0.25f;

    public bool leftHand;
    public bool Held { get; private set; }
    public bool Worn { get; private set; }
    /// <summary>拿着、而且已经在脸前：这时松手就戴上。</summary>
    public bool AtFace { get; private set; }
    public bool Firing { get; private set; }
    public bool Overheated { get; private set; }
    public float Heat { get; private set; }
    /// <summary>这一帧用的是眼睛的视线（false = 头的朝向）。</summary>
    public bool UsingGaze { get; private set; }
    public Vector3 AimPoint { get; private set; }
    public string AimWhat { get; private set; } = "";
    public int Ticks { get; private set; }
    public int Scorches => _scorches.Count;
    public int WallHits { get; private set; }
    public bool HintShown => _hint != null && _hint.Shown;
    public float DamageDone { get; private set; }
    /// <summary>测试用：代替视线的方向（世界坐标）。</summary>
    [System.NonSerialized] public Vector3? AimOverride;

    Transform _visual;
    MinionDirector _director;
    Camera _cam;
    ToolOutline _outline;
    Material _filterInstance, _lensInstance;
    GameObject _filter, _fxGo;
    Mesh _fx;
    float _floatTime, _floatYaw, _filterK, _tickLeft, _hapticAt;
    Vector3 _floatCenter, _aimDir, _aimNormal = Vector3.up;
    bool _hasAim, _wasAtFace;
    Minion _aimMinion;
    BreakableWall _aimWall;
    struct Scorch { public Vector3 pos, normal; public float born, size, spin, seed; }
    readonly List<Scorch> _scorches = new();
    Vector3 _lastScorch;
    float _lastScorchAt = -10f;
    GameObject _scorchGo;
    Mesh _scorchMesh;
    readonly List<Vector3> _sv = new();
    readonly List<Color> _sc = new();
    readonly List<Vector2> _suv = new(), _sseed = new();
    readonly List<int> _st = new();
    UiPanel _hint;
    readonly RaycastHit[] _rays = new RaycastHit[16];
    readonly List<Vector3> _v = new();
    readonly List<Color> _c = new();
    readonly List<Vector3> _uv = new();
    readonly List<Vector4> _k = new();
    readonly List<int> _t = new();
    readonly List<Vector3> _pts = new();
    readonly List<Minion> _tmp = new();
    static readonly Color Red = new Color(1f, 0.16f, 0.12f), Core = new Color(1f, 0.92f, 0.85f);
    static readonly int ColorId = Shader.PropertyToID("_Color"), AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int EdgeAlphaId = Shader.PropertyToID("_EdgeAlpha"), ScaleId = Shader.PropertyToID("_Scale"),
        InnerId = Shader.PropertyToID("_Inner"), OuterId = Shader.PropertyToID("_Outer");

    void Awake()
    {
        s_All.Add(this);
        _director = FindFirstObjectByType<MinionDirector>();
        _visual = new GameObject("Visual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 导出的模型镜片朝 −z：转半圈，让镜片朝 +z
            var m = Instantiate(model, _visual, false);
            m.name = "Model";
            m.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (r.name == "Lens")
                {
                    if (lensMaterial != null)
                    {
                        _lensInstance = new Material(lensMaterial) { name = lensMaterial.name + " (visor)" };
                        r.sharedMaterial = _lensInstance;
                    }
                }
                else if (bodyMaterial != null)
                    r.sharedMaterial = bodyMaterial;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                Destroy(c);
        }
        _fxGo = new GameObject("LaserVisorFx");
        _fx = new Mesh { name = "LaserVisorFx" };
        _fx.MarkDynamic();
        _fxGo.AddComponent<MeshFilter>().sharedMesh = _fx;
        var fr = _fxGo.AddComponent<MeshRenderer>();
        fr.sharedMaterial = beamMaterial;
        fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _visual.gameObject.SetActive(owned);
        if (owned)
            BeginFloat(transform.position, transform.eulerAngles.y);
    }

    void OnDestroy()
    {
        s_All.Remove(this);
        _outline?.Dispose();
        if (_filterInstance != null) Destroy(_filterInstance);
        if (_lensInstance != null) Destroy(_lensInstance);
        if (_filter != null) Destroy(_filter);
        if (_fx != null) Destroy(_fx);
        if (_fxGo != null) Destroy(_fxGo);
        if (_scorchMesh != null) Destroy(_scorchMesh);
        if (_scorchGo != null) Destroy(_scorchGo);
        if (_hint != null) Destroy(_hint.gameObject);
    }

    public void Grant(Vector3 center, float yaw)
    {
        owned = true;
        Held = false;
        Worn = false;
        Heat = 0f;
        Overheated = false;
        _visual.gameObject.SetActive(true);
        BeginFloat(center, yaw);
        Float(0f);
    }

    void BeginFloat(Vector3 at, float yaw)
    {
        _floatCenter = at;
        _floatYaw = yaw;
        _floatTime = 0f;
    }

    void Float(float dt)
    {
        _floatTime += dt;
        _floatYaw += floatSpin * dt;
        transform.SetPositionAndRotation(_floatCenter + Vector3.up * (Mathf.Sin(_floatTime * floatSpeed) * floatRange), Quaternion.Euler(0f, _floatYaw, 0f));
    }

    static Vector3 Palm(ControllerHand.State s, bool left) => s.position + s.rotation * ControllerHandVisual.PalmOffset(left);

    float DistanceToFrame(Vector3 p)
    {
        Vector3 a = transform.TransformPoint(gripLeft), b = transform.TransformPoint(gripRight), ab = b - a;
        float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return Vector3.Distance(p, a + ab * k);
    }

    void PlaceInHand(ControllerHand.State s, bool left)
    {
        Quaternion rot = s.rotation * Quaternion.Euler(holdEuler);
        transform.SetPositionAndRotation(Palm(s, left) - rot * (left ? gripLeft : gripRight), rot);
    }

    Vector3 FacePoint => _cam.transform.position + _cam.transform.forward * faceForward;

    void Update()
    {
        float dt = Time.deltaTime;
        if (_cam == null) _cam = Camera.main;
        Firing = false;
        if (!owned || _cam == null)
        {
            Held = Worn = AtFace = false;
            if (_visual.gameObject.activeSelf) _visual.gameObject.SetActive(false);
            Cool(dt);
            UpdateFilter(dt);
            BuildFx(false);
            UpdateScorch();
            UpdateHint();
            return;
        }
        if (Worn)
            UpdateWorn(dt);
        else if (Held)
            UpdateHeld();
        else
            UpdateFloating(dt);
        if (!Firing)
            Cool(dt);
        _visual.gameObject.SetActive(!Worn);
        UpdateFilter(dt);
        BuildFx(Worn);
        UpdateScorch();
        UpdateHint();
    }

    void LateUpdate()
    {
        if (_outline == null && _visual != null)
            _outline = new ToolOutline(_visual);
        _outline?.Show(owned && !Held && !Worn && _visual.gameObject.activeSelf);
    }

    void UpdateFloating(float dt)
    {
        AtFace = false;
        for (int k = 0; k < 2; k++)
        {
            bool left = k == 0;
            var hand = ControllerHand.Get(left);
            var s = hand.Read();
            if ((!s.tracked && !hand.Override.HasValue) || !s.gripDown || HandTools.Busy(left))
                continue;
            if (DistanceToFrame(Palm(s, left)) > grabRadius)
                continue;
            leftHand = left;
            Held = true;
            hand.Haptic(0.5f, 0.05f);
            Sfx.Play("tool_grab", transform.position);
            PlaceInHand(s, left);
            return;
        }
        Float(dt);
    }

    void UpdateHeld()
    {
        var hand = ControllerHand.Get(leftHand);
        var s = hand.Read();
        bool tracked = s.tracked || hand.Override.HasValue;
        if (tracked)
            PlaceInHand(s, leftHand);
        AtFace = Vector3.Distance(transform.position, FacePoint) <= wearRadius;
        if (AtFace != _wasAtFace)
        {
            _wasAtFace = AtFace;
            if (AtFace)
            {
                hand.Haptic(0.35f, 0.04f);   // 到脸前了：轻轻震一下，告诉玩家可以松手
                Sfx.Play2D("visor_near_face");
            }
        }
        if (tracked && !s.gripDown)
        {
            Held = false;
            _wasAtFace = false;
            if (AtFace)
            {
                Worn = true;
                AtFace = false;
                _hasAim = false;
                EyeGaze.EnsureStarted();
                hand.Haptic(0.6f, 0.08f);
                Sfx.Play2D("visor_on");
                Debug.Log("[LaserVisor] 戴上了");
            }
            else
                BeginFloat(transform.position, transform.eulerAngles.y);
        }
    }

    void UpdateWorn(float dt)
    {
        Transform head = _cam.transform;
        // 墨镜跟着头（看不见，只是让摘下时位置是对的）
        transform.SetPositionAndRotation(FacePoint, head.rotation);
        // 摘：手伸到脸的同一侧按握键
        for (int k = 0; k < 2; k++)
        {
            bool left = k == 0;
            var hand = ControllerHand.Get(left);
            var s = hand.Read();
            if ((!s.tracked && !hand.Override.HasValue) || !s.gripDown || HandTools.Busy(left))
                continue;
            Vector3 side = head.position + head.right * (left ? -faceSide : faceSide) + head.forward * (faceForward * 0.5f);
            if (Vector3.Distance(Palm(s, left), side) > takeRadius)
                continue;
            Worn = false;
            Held = true;
            leftHand = left;
            _wasAtFace = true;    // 刚摘下来还在脸前：不再震一次
            hand.Haptic(0.5f, 0.05f);
            Sfx.Play2D("visor_off");
            PlaceInHand(s, left);
            Debug.Log("[LaserVisor] 摘下了");
            return;
        }

        // 瞄准：视线（拿不到就用头的朝向），做一点平滑
        Vector3 want;
        if (AimOverride.HasValue)
        {
            want = AimOverride.Value.normalized;
            UsingGaze = true;
        }
        else
            UsingGaze = EyeGaze.TryGet(head, out want);
        if (!UsingGaze && !AimOverride.HasValue)
            want = head.forward;
        _aimDir = _hasAim ? Vector3.Slerp(_aimDir, want, 1f - Mathf.Exp(-aimSmooth * Time.unscaledDeltaTime)) : want;
        _hasAim = true;
        Cast(head.position, _aimDir);

        // 发射：锁住敌人看够 autoFireDelay 秒自动开火；没锁住时按住 A 或 X
        bool live = Time.timeScale > 0f;
        var a = ControllerHand.Get(true).Read();
        var b = ControllerHand.Get(false).Read();
        if (_aimMinion == null)
        {
            _lockTimed = null;
            _lockTime = 0f;
        }
        else if (_aimMinion != _lockTimed)
        {
            _lockTimed = _aimMinion;   // 换了一个目标：重新等
            _lockTime = 0f;
        }
        else if (live)
            _lockTime += dt;
        bool auto = live && _aimMinion != null && _lockTime >= autoFireDelay;
        AutoFiring = auto && !Overheated;
        bool press = live && (a.primaryButton || b.primaryButton || auto);
        if (Overheated && Heat <= resumeAt)
        {
            Overheated = false;
            Sfx.Play2D("laser_ready");
        }
        if (press && !Overheated)
        {
            Firing = true;
            Heat = Mathf.Min(1f, Heat + dt / Mathf.Max(0.1f, heatSeconds));
            if (Heat >= 1f)
            {
                Overheated = true;
                Firing = false;
                // 自动开火时没有哪只手在按键：两只手都震
                if (a.primaryButton || auto) ControllerHand.Get(true).Haptic(1f, 0.15f, 60);
                if (b.primaryButton || auto) ControllerHand.Get(false).Haptic(1f, 0.15f, 60);
                Sfx.Play2D("laser_overheat");
                Debug.Log("[LaserVisor] 过热，停下");
            }
        }
        // 激光声：越热越高，听得出快过热了
        if (Firing && (_laserSfx == null || !_laserSfx.Playing))
            Sfx.Play("laser_start", head.position);
        else if (!Firing && _laserSfx != null && _laserSfx.Playing && !Overheated)
            Sfx.Play("laser_stop", head.position);
        Sfx.Hold(ref _laserSfx, Firing, "laser_loop", head, 1f, Mathf.Lerp(0.9f, 1.35f, Heat));
        if (Firing)
        {
            // 打在地板、家具顶面上：沿着落点留一串焦痕
            if (AimWhat == "floor" || AimWhat == "furniture")
            {
                // 扫得快的时候两帧之间隔得远：中间按间距补上，焦痕才是连着的一道（隔得太远、太久的不补，那是换了个地方）
                float gap = Vector3.Distance(AimPoint, _lastScorch);
                bool joined = _scorches.Count > 0 && Time.time - _lastScorchAt < 0.25f && gap < 0.8f;
                if (!joined)
                    AddScorch(AimPoint, _aimNormal);
                else if (gap > scorchSpacing)
                {
                    Vector3 from = _lastScorch;
                    int n = Mathf.Min(40, Mathf.FloorToInt(gap / scorchSpacing));
                    for (int i = 1; i <= n; i++)
                        AddScorch(Vector3.Lerp(from, AimPoint, i / (float)n), _aimNormal);
                }
            }
            if (Time.unscaledTime - _hapticAt > 0.05f)
            {
                _hapticAt = Time.unscaledTime;
                float amp = Mathf.Lerp(0.12f, 0.3f, Heat);
                if (a.primaryButton) ControllerHand.Get(true).Haptic(amp, 0.06f, 220);
                if (b.primaryButton) ControllerHand.Get(false).Haptic(amp, 0.06f, 220);
            }
            _tickLeft -= dt;
            if (_tickLeft <= 0f)
            {
                _tickLeft = tick;
                Burn(head.position, tick);
            }
        }
        else
            _tickLeft = 0f;
    }

    SfxLoop _laserSfx;

    void Cool(float dt)
    {
        Heat = Mathf.Max(0f, Heat - dt / Mathf.Max(0.1f, coolSeconds));
        if (Overheated && Heat <= resumeAt)
            Overheated = false;
    }

    // ---------------------------------------------------------------- 瞄到了什么

    /// <summary>从 from 沿 dir 看出去，最先碰到的表面或小人：结果写进 AimPoint / AimWhat / _aimMinion / _aimNormal。</summary>
    void Cast(Vector3 from, Vector3 dir)
    {
        float best = range;
        _aimNormal = -dir;
        AimWhat = "";
        _aimMinion = null;
        _aimWall = null;
        int mask = (SpellLayers.RoomSurface >= 0 ? 1 << SpellLayers.RoomSurface : 0) | 1;
        int n = Physics.RaycastNonAlloc(from, dir, _rays, range, mask, QueryTriggerInteraction.Ignore);
        var wagon = _director != null ? _director.Wagon : null;
        for (int i = 0; i < n; i++)
        {
            var c = _rays[i].collider;
            if (c == null)
                continue;
            var wall = c.GetComponentInParent<BreakableWall>();
            bool isWall = wall != null;
            bool isWagon = !isWall && wagon != null && c.transform.IsChildOf(wagon.transform);
            if ((!isWall && !isWagon) || _rays[i].distance >= best)
                continue;
            best = _rays[i].distance;
            _aimNormal = _rays[i].normal;
            AimWhat = isWall ? "wall" : "wagon";
            _aimWall = wall;
        }
        if (_director != null && _director.track != null)
        {
            // 地板、家具没有碰撞体：沿着视线一小段一小段看高度
            const float step = 0.08f;
            float prevH = Above(from);
            for (float d = step; d <= Mathf.Min(best, floorRange); d += step)
            {
                float h = Above(from + dir * d);
                if (h <= 0f)
                {
                    float back = prevH > 0f ? step * (-h) / (prevH - h) : 0f;
                    best = Mathf.Max(0.05f, d - back);
                    _aimNormal = _director.Room.up;
                    _aimWall = null;
                    AimWhat = _director.FurnitureTopUnder(_director.ToRoom(from + dir * d), 0.01f) > 0.02f ? "furniture" : "floor";
                    break;
                }
                prevH = h;
            }
            // 敌人：离视线最近、又在表面之前的那个。不吸附雇佣兵（用户 2026-11-24），激光从它们身上穿过去
            float bestOff = snapRadius;
            foreach (var m in _director.Active)
            {
                if (m == null || m.Dead || m.Held || m.Friendly)
                    continue;
                Vector3 c = m.BodyCenter;
                float along = Vector3.Dot(c - from, dir);
                if (along < 0.2f || along > best + 0.15f)
                    continue;
                float off = (from + dir * along - c).magnitude;
                if (off >= bestOff)
                    continue;
                bestOff = off;
                _aimMinion = m;
            }
            if (_aimMinion != null)
            {
                best = Mathf.Max(0.2f, Vector3.Dot(_aimMinion.BodyCenter - from, dir));
                AimWhat = "enemy";
                _aimWall = null;
                if (_aimMinion != _lockedOn)
                    Sfx.Play2D("laser_lock");
                _lockedOn = _aimMinion;
            }
        }
        AimPoint = _aimMinion != null ? _aimMinion.BodyCenter : from + dir * best;
    }

    float Above(Vector3 p) => _director.Room.InverseTransformPoint(p).y - _director.FloorY - _director.FurnitureTopUnder(_director.ToRoom(p), 0.01f);

    /// <summary>激光这一下烧到的敌人：光束（眼睛到落点）旁边 beamRadius 以内的都算。雇佣兵不受影响。</summary>
    Minion _lockedOn;

    void Burn(Vector3 from, float seconds)
    {
        Ticks++;
        Sfx.Play("beam_sizzle", AimPoint, 0.6f);
        if (_director == null)
            return;
        Vector3 ab = AimPoint - from;
        float len2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
        _tmp.Clear();
        foreach (var m in _director.Active)
            if (m != null && !m.Dead && !m.Held && !m.Friendly)
                _tmp.Add(m);
        float damage = damagePerSecond * seconds;
        foreach (var m in _tmp)
        {
            Vector3 c = m.BodyCenter;
            float k = Mathf.Clamp01(Vector3.Dot(c - from, ab) / len2);
            if (m != _aimMinion && (from + ab * k - c).sqrMagnitude > beamRadius * beamRadius)
                continue;
            Vector3 away = _director.Room.InverseTransformVector(Vector3.ProjectOnPlane(ab, _director.Room.up));
            var dir = new Vector2(away.x, away.z);
            m.ApplyHit(damage, dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector2.up);
            DamageDone += damage;
            BombFx.Puff(c, 0.05f, Red);
        }
        if (_aimMinion == null && AimWhat != "")
            BombFx.Puff(AimPoint + _aimNormal * 0.02f, 0.04f, Red);
        // 墙：和法术一样的面积伤害，照着一处一会儿就打穿（用户 2026-11-24：激光可以破坏墙壁）
        if (_aimMinion == null && _aimWall != null && _aimWall.isActiveAndEnabled)
        {
            _aimWall.TakeSpellImpact(new SpellImpact(AimPoint, new WallDamageProfile(wallPerSecond * seconds, wallSigma)));
            WallHits++;
        }
    }

    // ---------------------------------------------------------------- 焦痕

    void AddScorch(Vector3 at, Vector3 normal)
    {
        _lastScorch = at;
        _lastScorchAt = Time.time;
        if (_scorches.Count >= scorchMax)
            _scorches.RemoveAt(0);
        _scorches.Add(new Scorch
        {
            pos = at + normal * 0.004f, normal = normal, born = Time.time,
            size = scorchSize * Random.Range(0.8f, 1.25f), spin = Random.Range(0f, 360f), seed = Random.value
        });
    }

    /// <summary>焦痕画成一个网格里的一串小方片（样子在 Scorch.shader 里）：留 scorchSeconds 秒，最后 scorchFade 秒淡出。</summary>
    void UpdateScorch()
    {
        float now = Time.time;
        while (_scorches.Count > 0 && now - _scorches[0].born >= scorchSeconds)
            _scorches.RemoveAt(0);
        if (_scorches.Count == 0)
        {
            if (_scorchGo != null && _scorchGo.activeSelf) _scorchGo.SetActive(false);
            return;
        }
        if (_scorchGo == null)
        {
            _scorchGo = new GameObject("LaserVisorScorch");
            _scorchMesh = new Mesh { name = "LaserVisorScorch" };
            _scorchMesh.MarkDynamic();
            _scorchGo.AddComponent<MeshFilter>().sharedMesh = _scorchMesh;
            var r = _scorchGo.AddComponent<MeshRenderer>();
            r.sharedMaterial = scorchMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        if (!_scorchGo.activeSelf) _scorchGo.SetActive(true);
        _sv.Clear(); _sc.Clear(); _suv.Clear(); _sseed.Clear(); _st.Clear();
        Vector3 lo = _scorches[0].pos, hi = lo;
        foreach (var m in _scorches)
        {
            float age = now - m.born;
            float fade = Mathf.Clamp01((scorchSeconds - age) / Mathf.Max(0.01f, scorchFade)) * Mathf.Clamp01(age / 0.08f);
            float ember = Mathf.Clamp01(1f - age / Mathf.Max(0.01f, emberSeconds));
            Quaternion q = Quaternion.LookRotation(m.normal) * Quaternion.Euler(0f, 0f, m.spin);
            Vector3 x = q * Vector3.right * (m.size * 0.5f), y = q * Vector3.up * (m.size * 0.5f);
            int b = _sv.Count;
            _sv.Add(m.pos - x - y); _sv.Add(m.pos + x - y); _sv.Add(m.pos + x + y); _sv.Add(m.pos - x + y);
            var col = new Color(ember * ember, 0f, 0f, fade);
            _sc.Add(col); _sc.Add(col); _sc.Add(col); _sc.Add(col);
            _suv.Add(new Vector2(0f, 0f)); _suv.Add(new Vector2(1f, 0f)); _suv.Add(new Vector2(1f, 1f)); _suv.Add(new Vector2(0f, 1f));
            var sd = new Vector2(m.seed, 0f);
            _sseed.Add(sd); _sseed.Add(sd); _sseed.Add(sd); _sseed.Add(sd);
            _st.Add(b); _st.Add(b + 1); _st.Add(b + 2); _st.Add(b); _st.Add(b + 2); _st.Add(b + 3);
            lo = Vector3.Min(lo, m.pos); hi = Vector3.Max(hi, m.pos);
        }
        _scorchMesh.Clear();
        _scorchMesh.SetVertices(_sv);
        _scorchMesh.SetColors(_sc);
        _scorchMesh.SetUVs(0, _suv);
        _scorchMesh.SetUVs(1, _sseed);
        _scorchMesh.SetTriangles(_st, 0, false);
        _scorchMesh.bounds = new Bounds((lo + hi) * 0.5f, hi - lo + Vector3.one * 0.5f);
    }

    // ---------------------------------------------------------------- 提示：按哪个键发射

    /// <summary>戴着的时候，视野右上角一块小牌子：按住 A / X 发射（用户 2026-11-24）。跟着头走；平面界面那一层在滤镜之后画，不会被染红。</summary>
    void UpdateHint()
    {
        bool show = Worn && _cam != null && UiPanel.Ready && GameUi.Instance != null;
        if (!show)
        {
            if (_hint != null && _hint.Shown) _hint.Hide();
            return;
        }
        if (_hint == null)
        {
            _hint = UiPanel.Create("VisorHint", 4034, GameUi.Instance.transform);
            var size = new Vector2(0.36f, 0.05f);
            _hint.AddPlate(size, 0.018f, 0.003f);
            _hint.AddText($"Look at a thief to fire  ·  <color={UiPanel.GoldHex}>A</color> / <color={UiPanel.GoldHex}>X</color> anywhere", Vector2.zero,
                new Vector2(size.x - 0.02f, 0.03f), 0.0100f, UiPanel.TextWhite);
        }
        if (!_hint.Shown) _hint.Show();
        Transform head = _cam.transform;
        Vector3 at = head.position + head.forward * 0.85f + head.right * hintOffset.x + head.up * hintOffset.y;
        _hint.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head.position, head.up));
    }

    // ---------------------------------------------------------------- 红色滤镜

    void UpdateFilter(float dt)
    {
        _filterK = Mathf.MoveTowards(_filterK, Worn ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, filterFade));
        if (_filterK <= 0f)
        {
            if (_filter != null && _filter.activeSelf) _filter.SetActive(false);
        }
        else if (filterMaterial != null && _cam != null)
        {
            if (_filter == null)
            {
                _filter = GameObject.CreatePrimitive(PrimitiveType.Quad);
                _filter.name = "LaserVisorFilter";
                Destroy(_filter.GetComponent<Collider>());
                _filterInstance = new Material(filterMaterial) { name = filterMaterial.name + " (worn)" };
                var r = _filter.GetComponent<MeshRenderer>();
                r.sharedMaterial = _filterInstance;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }
            if (!_filter.activeSelf) _filter.SetActive(true);
            // 贴在眼前、比视野大得多的一块面片
            Transform head = _cam.transform;
            _filter.transform.SetPositionAndRotation(head.position + head.forward * 0.3f, head.rotation);
            _filter.transform.localScale = new Vector3(3f, 3f, 1f);
            Color c = lensMaterial != null ? lensMaterial.GetColor(ColorId) : Red;
            // 过热之后轻轻闪：还不能射
            float pulse = Overheated ? 0.05f * Mathf.Sin(Time.unscaledTime * 9f) : 0f;
            c.a = Mathf.Clamp((Mathf.Lerp(filterBase, filterHot, Heat) + pulse * Heat) * _filterK, 0f, 0.75f);
            _filterInstance.SetColor(ColorId, c);
            _filterInstance.SetFloat(EdgeAlphaId, Mathf.Clamp(Mathf.Lerp(filterEdge, filterEdgeHot, Heat) * _filterK, 0f, 0.8f));
            // 面片在眼前 0.3 米、边长 3 米：uv 的 ±1 对应偏离 1.5 米，正切值 = 1.5 / 0.3
            _filterInstance.SetFloat(ScaleId, 1.5f / 0.3f);
            _filterInstance.SetFloat(InnerId, Mathf.Tan(filterInnerDeg * Mathf.Deg2Rad));
            _filterInstance.SetFloat(OuterId, Mathf.Tan(filterOuterDeg * Mathf.Deg2Rad));
        }
        // 拿到脸前的时候镜片亮一点，提示可以松手
        if (_lensInstance != null)
            _lensInstance.SetFloat(AlphaId, 1f);
    }

    // ---------------------------------------------------------------- 画：指示圈和激光

    void Ribbon(float w0, float w1, Color col, float a0, float a1)
    {
        int n = _pts.Count;
        if (n < 2)
            return;
        Vector3 eye = _cam.transform.position;
        int b = _v.Count;
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)(n - 1);
            Vector3 p = _pts[i];
            Vector3 tan = _pts[Mathf.Min(i + 1, n - 1)] - _pts[Mathf.Max(i - 1, 0)];
            Vector3 side = Vector3.Cross(tan, eye - p);
            side = side.sqrMagnitude > 1e-10f ? side.normalized : Vector3.up;
            side *= Mathf.Lerp(w0, w1, u) * 0.5f;
            var c = new Color(col.r, col.g, col.b, Mathf.Lerp(a0, a1, u));
            _v.Add(p - side); _v.Add(p + side);
            _c.Add(c); _c.Add(c);
            _uv.Add(new Vector3(0f, 0f, 1f)); _uv.Add(new Vector3(1f, 0f, 1f));
            var kind = new Vector4(1f, 0f, 0f, 0f);   // RepairBeam.shader 的"线"
            _k.Add(kind); _k.Add(kind);
            if (i < n - 1)
            {
                int q = b + i * 2;
                _t.Add(q); _t.Add(q + 1); _t.Add(q + 3); _t.Add(q); _t.Add(q + 3); _t.Add(q + 2);
            }
        }
    }

    /// <summary>一段圆弧（normal 是它所在平面的法线），from/sweep 是起点和张角（圈数）。</summary>
    void Arc(Vector3 center, Vector3 normal, float radius, float width, Color col, float alpha, float from, float sweep)
    {
        Quaternion q = Quaternion.LookRotation(normal);
        int seg = Mathf.Max(2, Mathf.CeilToInt(30 * sweep));
        int b = _v.Count;
        for (int i = 0; i <= seg; i++)
        {
            float ang = (from + i / (float)seg * sweep) * Mathf.PI * 2f + Mathf.PI * 0.5f;
            Vector3 dir = q * new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
            _v.Add(center + dir * (radius - width * 0.5f)); _v.Add(center + dir * (radius + width * 0.5f));
            var c = new Color(col.r, col.g, col.b, alpha);
            _c.Add(c); _c.Add(c);
            _uv.Add(new Vector3(0f, 0f, 1f)); _uv.Add(new Vector3(1f, 0f, 1f));
            var kind = new Vector4(1f, 0f, 0f, 0f);
            _k.Add(kind); _k.Add(kind);
            if (i < seg)
            {
                int k = b + i * 2;
                _t.Add(k); _t.Add(k + 1); _t.Add(k + 3); _t.Add(k); _t.Add(k + 3); _t.Add(k + 2);
                _t.Add(k); _t.Add(k + 3); _t.Add(k + 1); _t.Add(k); _t.Add(k + 2); _t.Add(k + 3);   // 两面都看得见
            }
        }
    }

    void BuildFx(bool worn)
    {
        _v.Clear(); _c.Clear(); _uv.Clear(); _k.Clear(); _t.Clear();
        if (worn && _hasAim && _cam != null)
        {
            Transform head = _cam.transform;
            Vector3 toEye = (head.position - AimPoint).normalized;
            // 指示圈：贴在表面上（指着小人时朝着玩家立起来套住它）。离得远的画大一点，看上去差不多大
            float dist = Vector3.Distance(head.position, AimPoint);
            float size = Mathf.Clamp(dist * 0.035f, 0.05f, 3f);     // 射程不设上限：很远的落点圈也跟着放大，看上去差不多大
            Vector3 normal = _aimMinion != null ? toEye : _aimNormal;
            Vector3 at = _aimMinion != null ? AimPoint : AimPoint + _aimNormal * 0.012f;
            float radius = _aimMinion != null ? Mathf.Max(size, 0.17f) : size;
            // 锁住敌人、还没到自动开火：圈从 1.6 倍往里收，收到正常大小的那一刻开火
            float lockK = LockProgress;
            if (_aimMinion != null && !Firing && !Overheated && lockK < 1f)
                radius *= Mathf.Lerp(1.6f, 1f, lockK * lockK * (3f - 2f * lockK));
            float width = radius * 0.16f;
            Color ring = Overheated ? new Color(0.6f, 0.6f, 0.6f) : Firing ? Core : Red;
            float alpha = Overheated ? 0.5f + 0.3f * Mathf.Sin(Time.unscaledTime * 9f) : 0.95f;
            if (UsingGaze)
                Arc(at, normal, radius, width, ring, alpha, 0f, 1f);
            else
                for (int i = 0; i < 8; i++)                  // 没有视线、用头的朝向：圈是虚线
                    Arc(at, normal, radius, width, ring, alpha, i / 8f, 0.07f);
            // 里面一圈：过热程度
            if (Heat > 0.01f)
                Arc(at, normal, radius * 0.62f, width * 1.2f, Color.Lerp(Red, Core, Heat), 0.95f, 0f, Heat);
            // 中间一个小点
            Arc(at, normal, radius * 0.1f, radius * 0.2f, ring, alpha, 0f, 1f);

            if (Firing)
            {
                // 两道激光：从两只眼睛下面一点出发，汇到落点。出发点压低，不然贴着视线看过去只是一个点
                float flick = 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 70f);
                for (int e = -1; e <= 1; e += 2)
                {
                    Vector3 from = head.position + head.right * (0.032f * e) - head.up * 0.075f + head.forward * 0.1f;
                    _pts.Clear();
                    _pts.Add(from); _pts.Add(Vector3.Lerp(from, AimPoint, 0.5f)); _pts.Add(AimPoint);
                    Ribbon(0.012f, 0.05f, Red, 0.9f * flick, 0.95f * flick);
                    Ribbon(0.004f, 0.016f, Core, flick, flick);
                }
                // 落点的光斑
                Arc(AimPoint + normal * 0.02f, normal, radius * 0.3f, radius * 0.6f, Core, 0.9f * flick, 0f, 1f);
            }
        }
        _fx.Clear();
        if (_v.Count == 0)
            return;
        _fx.SetVertices(_v);
        _fx.SetColors(_c);
        _fx.SetUVs(0, _uv);
        _fx.SetUVs(1, _k);
        _fx.SetTriangles(_t, 0, false);
        _fx.bounds = new Bounds(_cam != null ? _cam.transform.position : Vector3.zero, Vector3.one * 60f);
    }
}
