using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 雷电弓（设计文档 §12.10；用户 2026-11-23 定的规则）。夜市里买，买下后悬在球原来的位置。
///
/// 握：一只手按住握键握住弓把（左右手都行），松开悬在原地。
/// 拉：另一只手靠近弦按住握键抓住弦往后拉。抓住弦之后弓不再跟手腕转，而是整把弓转向"拉弦的手 → 握弓的手"
///     这条线（握弓的手只决定哪边朝上），所以准头只看两只手的相对位置。弦的顶点只沿箭的方向滑。
/// 箭：拉的时候一支雷电箭在 <see cref="formSeconds"/> 秒里凝聚成形；没成形或拉得不到 <see cref="minPull"/> 就松手，
///     只冒个火花。松开握键射出：真实的抛物线（受重力），拉得越满越快、越远、越痛；飞行中轻微地偏向箭路附近的敌人。
/// 提示：拉弓时画出箭会走的抛物线和落点上的指示圈（外圈亮 = 箭成形了可以放；里面那段弧 = 拉了几成）。
/// 命中：敌人受伤、麻痹，电弧再跳到附近 2–3 个敌人身上（逐次衰减）。直接射中雇佣兵 —— 雇佣兵被击倒（不掉血），
///     箭到此为止；连锁不跳到雇佣兵身上。打到墙、地板、家具、矿车只溅火花。
///
/// 这个物体自己的坐标：+z 是箭飞出去的方向，+y 朝上弓臂，原点在弓把中间。弦不在模型里，是这里画的一条光。
/// </summary>
public class ThunderBow : MonoBehaviour
{
    static readonly List<ThunderBow> s_All = new();
    public static IReadOnlyList<ThunderBow> All => s_All;

    public static ThunderBow HeldIn(bool left)
    {
        foreach (var b in s_All)
            if (b.Held && b.leftHand == left)
                return b;
        return null;
    }

    /// <summary>这只手正拉着某把弓的弦。</summary>
    public static ThunderBow PulledBy(bool left)
    {
        foreach (var b in s_All)
            if (b.Held && b.Pulling && b.leftHand != left)
                return b;
        return null;
    }

    /// <summary>拳心是不是正靠在某把悬着的弓的弓把上，或者某把握着的弓的弦上。</summary>
    public static bool NearGrip(Vector3 palm)
    {
        foreach (var b in s_All)
        {
            if (!b.owned)
                continue;
            if (!b.Held && DistanceToSegment(palm, b.transform.TransformPoint(b.gripA), b.transform.TransformPoint(b.gripB)) <= b.grabRadius)
                return true;
            if (b.Held && DistanceToSegment(palm, b.TipTop, b.TipBottom) <= b.stringRadius)
                return true;
        }
        return false;
    }

    [Header("模型")]
    public GameObject model;
    public Material bodyMaterial, boltMaterial;

    [Header("归属")]
    public bool owned;
    public int price = 50;

    [Header("握持")]
    [Tooltip("弓把上能握的一段（弓自己的坐标）。握住时拳心在原点。")]
    public Vector3 gripA = new Vector3(0f, -0.08f, 0.069f), gripB = new Vector3(0f, 0.08f, 0.069f);
    [Tooltip("弓把的中心（弓自己的坐标）：握着时拳心在这里。按模型量的 —— 弓把在原点前面 7 厘米（原点在两个弓梢连线的前面一点，不在弓把上；用户 2026-11-24：手偏离了弓把）。")]
    public Vector3 gripCenter = new Vector3(0f, 0f, 0.069f);
    public float grabRadius = 0.11f;
    [Tooltip("握着时弓相对手柄的朝向。")]
    // 握持的朝向（用户 2026-11-24）：道具的握把要和手柄的握把重合。按 PICO 手柄的模型量，手柄的握把（拳头握成的筒）
    // 比手柄"朝前"的方向上仰大约 22°，朝大拇指那头。
    // 弓把（+y）朝下转 68°：弓把顺着手柄的握把，上弓臂在大拇指那头，箭朝拳头前面。
    public Vector3 holdEuler = new Vector3(68f, 0f, 0f);
    public float floatRange = 0.012f, floatSpeed = 1.0f, floatSpin = 12f;

    [Header("弦")]
    [Tooltip("上下弓梢（弦的两头）在弓自己的坐标里的位置（没拉开时）。")]
    public Vector3 tipTop = new Vector3(0f, 0.345f, -0.090f), tipBottom = new Vector3(0f, -0.282f, -0.065f);
    [Tooltip("手离弦多近能抓住（米）。")]
    public float stringRadius = 0.13f;
    [Tooltip("拉多远算满弓（米）。")]
    public float maxDraw = 0.45f;
    [Tooltip("满弓时上下弓臂各往后弯多少度。")]
    public float limbFlex = 11f;
    [Tooltip("抓住弦之后弓用多久转到两手连线上（秒）。")]
    public float aimBlendSeconds = 0.1f;

