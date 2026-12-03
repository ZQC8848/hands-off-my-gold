using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 金币磁铁（用户 2026-11-24）。夜市里买，买下后悬在球原来的位置。
///
/// 握：握住 U 形的弯背，按住握键才拿着，松开悬在原地；左右手都行。握着时两个磁极朝拳头前面（手柄朝前时磁极朝前下方，正好对着地面）。
/// 吸：按住扳机，以两个磁极之间为中心撑开一个半透明的球（<see cref="growSeconds"/> 秒长到 <see cref="maxRadius"/>）。
///     球里的金币 —— 落在地上的、还在空中飞的（用户：空中的也吸）—— 飞到磁极之间贴成一团。
///     车里的、小偷手里的、玩家另一只手捏着的不吸；正落进车斗的也不吸（不然会把刚扔进车的又吸回来）。
///     一次最多 <see cref="capacity"/> 枚，满了球变色、不再吸。小偷预约了要去捡的金币照吸（玩家优先）。
/// 放：松开扳机（或者松手），球收起来，金币带着磁铁的速度自由落下 —— 在车斗上方松就落进车里（走金币自己的入车逻辑），在别处松就落回地上。
///
/// 球和东西相交的地方盖一层颜色（用户）：虚拟的东西（矿车、铁轨、小人、金币）用深度加模板，
/// 真实的地板和家具没有网格，按房间数据另画一遍只留球里的部分。见 MagnetField.shader。
///
/// 这个物体自己的坐标：+z 朝磁极，两条臂一上一下（±y），原点在手握的地方（弯背的中线）。
/// </summary>
public class CoinMagnet : MonoBehaviour
{
    static readonly List<CoinMagnet> s_All = new();
    public static IReadOnlyList<CoinMagnet> All => s_All;

    public static CoinMagnet HeldIn(bool left)
    {
        foreach (var m in s_All)
            if (m.Held && m.leftHand == left)
                return m;
        return null;
    }

    /// <summary>拳心是不是正靠在某块悬着的磁铁的弯背上。</summary>
    public static bool NearGrip(Vector3 palm)
    {
        foreach (var m in s_All)
            if (m.owned && !m.Held && Vector3.Distance(palm, m.transform.position) <= m.grabRadius)
                return true;
        return false;
    }

    [Header("模型")]
    public GameObject model;
    public Material bodyMaterial;
    [Tooltip("吸力范围的材质（CallMeMerlin/MagnetField）。运行时按它复制出壳、盖色、代理几份。")]
    public Material fieldMaterial;

    [Header("归属")]
    public bool owned;
    public int price = 30;

    [Header("握持")]
    [Tooltip("模型的原点在 U 形弯的圆心，弯背的中线在它后面这么远（米）：模型往前挪这么多，手就握在弯背上。")]
    public float bendRadius = 0.07f;
    public float grabRadius = 0.13f;
    [Tooltip("握着时磁铁相对手柄的朝向。弯背（±y）顺着手柄的握把（比手柄朝前的方向上仰约 22°），磁极朝拳头前面。")]
    public Vector3 holdEuler = new Vector3(68f, 0f, 0f);
    public float floatRange = 0.012f, floatSpeed = 1.0f, floatSpin = 14f;

    [Header("吸")]
    [Tooltip("球心（磁铁自己的坐标）：两个磁极之间、极面往前一点。")]
    public Vector3 focus = new Vector3(0f, 0f, 0.20f);
    public float maxRadius = 1.2f, growSeconds = 0.4f, shrinkSeconds = 0.18f;
    public int capacity = 30;
    [Tooltip("金币从被吸到贴上磁铁用多久（秒）。")]
    public float pullSeconds = 0.32f;
    [Tooltip("松手时金币除了磁铁的速度，再各自散开这么快（米/秒）。")]
    public float releaseScatter = 0.25f;

    [Header("球的样子")]
    // 透视画面里这些 alpha 同时会把真实世界压暗，人又常常站在球里面（满眼都是地板那一层）：填充要很淡，只有交界的那一圈亮
    public Color fieldColor = new Color(1f, 0.78f, 0.1f, 0.025f), fieldRim = new Color(1f, 0.86f, 0.35f, 0.38f);
    public Color coverColor = new Color(1f, 0.78f, 0.1f, 0.11f), coverEdge = new Color(1f, 0.9f, 0.45f, 0.7f);
    [Tooltip("吸满之后球的颜色。")]
    public Color fullColor = new Color(1f, 0.32f, 0.18f, 1f);