    [Header("箭")]
    [Tooltip("拉到几成才出箭；箭凝聚成形要多久（秒）。")]
    public float minPull = 0.2f, formSeconds = 0.4f;
    [Tooltip("刚够出箭到满弓的初速（米/秒）。")]
    public float speedMin = 7f, speedMax = 18f;
    public float gravity = 9.81f;
    public float damageMin = 12f, damageMax = 40f;
    [Tooltip("直接射中的敌人不管多少血都打死（用户 2026-11-24）。关掉后按 damageMin–damageMax 算。连锁的伤害始终按 damage 算。")]
    public bool lethal = true;
    [Tooltip("箭和小人算碰上的距离（米）。")]
    public float hitRadius = 0.15f;
    [Tooltip("轻微吸附：箭前方这个角度（度）以内、这个距离（米）以内有敌人，箭每秒最多朝它偏这么多度。")]
    public float assistAngle = 7f, assistRange = 3f, assistTurn = 30f;
    public float arrowLife = 3f;

    [Header("雷电光球（用户 2026-11-24）：箭不管打中什么，落点都炸开一个光球，球里的敌人受伤、麻痹")]
    [Tooltip("光球半径（米）：刚够出箭到满弓。")]
    public float orbRadiusMin = 0.5f, orbRadiusMax = 1.0f;
    [Tooltip("球里的伤害（用户 2026-11-24：刚好打死一个满血的普通小人，普通小人 20 血，大块头 60）；到球的边上剩 orbEdge 这个比例（1 = 不衰减）。雇佣兵不受影响。")]
    public float orbDamage = 20f, orbEdge = 1f;
    public float orbSeconds = 0.45f;
    public int Orbs { get; private set; }
    /// <summary>上一个光球的半径、伤到了几个敌人（测试用）。</summary>
    public float LastOrbRadius { get; private set; }
    public int LastOrbHits { get; private set; }

    [Header("连锁")]
    public float chainRadius = 1.2f, chainFalloff = 0.6f, paralyze = 1f;
    [Tooltip("没拉满跳几个、拉满（九成五以上）跳几个。")]
    public int chainJumps = 2, chainJumpsFull = 3;

    public bool leftHand;
    public bool Held { get; private set; }
    public bool Pulling { get; private set; }
    /// <summary>拉了几成 0–1。</summary>
    public float Pull { get; private set; }
    /// <summary>箭凝聚成形了几成 0–1。</summary>
    public float Formed => Pulling ? Mathf.Clamp01(_charge / Mathf.Max(0.01f, formSeconds)) : 0f;
    public bool Ready => Pulling && Pull >= minPull && Formed >= 1f;
    public int Shots { get; private set; }
    public int Fizzles { get; private set; }
    public int Hits { get; private set; }
    public int Chained { get; private set; }
    public int Flying => _arrows.Count;
    public string LastHit { get; private set; } = "";
    public Vector3 LastHitPoint { get; private set; }
    /// <summary>提示线现在指着哪儿（没有提示线时 HasAim 是 false）。</summary>
    public bool HasAim { get; private set; }
    public Vector3 AimPoint { get; private set; }
    public string AimWhat { get; private set; } = "";

    public Vector3 TipTop => _limbTop != null ? _limbTop.TransformPoint(_tipTopInLimb) : transform.TransformPoint(tipTop);
    public Vector3 TipBottom => _limbBottom != null ? _limbBottom.TransformPoint(_tipBottomInLimb) : transform.TransformPoint(tipBottom);
    /// <summary>箭的轴线在弓把上方多高（弦的中点那么高）。</summary>
    float AxisY => (tipTop.y + tipBottom.y) * 0.5f;
    float RestBack => -(tipTop.z + tipBottom.z) * 0.5f;
    Vector3 NockLocal => new Vector3(0f, AxisY, -RestBack - _draw);

    static readonly Color Violet = new Color(0.62f, 0.36f, 1f), Core = new Color(1f, 0.96f, 1f);
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    Transform _visual, _limbTop, _limbBottom;
    Quaternion _limbTopRest, _limbBottomRest;
    Vector3 _tipTopInLimb, _tipBottomInLimb;
    Material _bodyInstance;
    MinionDirector _director;
    Camera _cam;
    float _floatTime, _floatYaw, _charge, _draw, _aim, _glow;
    Vector3 _floatCenter;
    int _lastClick;
    Quaternion _lastAim = Quaternion.identity;

    class Arrow { public Vector3 pos, vel; public float power, age; public readonly List<Vector3> trail = new(); }
    class Arc { public Vector3 a, b; public float t; public int seed; }
    class Orb { public Vector3 pos; public float radius, t; public int seed; }
    readonly List<Orb> _orbs = new();
    readonly List<Arrow> _arrows = new();
    readonly List<Arc> _arcs = new();
    readonly List<Minion> _tmp = new();
    readonly RaycastHit[] _rays = new RaycastHit[16];

    // 所有的光（弦、箭、电弧、提示线、指示圈）画在一个网格里，世界坐标
    GameObject _fxGo;
    Mesh _fx;
    readonly List<Vector3> _v = new();
    readonly List<Color> _c = new();
    readonly List<Vector3> _uv = new();
    readonly List<Vector4> _k = new();
    readonly List<int> _t = new();
    readonly List<Vector3> _pts = new();

    void Awake()
    {
        s_All.Add(this);
        _director = FindFirstObjectByType<MinionDirector>();
        _visual = new GameObject("Visual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 导出的模型转半圈之后：+z 是箭的方向，+y 朝上弓臂
            var m = Instantiate(model, _visual, false);
            m.name = "Model";
            m.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (bodyMaterial != null)
                {
                    if (_bodyInstance == null)
                        _bodyInstance = new Material(bodyMaterial) { name = bodyMaterial.name + " (bow)" };
                    r.sharedMaterial = _bodyInstance;
                }
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                Destroy(c);
            foreach (var t in m.GetComponentsInChildren<Transform>())
            {
                if (t.name == "LimbTop") _limbTop = t;
                else if (t.name == "LimbBottom") _limbBottom = t;
            }
            // 弓臂绕自己的原点（接在弓把上的地方）弯；记下弓梢在弓臂自己坐标里的位置
            if (_limbTop != null)
            {
                _limbTopRest = Quaternion.Inverse(transform.rotation) * _limbTop.rotation;
                _tipTopInLimb = _limbTop.InverseTransformPoint(transform.TransformPoint(tipTop));
            }
            if (_limbBottom != null)
            {
                _limbBottomRest = Quaternion.Inverse(transform.rotation) * _limbBottom.rotation;
                _tipBottomInLimb = _limbBottom.InverseTransformPoint(transform.TransformPoint(tipBottom));
            }
        }
        _fxGo = new GameObject("ThunderBowFx");
        _fx = new Mesh { name = "ThunderBowFx" };
        _fx.MarkDynamic();
        _fxGo.AddComponent<MeshFilter>().sharedMesh = _fx;
        var fr = _fxGo.AddComponent<MeshRenderer>();
        fr.sharedMaterial = boltMaterial;
        fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _visual.gameObject.SetActive(owned);
        if (owned)
            BeginFloat(transform.position, transform.eulerAngles.y);
    }

    ToolOutline _outline;

    /// <summary>悬着没人拿时：金色透视描边（和法杖一样）。</summary>
    void LateUpdate()
    {
        if (_outline == null && _visual != null)
            _outline = new ToolOutline(_visual);
        _outline?.Show(owned && !Held && _visual.gameObject.activeSelf);
    }

    void OnDestroy()
    {
        _outline?.Dispose();
        s_All.Remove(this);
        if (_bodyInstance != null) Destroy(_bodyInstance);
        if (_fx != null) Destroy(_fx);
        if (_fxGo != null) Destroy(_fxGo);
    }

    public void Grant(Vector3 center, float yaw)
    {
        owned = true;
        Held = false;
        Pulling = false;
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

    /// <summary>悬着：弓竖着，慢慢转。</summary>
    void Float(float dt)
    {
        _floatTime += dt;
        _floatYaw += floatSpin * dt;
        transform.SetPositionAndRotation(_floatCenter + Vector3.up * (Mathf.Sin(_floatTime * floatSpeed) * floatRange), Quaternion.Euler(0f, _floatYaw, 0f));
    }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return Vector3.Distance(p, a + ab * k);
    }

    static Vector3 Palm(ControllerHand.State s, bool left) => s.position + s.rotation * ControllerHandVisual.PalmOffset(left);