    public bool leftHand;
    public bool Held { get; private set; }
    /// <summary>球开着（扳机按着）。</summary>
    public bool FieldOn { get; private set; }
    public float Radius { get; private set; }
    public int StuckCount => _stuck.Count;
    /// <summary>一共吸过多少枚、放过多少枚（测试看）。</summary>
    public int Pulled { get; private set; }
    public int Dropped { get; private set; }
    public Vector3 FocusWorld => transform.TransformPoint(focus);

    class Stuck
    {
        public Coin coin;
        public int slot;
        public Vector3 fromPos, toPos;
        public Quaternion fromRot, toRot;
        public float t;
    }

    readonly List<Stuck> _stuck = new();
    readonly List<bool> _slotUsed = new();
    Transform _visual;
    MinionDirector _director;
    ToolOutline _outline;
    float _floatTime, _floatYaw;
    Vector3 _floatCenter, _lastFocus, _velocity;
    bool _hasLast;

    // 球：壳、记模板、盖色、清模板四份，加上地板和家具的代理
    Transform _field;
    Material _shell, _mark, _cover, _clear, _proxy;
    Mesh _proxyMesh;
    GameObject _proxyGo;
    static Mesh s_Sphere;
    static readonly int ColorId = Shader.PropertyToID("_Color"), EdgeId = Shader.PropertyToID("_EdgeColor"), ModeId = Shader.PropertyToID("_Mode");
    static readonly int CenterId = Shader.PropertyToID("_Center"), RadiusId = Shader.PropertyToID("_Radius"), AlphaId = Shader.PropertyToID("_Alpha");
    static readonly int CullId = Shader.PropertyToID("_Cull"), ZTestId = Shader.PropertyToID("_ZTest"), MaskId = Shader.PropertyToID("_ColorMask");
    static readonly int CompId = Shader.PropertyToID("_StencilComp"), PassId = Shader.PropertyToID("_StencilPass");

    void Awake()
    {
        s_All.Add(this);
        _director = FindFirstObjectByType<MinionDirector>();
        _visual = new GameObject("Visual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 导出的模型：磁极朝 +z，两条臂在 ±y，原点在弯的圆心
            var m = Instantiate(model, _visual, false);
            m.name = "Model";
            m.transform.localPosition = new Vector3(0f, 0f, bendRadius);
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                if (bodyMaterial != null) r.sharedMaterial = bodyMaterial;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                Destroy(c);
        }
        _visual.gameObject.SetActive(owned);
        if (owned)
            BeginFloat(transform.position, transform.eulerAngles.y);
    }