    void Update()
    {
        float dt = Time.deltaTime;
        if (_cam == null) _cam = Camera.main;
        bool live = Time.timeScale > 0f;
        if (live)
        {
            StepArrows(dt);
            for (int i = _orbs.Count - 1; i >= 0; i--)
                if ((_orbs[i].t += dt / Mathf.Max(0.05f, orbSeconds)) >= 1f)
                    _orbs.RemoveAt(i);
            for (int i = _arcs.Count - 1; i >= 0; i--)
                if ((_arcs[i].t += dt / 0.28f) >= 1f)
                    _arcs.RemoveAt(i);
        }
        HasAim = false;
        if (!owned)
        {
            Held = Pulling = false;
            if (_visual.gameObject.activeSelf) _visual.gameObject.SetActive(false);
            BuildFx();
            return;
        }
        if (!_visual.gameObject.activeSelf) _visual.gameObject.SetActive(true);

        ControllerHand.State s = default;
        if (Held)
        {
            var hand = ControllerHand.Get(leftHand);
            s = hand.Read();
            if ((s.tracked || hand.Override.HasValue) && !s.gripDown)
            {
                // 松开弓把：弦上的箭散掉，弓悬在原地
                if (Pulling) Fizzle();
                Held = false;
                Sfx.Play("tool_release", transform.position);

                BeginFloat(transform.position, transform.eulerAngles.y);
            }
        }
        else
        {
            for (int k = 0; k < 2 && !Held; k++)
            {
                bool left = k == 0 ? leftHand : !leftHand;
                var hand = ControllerHand.Get(left);
                var hs = hand.Read();
                if ((!hs.tracked && !hand.Override.HasValue) || !hs.gripDown || HandTools.Busy(left))
                    continue;
                if (DistanceToSegment(Palm(hs, left), transform.TransformPoint(gripA), transform.TransformPoint(gripB)) > grabRadius)
                    continue;
                leftHand = left;
                Held = true;
                s = hs;
                _aim = 0f;
                hand.Haptic(0.5f, 0.05f);
                Sfx.Play("tool_grab", transform.position);
            }
        }
        if (!Held)
        {
            Pulling = false;
            Pull = 0f;
            _draw = Mathf.MoveTowards(_draw, 0f, dt * 6f);
            Float(dt);
            FlexLimbs();
            _glow = Mathf.MoveTowards(_glow, 0.5f, dt * 2f);
            ApplyGlow();
            BuildFx();
            return;
        }

        // 另一只手：抓弦、拉、松
        bool other = !leftHand;
        var pullHand = ControllerHand.Get(other);
        var ps = pullHand.Read();
        bool pullTracked = ps.tracked || pullHand.Override.HasValue;
        Vector3 bowPalm = Palm(s, leftHand), pullPalm = Palm(ps, other);
        if (!Pulling)
        {
            if (live && pullTracked && ps.gripDown && !HandTools.Busy(other) && DistanceToSegment(pullPalm, TipTop, TipBottom) <= stringRadius)
            {
                Pulling = true;
                _charge = 0f;
                _lastClick = 0;
                pullHand.Haptic(0.4f, 0.04f);
                Sfx.Play("bow_string_grab", transform.position);
            }
        }
        else if (pullTracked && !ps.gripDown)
            Release();

        // 弓的朝向：平时跟手腕；拉弦时转到两手的连线上
        Quaternion handRot = s.rotation * Quaternion.Euler(holdEuler);
        _aim = Mathf.MoveTowards(_aim, Pulling ? 1f : 0f, dt / Mathf.Max(0.01f, aimBlendSeconds));
        Quaternion rot = handRot;
        if (Pulling)
        {
            Vector3 up = handRot * Vector3.up;
            Vector3 f = bowPalm - pullPalm;
            if (f.sqrMagnitude > 0.05f * 0.05f)
            {
                // 箭的轴线比弓把高一点：先按两手连线转，再把轴线对准拉弦的手修一次
                Quaternion r0 = Quaternion.LookRotation(f.normalized, up);
                Vector3 f1 = bowPalm + r0 * (new Vector3(0f, AxisY, 0f) - gripCenter) - pullPalm;
                _lastAim = Quaternion.LookRotation(f1.sqrMagnitude > 1e-4f ? f1.normalized : f.normalized, up);
            }
            rot = Quaternion.Slerp(handRot, _lastAim, _aim);
        }
        else if (_aim > 0f)
            rot = Quaternion.Slerp(handRot, _lastAim, _aim);
        transform.SetPositionAndRotation(bowPalm - rot * gripCenter, rot);   // 拳心握在弓把的中心
        // 拉着弦：电流声，拉得越开越高
        if (Ready && !_wasReady)
            Sfx.Play("bow_arrow_ready", transform.position);
        _wasReady = Ready;
        Sfx.Hold(ref _chargeSfx, Pulling, "bow_charge_loop", transform, Mathf.Lerp(0.35f, 1f, Pull), Mathf.Lerp(0.8f, 1.4f, Pull));

        if (Pulling)
        {
            if (live) _charge += dt;
            Vector3 axis = transform.TransformPoint(new Vector3(0f, AxisY, 0f));
            _draw = Mathf.Clamp(Vector3.Dot(axis - pullPalm, rot * Vector3.forward) - RestBack, 0f, maxDraw);
            Pull = _draw / maxDraw;
            // 拉弦的手感：把拉程分成 10 格，每过一格两只手各震一下；拉满之后持续轻震
            int click = Mathf.FloorToInt(Pull * 10f);
            if (click != _lastClick)
            {
                float amp = Mathf.Lerp(0.12f, 0.4f, Pull);
                pullHand.Haptic(amp, 0.012f);
                ControllerHand.Get(leftHand).Haptic(amp * 0.6f, 0.012f);
                Sfx.Play("bow_draw_click", transform.position, 1f, Mathf.Lerp(0.8f, 1.5f, Pull));
                _lastClick = click;
            }
            else if (Ready && Pull > 0.97f)
                pullHand.Haptic(0.08f, 0.02f);
        }
        else
        {
            Pull = 0f;
            _draw = Mathf.Lerp(_draw, 0f, 1f - Mathf.Exp(-dt * 40f));   // 弦弹回去
        }
        FlexLimbs();

        float want = Pulling ? Mathf.Lerp(0.9f, 3f, Pull * Formed) : 0.7f;
        _glow = Mathf.MoveTowards(_glow, want, dt * 8f);
        ApplyGlow();
        BuildFx();
    }

    void ApplyGlow()
    {
        if (_bodyInstance != null)
            _bodyInstance.SetColor(EmissionId, Color.white * _glow);
    }

    void FlexLimbs()
    {
        float a = limbFlex * Mathf.Clamp01(_draw / maxDraw);
        if (_limbTop != null)
            _limbTop.rotation = transform.rotation * Quaternion.AngleAxis(-a, Vector3.right) * _limbTopRest;
        if (_limbBottom != null)
            _limbBottom.rotation = transform.rotation * Quaternion.AngleAxis(a, Vector3.right) * _limbBottomRest;
    }

    float SpeedFor(float pull) => Mathf.Lerp(speedMin, speedMax, Mathf.InverseLerp(minPull, 1f, pull));
    Vector3 LaunchPoint => transform.TransformPoint(new Vector3(0f, AxisY, 0.04f));

    void Release()
    {
        bool ok = Ready;
        float pull = Pull;
        Pulling = false;
        if (!ok)
        {
            Fizzle();
            return;
        }
        Fire(LaunchPoint, transform.forward, Mathf.InverseLerp(minPull, 1f, pull));
        Sfx.Play("bow_release", transform.position, Mathf.Lerp(0.6f, 1f, pull));
        ControllerHand.Get(leftHand).Haptic(Mathf.Lerp(0.6f, 1f, pull), 0.09f);
        ControllerHand.Get(!leftHand).Haptic(0.45f, 0.05f);
    }

    SfxLoop _chargeSfx;
    bool _wasReady;

    void Fizzle()
    {
        Pulling = false;
        Fizzles++;
        Sfx.Play("bow_fizzle", transform.position);
        BombFx.Puff(transform.TransformPoint(NockLocal), 0.05f, Violet);
    }

    /// <summary>射一支箭（测试也直接调）。power 0–1：刚够出箭到满弓。</summary>
    public void Fire(Vector3 from, Vector3 direction, float power)
    {
        Shots++;
        var a = new Arrow { pos = from, vel = direction.normalized * Mathf.Lerp(speedMin, speedMax, power), power = power };
        a.trail.Add(from);
        _arrows.Add(a);
    }

    // ---------------------------------------------------------------- 箭路上碰到什么

    /// <summary>a → b 这一小段碰到的第一个表面（墙的碎块、矿车、地板、家具）。k 是在这一段上的位置 0–1。</summary>
    bool HitSurface(Vector3 a, Vector3 b, out float k, out Vector3 normal, out string what)
    {
        k = 2f; normal = Vector3.up; what = "";
        Vector3 d = b - a;
        float len = d.magnitude;
        if (len < 1e-5f)
            return false;
        int mask = (SpellLayers.RoomSurface >= 0 ? 1 << SpellLayers.RoomSurface : 0) | 1;
        int n = Physics.RaycastNonAlloc(a, d / len, _rays, len, mask, QueryTriggerInteraction.Ignore);
        var wagon = _director != null ? _director.Wagon : null;
        for (int i = 0; i < n; i++)
        {
            var c = _rays[i].collider;
            if (c == null || c.transform.IsChildOf(transform))
                continue;
            bool isWall = c.GetComponentInParent<BreakableWall>() != null;
            bool isWagon = !isWall && wagon != null && c.transform.IsChildOf(wagon.transform);
            if (!isWall && !isWagon)
                continue;
            float kk = _rays[i].distance / len;
            if (kk < k) { k = kk; normal = _rays[i].normal; what = isWall ? "wall" : "wagon"; }
        }
        // 地板、家具没有碰撞体：按房间的布局算高度
        if (_director != null && _director.track != null)
        {
            float ha = Above(a), hb = Above(b);
            if (hb <= 0f)
            {
                float kk = ha > 0f ? ha / (ha - hb) : 0f;
                if (kk < k)
                {
                    k = kk;
                    normal = _director.Room.up;
                    what = _director.FurnitureTopUnder(_director.ToRoom(b), 0.01f) > 0.02f ? "furniture" : "floor";
                }
            }
        }
        return k <= 1f;
    }

    /// <summary>这个点离它下面的地板或家具顶面多高。</summary>
    float Above(Vector3 p) => _director.Room.InverseTransformPoint(p).y - _director.FloorY - _director.FurnitureTopUnder(_director.ToRoom(p), 0.01f);

    /// <summary>a → b 这一小段碰到的第一个小人。</summary>
    Minion HitMinion(Vector3 a, Vector3 b, out float k)
    {
        k = 2f;
        Minion best = null;
        if (_director == null)
            return null;
        Vector3 ab = b - a;
        float len2 = Mathf.Max(1e-6f, ab.sqrMagnitude);
        foreach (var m in _director.Active)
        {
            if (m == null || m.Dead || m.Held)
                continue;
            Vector3 c = m.BodyCenter;
            float kk = Mathf.Clamp01(Vector3.Dot(c - a, ab) / len2);
            if ((a + ab * kk - c).sqrMagnitude > hitRadius * hitRadius || kk >= k)
                continue;
            k = kk;
            best = m;
        }
        return best;
    }

    // ---------------------------------------------------------------- 飞行、命中、连锁

    void StepArrows(float dt)
    {
        for (int i = _arrows.Count - 1; i >= 0; i--)
        {
            var a = _arrows[i];
            a.age += dt;
            a.vel += Vector3.down * (gravity * dt);
            Assist(a, dt);
            Vector3 next = a.pos + a.vel * dt;
            bool surface = HitSurface(a.pos, next, out float ks, out _, out string what);
            Minion m = HitMinion(a.pos, next, out float km);
            if (m != null && (!surface || km <= ks))
            {
                Strike(m, a, Vector3.Lerp(a.pos, next, km));
                _arrows.RemoveAt(i);
                continue;
            }
            if (surface)
            {
                Vector3 p = Vector3.Lerp(a.pos, next, ks);
                LastHit = what;
                LastHitPoint = p;
                BombFx.Puff(p, 0.07f, Violet);
                SparkAt(p, 0.18f);
                Sfx.Play("arrow_hit", p);
                _tmp.Clear();
                Burst(p, a.power);
                _arrows.RemoveAt(i);
                continue;
            }
            a.pos = next;
            a.trail.Add(next);
            if (a.trail.Count > 7) a.trail.RemoveAt(0);
            if (a.age > arrowLife)
                _arrows.RemoveAt(i);
        }
    }