    void OnDestroy()
    {
        ReleaseAll(Vector3.zero);
        _outline?.Dispose();
        s_All.Remove(this);
        foreach (var m in new[] { _shell, _mark, _cover, _clear, _proxy })
            if (m != null) Destroy(m);
        if (_field != null) Destroy(_field.gameObject);
        if (_proxyGo != null) Destroy(_proxyGo);
        if (_proxyMesh != null) Destroy(_proxyMesh);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_All.Clear();

    /// <summary>悬着没人拿时：金色透视描边（和别的道具一样）。</summary>
    void LateUpdate()
    {
        if (_outline == null && _visual != null)
            _outline = new ToolOutline(_visual);
        _outline?.Show(owned && !Held && _visual.gameObject.activeSelf);
    }

    public void Grant(Vector3 center, float yaw)
    {
        owned = true;
        Held = false;
        _visual.gameObject.SetActive(true);
        BeginFloat(center, yaw);
        Float(0f);
    }

    void BeginFloat(Vector3 at, float yaw)
    {
        _floatCenter = at;
        _floatYaw = yaw;
        _floatTime = 0f;
        _hasLast = false;
    }

    /// <summary>悬着：磁极朝上（一个立着的 U），慢慢转。</summary>
    void Float(float dt)
    {
        _floatTime += dt;
        _floatYaw += floatSpin * dt;
        var rot = Quaternion.Euler(0f, _floatYaw, 0f) * Quaternion.Euler(-90f, 0f, 0f);
        // 握的地方在弯背上：悬着时让整块磁铁的中间在 _floatCenter
        Vector3 mid = rot * new Vector3(0f, 0f, bendRadius + 0.03f);
        transform.SetPositionAndRotation(_floatCenter - mid + Vector3.up * (Mathf.Sin(_floatTime * floatSpeed) * floatRange), rot);
    }

    void PlaceInHand(ControllerHand.State s, bool left)
    {
        Vector3 palm = s.position + s.rotation * ControllerHandVisual.PalmOffset(left);
        transform.SetPositionAndRotation(palm, s.rotation * Quaternion.Euler(holdEuler));
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (!owned)
        {
            Held = false;
            if (_visual.gameObject.activeSelf) _visual.gameObject.SetActive(false);
            SetField(false, dt);
            ReleaseAll(Vector3.zero);
            return;
        }
        if (!_visual.gameObject.activeSelf) _visual.gameObject.SetActive(true);
        bool trigger = false;
        if (Held)
        {
            var hand = ControllerHand.Get(leftHand);
            var s = hand.Read();
            bool tracked = s.tracked || hand.Override.HasValue;
            if (tracked)
            {
                if (!s.gripDown)
                {
                    Held = false;
                    Sfx.Play("tool_release", transform.position);
                    Vector3 mid = transform.TransformPoint(new Vector3(0f, 0f, bendRadius + 0.03f));
                    BeginFloat(mid, transform.eulerAngles.y);
                }
                else
                {
                    PlaceInHand(s, leftHand);
                    trigger = s.triggerDown;
                }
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
                Vector3 palm = hs.position + hs.rotation * ControllerHandVisual.PalmOffset(left);
                if (Vector3.Distance(palm, transform.position) > grabRadius)
                    continue;
                leftHand = left;
                Held = true;
                hand.Haptic(0.5f, 0.05f);
                Sfx.Play("tool_grab", transform.position);
                PlaceInHand(hs, left);
                _hasLast = false;
            }
        }
        // 球心的速度（松手时金币带着它）
        Vector3 f = FocusWorld;
        if (_hasLast && dt > 1e-5f)
            _velocity = Vector3.Lerp(_velocity, (f - _lastFocus) / dt, 0.5f);
        else
            _velocity = Vector3.zero;
        _lastFocus = f;
        _hasLast = true;

        bool on = Held && trigger && Time.timeScale > 0f;
        if (!on && _stuck.Count > 0 && (FieldOn || !Held))
        {
            // 松开扳机，或者松手了：金币落下去
            int n = _stuck.Count;
            ReleaseAll(_velocity);
            if (n > 0) ControllerHand.Get(leftHand).Haptic(0.5f, 0.06f, 120);
            if (n > 0) Sfx.Play("magnet_drop", FocusWorld, Mathf.Lerp(0.5f, 1f, n / 10f));
        }
        Sfx.Hold(ref _fieldSfx, on, "magnet_loop", transform);
        SetField(on, dt);
        if (!Held)
        {
            Float(dt);
            return;
        }
        if (on)
            Attract();
        TickStuck(dt);
    }

    // ---------------------------------------------------------------- 吸、放

    void Attract()
    {
        if (_stuck.Count >= capacity)
            return;
        Vector3 c = FocusWorld;
        float r2 = Radius * Radius;
        var live = Coin.Live;
        int got = 0;
        for (int i = live.Count - 1; i >= 0 && _stuck.Count < capacity; i--)
        {
            var coin = live[i];
            if (coin == null || (coin.State != CoinState.Loose && coin.State != CoinState.Flying) || coin.Holder != null)
                continue;
            Vector3 p = coin.transform.position;
            if ((p - c).sqrMagnitude > r2 || InAnyBin(p))
                continue;
            int slot = FreeSlot();
            coin.Hold(this, transform);
            var s = new Stuck
            {
                coin = coin, slot = slot,
                fromPos = coin.transform.localPosition, fromRot = coin.transform.localRotation,
                toPos = focus + SlotOffset(slot), toRot = Random.rotationUniform,
            };
            _stuck.Add(s);
            Pulled++;
            got++;
        }
        if (got > 0 && _stuck.Count >= capacity)
            Sfx.Play("magnet_full", FocusWorld);
        if (got > 0)
            ControllerHand.Get(leftHand).Haptic(_stuck.Count >= capacity ? 0.7f : 0.35f, _stuck.Count >= capacity ? 0.06f : 0.02f, 220);
    }

    static bool InAnyBin(Vector3 p)
    {
        foreach (var w in WagonCoins.All)
            if (w != null && w.Wagon != null && w.Wagon.InBin(p, 0.5f))
                return true;
        return false;
    }

    int FreeSlot()
    {
        for (int i = 0; i < _slotUsed.Count; i++)
            if (!_slotUsed[i]) { _slotUsed[i] = true; return i; }
        _slotUsed.Add(true);
        return _slotUsed.Count - 1;
    }

    /// <summary>第 i 枚金币在那一团里的位置：从中间往外一圈圈螺旋着排（黄金角），团的大小随数量的立方根涨。</summary>
    static Vector3 SlotOffset(int i)
    {
        if (i == 0)
            return Vector3.zero;
        float y = 1f - 2f * ((i * 0.6180339f) % 1f), ring = Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)), a = i * 2.3999632f;
        return new Vector3(Mathf.Cos(a) * ring, y, Mathf.Sin(a) * ring) * (0.046f * Mathf.Pow(i, 1f / 3f));
    }

    void TickStuck(float dt)
    {
        for (int i = _stuck.Count - 1; i >= 0; i--)
        {
            var s = _stuck[i];
            // 重新开局把金币都回收了、或者被别的东西拿走了：不再管它
            if (s.coin == null || s.coin.State != CoinState.Held || !ReferenceEquals(s.coin.Holder, this))
            {
                _slotUsed[s.slot] = false;
                _stuck.RemoveAt(i);
                continue;
            }
            if (s.t >= 1f)
                continue;
            s.t = Mathf.Min(1f, s.t + dt / Mathf.Max(0.01f, pullSeconds));
            if (s.t >= 1f)
                Sfx.Play("magnet_coin_snap", s.coin.transform.position, 1f, 1f + Mathf.Min(_stuck.Count, 30) * 0.015f);
            float u = s.t * s.t * (3f - 2f * s.t);
            s.coin.transform.localPosition = Vector3.Lerp(s.fromPos, s.toPos, u);
            s.coin.transform.localRotation = Quaternion.Slerp(s.fromRot, s.toRot, u);
        }
    }

    void ReleaseAll(Vector3 velocity)
    {
        foreach (var s in _stuck)
        {
            if (s.coin == null || s.coin.State != CoinState.Held || !ReferenceEquals(s.coin.Holder, this))
                continue;
            s.coin.Release(velocity + Random.insideUnitSphere * releaseScatter, Random.insideUnitSphere * 6f);
            Dropped++;
        }
        _stuck.Clear();
        _slotUsed.Clear();
    }

    // ---------------------------------------------------------------- 球

    SfxLoop _fieldSfx;

    void SetField(bool on, float dt)
    {
        if (!on && FieldOn)
            Sfx.Play("magnet_off", FocusWorld);
        if (on && !FieldOn)
        {
            BuildProxy();
            Sfx.Play("magnet_on", FocusWorld);
        }
        FieldOn = on;
        Radius = on ? Mathf.MoveTowards(Radius, maxRadius, maxRadius / Mathf.Max(0.01f, growSeconds) * dt)
                    : Mathf.MoveTowards(Radius, 0f, maxRadius / Mathf.Max(0.01f, shrinkSeconds) * Time.unscaledDeltaTime);
        if (Radius <= 0.001f || fieldMaterial == null)
        {
            if (_field != null && _field.gameObject.activeSelf) _field.gameObject.SetActive(false);
            if (_proxyGo != null && _proxyGo.activeSelf) _proxyGo.SetActive(false);
            return;
        }
        if (_field == null)
            BuildField();
        Vector3 c = FocusWorld;
        _field.gameObject.SetActive(true);
        _field.SetPositionAndRotation(c, Quaternion.identity);
        _field.localScale = Vector3.one * (Radius * 2f);   // 球的网格半径 0.5
        bool full = _stuck.Count >= capacity;
        float fade = Mathf.Clamp01(Radius / (maxRadius * 0.25f));
        Color tint(Color normal) => full ? new Color(fullColor.r, fullColor.g, fullColor.b, normal.a) : normal;
        _shell.SetColor(ColorId, tint(fieldColor));
        _shell.SetColor(EdgeId, tint(fieldRim));
        _shell.SetFloat(AlphaId, fade);
        _cover.SetColor(ColorId, tint(coverColor));
        _cover.SetFloat(AlphaId, fade);
        // 人在球里还是球外，盖色的画法不一样（见 MagnetField.shader）
        var cam = Camera.main;
        bool inside = cam == null || Vector3.Distance(cam.transform.position, c) < Radius + 0.2f;
        _cover.SetFloat(CullId, (float)(inside ? CullMode.Front : CullMode.Back));
        _cover.SetFloat(ZTestId, (float)(inside ? CompareFunction.Greater : CompareFunction.LessEqual));
        _cover.SetFloat(CompId, (float)(inside ? CompareFunction.Always : CompareFunction.Equal));
        if (_proxyGo != null)
        {
            _proxyGo.SetActive(true);
            _proxy.SetVector(CenterId, c);
            _proxy.SetFloat(RadiusId, Radius);
            _proxy.SetColor(ColorId, tint(coverColor));
            _proxy.SetColor(EdgeId, tint(coverEdge));
            _proxy.SetFloat(AlphaId, fade);
        }
    }

    Material Mat(string name, int queue, float mode, CullMode cull, CompareFunction ztest, CompareFunction comp, StencilOp pass, bool color)
    {
        var m = new Material(fieldMaterial) { name = name, renderQueue = queue };
        m.SetFloat(ModeId, mode);
        m.SetFloat(CullId, (float)cull);
        m.SetFloat(ZTestId, (float)ztest);
        m.SetFloat(CompId, (float)comp);
        m.SetFloat(PassId, (float)pass);
        m.SetFloat(MaskId, color ? 15f : 0f);
        return m;
    }

    void BuildField()
    {
        if (s_Sphere == null)
        {
            var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            s_Sphere = tmp.GetComponent<MeshFilter>().sharedMesh;
            Destroy(tmp);
        }
        _field = new GameObject("MagnetField").transform;
        // 顺序：代理（地板、家具）→ 记模板 → 盖色 → 清模板 → 壳
        _mark = Mat("MagnetMark", 3010, 1f, CullMode.Front, CompareFunction.Greater, CompareFunction.Always, StencilOp.Replace, false);
        _cover = Mat("MagnetCover", 3011, 1f, CullMode.Back, CompareFunction.LessEqual, CompareFunction.Equal, StencilOp.Keep, true);
        _clear = Mat("MagnetClear", 3012, 1f, CullMode.Off, CompareFunction.Always, CompareFunction.Always, StencilOp.Zero, false);
        _shell = Mat("MagnetShell", 3013, 0f, CullMode.Off, CompareFunction.LessEqual, CompareFunction.Always, StencilOp.Keep, true);
        foreach (var m in new[] { _mark, _cover, _clear, _shell })
        {
            var go = new GameObject(m.name);
            go.transform.SetParent(_field, false);
            go.AddComponent<MeshFilter>().sharedMesh = s_Sphere;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    /// <summary>真实的地板和家具（透视画面，没有网格）：按房间数据搭一份只用来盖色的网格。每次撑开球时重搭（房间可能调整过）。</summary>
    void BuildProxy()
    {
        if (fieldMaterial == null)
            return;
        if (_director == null) _director = FindFirstObjectByType<MinionDirector>();
        var layout = _director != null && _director.track != null ? _director.track.Room : null;
        if (layout == null)
            return;
        Transform room = _director.Room;
        var v = new List<Vector3>();
        var n = new List<Vector3>();
        var t = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            Vector3 nn = Vector3.Cross(b - a, d - a).normalized;
            n.Add(nn); n.Add(nn); n.Add(nn); n.Add(nn);
            t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
        Vector3 P(Vector2 p, float y) => room.TransformPoint(new Vector3(p.x, y, p.y));
        // 地板：一大块，比房间大也没关系（球外的部分被裁掉）。抬高 3 毫米，不和贴地的东西打架
        Vector2 mid = Vector2.zero;
        foreach (var p in layout.floor) mid += p;
        if (layout.floor.Count > 0) mid /= layout.floor.Count;
        float fy = layout.floorY + 0.003f, big = 30f;
        Quad(P(mid + new Vector2(-big, -big), fy), P(mid + new Vector2(-big, big), fy), P(mid + new Vector2(big, big), fy), P(mid + new Vector2(big, -big), fy));
        foreach (var box in layout.boxes)
        {
            if (box.kind == RoomLayout.BoxKind.Ignored)
                continue;
            Vector2 x = box.axisX * box.half.x, y = new Vector2(-box.axisX.y, box.axisX.x) * box.half.y;
            Vector2[] k = { box.center - x - y, box.center + x - y, box.center + x + y, box.center - x + y };
            float top = box.topY, bottom = Mathf.Max(layout.floorY, box.bottomY);
            Quad(P(k[0], top), P(k[3], top), P(k[2], top), P(k[1], top));
            for (int e = 0; e < 4; e++)
                Quad(P(k[e], bottom), P(k[e], top), P(k[(e + 1) % 4], top), P(k[(e + 1) % 4], bottom));
        }
        if (_proxyGo == null)
        {
            _proxyGo = new GameObject("MagnetProxy");
            _proxyMesh = new Mesh { name = "MagnetProxy" };
            _proxyGo.AddComponent<MeshFilter>().sharedMesh = _proxyMesh;
            _proxy = Mat("MagnetProxy", 3005, 2f, CullMode.Off, CompareFunction.LessEqual, CompareFunction.Always, StencilOp.Keep, true);
            var r = _proxyGo.AddComponent<MeshRenderer>();
            r.sharedMaterial = _proxy;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        _proxyMesh.Clear();
        _proxyMesh.SetVertices(v);
        _proxyMesh.SetNormals(n);
        _proxyMesh.SetTriangles(t, 0);
        _proxyMesh.RecalculateBounds();
    }
}