    /// <summary>轻微吸附：箭前方一个小角度里最对正的敌人，箭朝它偏一点（速度大小不变）。</summary>
    void Assist(Arrow a, float dt)
    {
        if (_director == null || assistTurn <= 0f)
            return;
        Vector3 dir = a.vel.normalized;
        float bestAngle = assistAngle;
        Vector3 to = default;
        bool found = false;
        foreach (var m in _director.Active)
        {
            if (m == null || m.Dead || m.Held || m.Friendly)
                continue;
            Vector3 d = m.BodyCenter - a.pos;
            float dist = d.magnitude;
            if (dist > assistRange || dist < 0.05f)
                continue;
            float ang = Vector3.Angle(dir, d);
            if (ang >= bestAngle)
                continue;
            bestAngle = ang;
            to = d / dist;
            found = true;
        }
        if (found)
            a.vel = Vector3.RotateTowards(dir, to, assistTurn * Mathf.Deg2Rad * dt, 0f) * a.vel.magnitude;
    }

    Vector2 AwayInRoom(Vector3 worldDir)
    {
        Vector3 r = _director.Room.InverseTransformVector(Vector3.ProjectOnPlane(worldDir, _director.Room.up));
        var v = new Vector2(r.x, r.z);
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector2.up;
    }

    void Strike(Minion m, Arrow a, Vector3 point)
    {
        Hits++;
        LastHitPoint = point;
        Sfx.Play("arrow_hit", point);
        BombFx.Puff(point, 0.09f, Violet);
        SparkAt(point, 0.22f);
        Vector2 away = AwayInRoom(a.vel);
        if (m.Friendly)
        {
            // 直接射中雇佣兵：击倒（不掉血），箭到此为止
            LastHit = "ally";
            m.Knockdown(0f, away, Minion.FriendlyKnock, Minion.FriendlyDown);
            _tmp.Clear();
            Burst(point, a.power);
            return;
        }
        LastHit = "enemy";
        float damage = Mathf.Lerp(damageMin, damageMax, a.power);
        m.ApplyHit(lethal ? Mathf.Max(damage, m.Health + 1f) : damage, away);
        m.Stun(paralyze);
        // 连锁：从刚被电到的那个跳到最近的、还没被电过的敌人
        int jumps = a.power >= 0.95f ? chainJumpsFull : chainJumps;
        _tmp.Clear();
        _tmp.Add(m);
        Vector3 from = m.BodyCenter;
        for (int j = 0; j < jumps; j++)
        {
            Minion next = null;
            float best = chainRadius;
            foreach (var o in _director.Active)
            {
                if (o == null || o.Dead || o.Held || o.Friendly || _tmp.Contains(o))
                    continue;
                float d = Vector3.Distance(o.BodyCenter, from);
                if (d < best) { best = d; next = o; }
            }
            if (next == null)
                break;
            damage *= chainFalloff;
            Vector3 to = next.BodyCenter;
            _arcs.Add(new Arc { a = from, b = to, seed = Random.Range(0, 100000) });
            next.ApplyHit(damage, AwayInRoom(to - from));
            next.Stun(paralyze);
            BombFx.Puff(to, 0.06f, Violet);
            Sfx.Play("chain_zap", to);
            _tmp.Add(next);
            Chained++;
            from = to;
        }
        int chained = _tmp.Count - 1;
        Burst(point, a.power);   // 直接射中的和连锁电到的不再挨光球
        Debug.Log($"[ThunderBow] 射中敌人：力度 {a.power:F2}，{(lethal ? "直接打死" : $"伤害 {Mathf.Lerp(damageMin, damageMax, a.power):F0}")}，连锁 {chained} 个，光球半径 {LastOrbRadius:F2} m 又伤到 {LastOrbHits} 个");
    }

    /// <summary>
    /// 落点炸开一个雷电光球：球里的敌人受伤（球心最重，边上剩 orbEdge）、麻痹。_tmp 里已经有的（这一箭直接射中的、连锁电到的）跳过；
    /// 雇佣兵不受影响。
    /// </summary>
    void Burst(Vector3 point, float power)
    {
        Orbs++;
        Sfx.Play("thunder_orb", point, Mathf.Lerp(0.6f, 1f, power));
        float radius = LastOrbRadius = Mathf.Lerp(orbRadiusMin, orbRadiusMax, power);
        _orbs.Add(new Orb { pos = point, radius = radius, seed = Random.Range(0, 100000) });
        LastOrbHits = 0;
        if (_director == null)
            return;
        _burst.Clear();
        foreach (var o in _director.Active)
            if (o != null && !o.Dead && !o.Held && !o.Friendly && !_tmp.Contains(o))
                _burst.Add(o);
        foreach (var o in _burst)
        {
            Vector3 c = o.BodyCenter;
            float d = Vector3.Distance(c, point);
            if (d >= radius)
                continue;
            o.ApplyHit(orbDamage * Mathf.Lerp(1f, orbEdge, d / radius), AwayInRoom(c - point));
            o.Stun(paralyze);
            LastOrbHits++;
        }
    }
    readonly List<Minion> _burst = new();

    /// <summary>命中点上向四周炸开的几道短电弧。</summary>
    void SparkAt(Vector3 p, float size)
    {
        for (int i = 0; i < 4; i++)
            _arcs.Add(new Arc { a = p, b = p + Random.onUnitSphere * size, seed = Random.Range(0, 100000), t = 0.35f });
    }

    // ---------------------------------------------------------------- 画

    static float Hash(int n)
    {
        unchecked
        {
            n = (n << 13) ^ n;
            return 1f - ((n * (n * n * 15731 + 789221) + 1376312589) & 0x7fffffff) / 1073741824f;
        }
    }

    /// <summary>_pts 里的折线画成一条朝着相机的光带。w0/w1、a0/a1：头尾的宽度和亮度。</summary>
    void Ribbon(float w0, float w1, Color col, float a0, float a1)
    {
        int n = _pts.Count;
        if (n < 2)
            return;
        Vector3 eye = _cam != null ? _cam.transform.position : Vector3.zero;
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

    /// <summary>外面一层紫、里面一条白芯。</summary>
    void Glow(float width, float alpha, float tail = 1f)
    {
        Ribbon(width, width * tail, Violet, alpha, alpha * tail);
        Ribbon(width * 0.34f, width * 0.34f * tail, Core, alpha, alpha * tail);
    }

    void Line(Vector3 a, Vector3 b)
    {
        _pts.Clear();
        _pts.Add(a); _pts.Add(b);
    }

    /// <summary>a 到 b 的一道锯齿电弧放进 _pts（两头不动，中间乱跳）。</summary>
    void Jag(Vector3 a, Vector3 b, int segments, float amp, int seed)
    {
        _pts.Clear();
        for (int i = 0; i <= segments; i++)
        {
            float u = i / (float)segments;
            float w = Mathf.Sin(u * Mathf.PI) * amp;
            int s = seed + i * 7;
            _pts.Add(Vector3.Lerp(a, b, u) + new Vector3(Hash(s), Hash(s + 1), Hash(s + 2)) * w);
        }
    }

    /// <summary>贴在表面上的一段圆弧（normal 是表面的法线）。</summary>
    void Ring(Vector3 center, Vector3 normal, float radius, float width, Color col, float alpha, float sweep)
    {
        Quaternion q = Quaternion.LookRotation(normal);
        int seg = Mathf.Max(3, Mathf.CeilToInt(28 * sweep));
        int b = _v.Count;
        for (int i = 0; i <= seg; i++)
        {
            float ang = i / (float)seg * sweep * Mathf.PI * 2f + Mathf.PI * 0.5f;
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

    void BuildFx()
    {
        _v.Clear(); _c.Clear(); _uv.Clear(); _k.Clear(); _t.Clear();
        int tick = Mathf.FloorToInt(Time.time / 0.05f);   // 电弧每 0.05 秒换一次形状
        if (owned)
        {
            // 弦：没拉时一条直线，拉开成 V 形
            Vector3 top = TipTop, bottom = TipBottom, nock = transform.TransformPoint(NockLocal);
            _pts.Clear();
            _pts.Add(top);
            if (_draw > 0.004f) _pts.Add(nock);
            _pts.Add(bottom);
            Glow(0.016f, Held ? 1f : 0.7f);

            if (Pulling)
            {
                float formed = Formed, p = Pull;
                Vector3 fwd = transform.forward;
                // 箭：从弦上往前长出来，成形之前忽明忽暗
                float len = Mathf.Lerp(0.12f, 0.2f + _draw + RestBack, formed);
                Vector3 head = nock + fwd * len;
                _pts.Clear();
                for (int i = 0; i <= 6; i++)
                    _pts.Add(Vector3.Lerp(head, nock, i / 6f));
                float flick = formed < 1f ? 0.45f + 0.35f * Mathf.Abs(Hash(tick)) : 1f;
                Ribbon(0.012f, 0.05f, Violet, flick, flick * 0.7f);
                Ribbon(0.004f, 0.018f, Core, flick, flick * 0.8f);
                // 箭头：一小段更粗的光
                Line(head, head - fwd * 0.07f);
                Ribbon(0.004f, 0.07f, Core, flick, flick);
                // 弓身上的电弧：拉得越满越多、越亮
                Vector3 grip = transform.position;
                int arcs = 1 + Mathf.FloorToInt(p * 3f);
                for (int i = 0; i < arcs; i++)
                {
                    int seed = tick * 31 + i * 101;
                    Vector3 a = Vector3.Lerp(grip, i % 2 == 0 ? top : bottom, 0.15f + 0.85f * Mathf.Abs(Hash(seed)));
                    Vector3 b = Vector3.Lerp(nock, head, Mathf.Abs(Hash(seed + 5)));
                    Jag(a, b, 5, 0.035f, seed);
                    Glow(0.012f, 0.35f + 0.5f * p);
                }
                // 凝聚：周围的电光往箭上聚
                if (formed < 1f)
                    for (int i = 0; i < 3; i++)
                    {
                        int seed = tick * 17 + i * 53;
                        Vector3 from = nock + fwd * (len * 0.5f) + new Vector3(Hash(seed), Hash(seed + 1), Hash(seed + 2)) * Mathf.Lerp(0.3f, 0.08f, formed);
                        Jag(from, nock + fwd * (len * 0.5f), 4, 0.03f, seed);
                        Glow(0.01f, 0.6f, 0.2f);
                    }
                if (p >= minPull)
                    DrawAim(p, formed >= 1f);
            }
        }
        // 飞着的箭：沿着走过的抛物线拖一条尾巴
        foreach (var a in _arrows)
        {
            if (a.trail.Count < 2)
                continue;
            _pts.Clear();
            for (int i = a.trail.Count - 1; i >= 0; i--)
                _pts.Add(a.trail[i]);
            Ribbon(0.07f, 0.01f, Violet, 1f, 0f);
            Ribbon(0.026f, 0.004f, Core, 1f, 0f);
            Jag(a.pos, a.trail[0], 4, 0.05f, tick * 13 + a.trail.Count);
            Ribbon(0.008f, 0.008f, Violet, 0.7f, 0f);
        }
        // 雷电光球：三道互相垂直的光环往外扩成一个球，球心往球面乱跳几道电弧，越到后面越淡
        foreach (var orb in _orbs)
        {
            float e = 1f - (1f - orb.t) * (1f - orb.t);           // 先快后慢
            float r = orb.radius * Mathf.Lerp(0.25f, 1f, e), fade = 1f - orb.t * orb.t;
            Quaternion spin = Quaternion.Euler(Hash(orb.seed) * 180f, Hash(orb.seed + 1) * 180f + orb.t * 140f, Hash(orb.seed + 2) * 180f);
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 n = spin * (axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward);
                Ring(orb.pos, n, r, 0.11f * orb.radius, Violet, fade * 0.85f, 1f);
                Ring(orb.pos, n, r, 0.035f * orb.radius, Core, fade, 1f);
            }
            for (int j = 0; j < 7; j++)
            {
                int s = orb.seed + j * 31 + tick * 5;
                Vector3 dir = new Vector3(Hash(s), Hash(s + 1), Hash(s + 2));
                if (dir.sqrMagnitude < 1e-4f) dir = Vector3.up;
                Jag(orb.pos, orb.pos + dir.normalized * r, 6, 0.09f * orb.radius, s);
                Glow(0.035f * fade + 0.01f, fade);
            }
        }
        // 连锁和命中的电弧
        foreach (var arc in _arcs)
        {
            float fade = 1f - arc.t;
            Jag(arc.a, arc.b, Mathf.Clamp(Mathf.CeilToInt(Vector3.Distance(arc.a, arc.b) / 0.12f), 3, 10), 0.07f, arc.seed + tick * 3);
            Glow(0.03f * (0.5f + 0.5f * fade), fade);
        }
        _fx.Clear();
        _fx.SetVertices(_v);
        _fx.SetColors(_c);
        _fx.SetUVs(0, _uv);
        _fx.SetUVs(1, _k);
        _fx.SetTriangles(_t, 0, false);
        _fx.bounds = new Bounds(transform.position, Vector3.one * 60f);
    }

    /// <summary>
    /// 提示线和指示圈：按现在的拉力算出箭会走的抛物线（不算吸附），画成一串往前流的短线；
    /// 线的尽头画指示圈 —— 外圈在箭成形之后变亮变白，里面那段弧是拉了几成；指着敌人时圈套在它身上。
    /// </summary>
    void DrawAim(float pull, bool ready)
    {
        Vector3 pos = LaunchPoint, vel = transform.forward * SpeedFor(pull);
        const float step = 0.025f;
        Vector3 normal = Vector3.up;
        string what = "";
        bool hit = false;
        Minion target = null;
        float flow = Mathf.Repeat(Time.time * 2.5f, 1f);
        float alpha = ready ? 0.75f : 0.35f;
        for (int i = 0; i < 70 && !hit; i++)
        {
            vel += Vector3.down * (gravity * step);
            Vector3 next = pos + vel * step;
            bool surface = HitSurface(pos, next, out float ks, out Vector3 n, out string w);
            Minion m = HitMinion(pos, next, out float km);
            if (m != null && (!surface || km <= ks))
            {
                next = Vector3.Lerp(pos, next, km);
                target = m;
                what = m.Friendly ? "ally" : "enemy";
                hit = true;
            }
            else if (surface)
            {
                next = Vector3.Lerp(pos, next, ks);
                normal = n;
                what = w;
                hit = true;
            }
            // 每两小段画一段，整串往前流；越远越淡
            if (((i + (flow < 0.5f ? 0 : 1)) & 1) == 0)
            {
                Line(pos, next);
                Ribbon(0.012f, 0.012f, ready ? Core : Violet, alpha * Mathf.Lerp(1f, 0.45f, i / 70f), alpha * Mathf.Lerp(1f, 0.45f, i / 70f));
            }
            pos = next;
        }
        if (!hit)
            return;
        HasAim = true;
        AimPoint = pos;
        AimWhat = what;
        Vector3 eye = _cam != null ? _cam.transform.position : pos + Vector3.up;
        Vector3 center = pos + normal * 0.01f;
        if (target != null)
        {
            // 指着小人：圈立起来对着玩家，套在它身上
            center = target.BodyCenter;
            normal = (eye - center).normalized;
        }
        Color outer = ready ? (what == "enemy" ? Core : Violet) : Violet;
        float r = what == "enemy" ? 0.16f : 0.11f;
        Ring(center, normal, r, 0.02f, outer, ready ? 1f : 0.4f, 1f);
        Ring(center, normal, r * 0.62f, 0.022f, Core, 0.9f, Mathf.Clamp01(pull));
    }
}
