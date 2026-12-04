using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 石之锤（设计文档 §12.10；用户 2026-11-23 定的规则）。夜市里买，买下后悬在球原来的位置。
///
/// 握：只能握在柄上，按住握键才拿着，松开悬在原地；左右手都行。握着时柄顺着手柄指的方向往前伸，砸击面朝下。
/// 挥击：锤头够快地碰到小人 —— 敌人被打飞（伤害、飞多远随速度涨）；雇佣兵不掉血，但被打倒在地。
/// 砸：锤头够快地撞上任何表面（地板、桌面柜顶、墙、矿车）—— 撞击点扩出一圈冲击波，圈里的东西都受影响，
///     影响按 (1 − 距离/半径)² 递减：
///       敌人  受伤、被掀开、晕一会儿；
///       雇佣兵 不掉血，晕一会儿；
///       墙    和法术一样会裂、会碎（用户：可以砸墙）；
///       矿车  一晃，震出几枚金币；锤头直接砸在矿车上震得更多（用户：会打到矿车和金币）。
/// 速度有上限（<see cref="fullSpeed"/>）：再快伤害也不涨，不鼓励在房间里全力抡。
/// 锤身的发光纹：平时微亮，挥得越快越亮；砸过之后暗下去，冷却好了再亮回来（不另做冷却条）。
///
/// 这个物体自己的坐标：+z 顺着柄指向锤头，砸击面朝 −y，尖的那头朝 +y，原点在手握的地方。
/// </summary>
public class StoneHammer : MonoBehaviour
{
    static readonly List<StoneHammer> s_All = new();
    public static IReadOnlyList<StoneHammer> All => s_All;

    public static StoneHammer HeldIn(bool left)
    {
        foreach (var h in s_All)
            if (h.Held && h.leftHand == left)
                return h;
        return null;
    }

    /// <summary>拳心是不是正靠在某把悬着的锤子的柄上。</summary>
    public static bool NearGrip(Vector3 palm)
    {
        foreach (var h in s_All)
            if (h.owned && !h.Held && DistanceToSegment(palm, h.transform.TransformPoint(h.gripA), h.transform.TransformPoint(h.gripB)) <= h.grabRadius)
                return true;
        return false;
    }

    [Header("模型")]
    public GameObject model;
    public Material bodyMaterial, waveMaterial;

    [Header("归属")]
    public bool owned;
    public int price = 25;

    [Header("握持")]
    [Tooltip("柄上能握的一段（锤子自己的坐标）。握住时拳心在原点。")]
    public Vector3 gripA = new Vector3(0f, 0f, -0.11f), gripB = new Vector3(0f, 0f, 0.16f);
    public float grabRadius = 0.11f;
    [Tooltip("握着时锤子相对手柄的朝向。")]
    // 握持的朝向（用户 2026-11-24）：道具的握把要和手柄的握把重合。按 PICO 手柄的模型量，手柄的握把（拳头握成的筒）
    // 比手柄"朝前"的方向上仰大约 22°，朝大拇指那头。
    // 锤柄（+z）上仰 22°：柄顺着手柄的握把，锤头在大拇指那头，砸击面朝拳头前面。
    public Vector3 holdEuler = new Vector3(-22f, 0f, 0f);
    public float floatRange = 0.012f, floatSpeed = 1.0f, floatSpin = 12f;

    [Header("锤头")]
    [Tooltip("锤头的中心和半边长（锤子自己的坐标）：x 厚、y 砸击面到尖头、z 沿柄的方向。")]
    public Vector3 headCenter = new Vector3(0f, 0f, 0.405f);
    public Vector3 headHalf = new Vector3(0.105f, 0.214f, 0.105f);

    [Header("挥击")]
    [Tooltip("锤头多快才算打中（米/秒）；到 fullSpeed 伤害封顶。")]
    public float hitSpeed = 1.3f, fullSpeed = 4.5f;
    public float hitDamageMin = 8f, hitDamageMax = 30f;
    [Tooltip("打飞的速度 = 锤头速度 × 这个数。")]
    public float hitThrow = 1.25f;
    [Tooltip("小人的身体当成多大的球（米）。")]
    public float minionRadius = 0.12f;
    [Tooltip("雇佣兵被直接打到：倒地多久、滑出去多远。")]
    public float allyDownSeconds = 1.6f, allyKnock = 0.5f;

    [Header("砸")]
    [Tooltip("锤头朝表面的速度多快才算砸（米/秒）。")]
    public float slamSpeed = 1.5f;
    [Tooltip("冲击波半径（米）：跟着锤头撞上表面那一下的速度变，最轻的一砸（slamSpeed）到最重的一砸（fullSpeed）。")]
    public float waveRadiusMin = 0.4f, waveRadiusMax = 1.8f;
    public float waveDamage = 22f, waveStun = 2.2f, waveKnock = 0.9f, allyStun = 1.6f;
    [Tooltip("对墙的冲击：峰值伤害（碎块强度是 25）和范围 σ（米），最重的一砸。")]
    public float wallPeak = 42f, wallSigma = 0.32f;
    [Tooltip("直接砸在矿车上震出几枚金币；冲击波扫到矿车时最多震出几枚。")]
    public int wagonDirectSpill = 4, wagonWaveSpill = 2;
    public float slamCooldown = 0.7f, waveSeconds = 0.5f;

    [Header("震动（用户 2026-11-24）")]
    [Tooltip("击中那一下：满强度，持续多少秒（最轻的一下到最重的一下）。要短，长了就成了嗡嗡声。")]
    public Vector2 impactSeconds = new Vector2(0.08f, 0.12f);
    [Tooltip("震动的频率（Hz，50–500）：击中那一下要脆（高），石爆的余震要闷（低），挥动的轻震居中。")]
    public int impactHz = 300, rumbleHz = 60, swingHz = 150;
    [Tooltip("击中之后静默多少秒（不发挥动的轻震）。")]
    public float impactQuiet = 0.25f;
    [Tooltip("石爆的余震：击中那一下之后隔多久开始、震多久、强度从多少降到多少。")]
    public float rumbleDelay = 0.04f, rumbleSeconds = 0.5f;
    public Vector2 rumbleAmp = new Vector2(0.75f, 0.15f);
    [Tooltip("挥动时的轻震最强多少（全速时）。用户 2026-11-24：保留。比击中那一下弱得多，击中才显得出来；0 = 不震。")]
    public float swingBuzz = 0.2f;

    [Header("石爆（砸得够重，用户 2026-11-24）")]
    [Tooltip("石头炸开的特效（PixPlays 的 EarthBlast）。")]
    public PixPlays.ElementalVFX.BaseVfx blastPrefab;
    [Tooltip("锤头朝表面的速度超过这个数（米/秒）才有石爆。")]
    public float blastSpeed = 3.2f;
    [Tooltip("石爆的范围（米）：刚过门槛到最重的一砸。特效画多大、伤害打多远都是它。")]
    public float blastRadiusMin = 0.6f, blastRadiusMax = 1.0f;
    [Tooltip("特效的 Radius 参数 = 范围 × 这个数。2 的时候石刺炸开的圈半径大约是范围的 0.85 倍（编辑器里量的）。")]
    public float blastVfxScale = 2f;
    [Tooltip("范围里的敌人：伤害（不随距离衰减；用户 2026-11-24：刚好打死一个满血的普通小人，普通小人 20 血，大块头 60）、被掀开多远、倒地多久。雇佣兵不掉血，晕 allyStun 秒。")]
    public float blastDamage = 20f, blastKnock = 1.1f, blastStun = 2.4f;
    public int Blasts { get; private set; }
    /// <summary>上一次砸有没有石爆、范围多大（测试用）。</summary>
    public float LastBlastRadius { get; private set; }

    public bool leftHand;
    public bool Held { get; private set; }
    public int Slams { get; private set; }
    public int Hits { get; private set; }
    /// <summary>上一次砸的力度 0–1、半径（测试用）。</summary>
    public float LastPower { get; private set; }
    public float LastRadius { get; private set; }
    public string LastSurface { get; private set; } = "";
    public Vector3 HeadPosition => transform.TransformPoint(headCenter);
    /// <summary>测试用：直接给锤头一个速度（世界坐标），代替从位置算出来的。</summary>
    [System.NonSerialized] public Vector3? VelocityOverride;

    Transform _visual;
    Material _bodyInstance;
    MinionDirector _director;
    BreakableWall[] _walls = new BreakableWall[0];
    float _wallsAt = -10f, _floatTime, _floatYaw, _cool, _glow;
    Vector3 _floatCenter, _lastHead, _velocity;
    bool _hasLast, _touching;
    readonly Dictionary<Minion, float> _recent = new();
    readonly List<Minion> _tmp = new();
    readonly Collider[] _overlap = new Collider[16];
    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    // 冲击波：一圈贴在表面上往外扩的光环
    class Wave { public GameObject go; public Mesh mesh; public float t, radius; public Vector3 normal; }
    readonly List<Wave> _waves = new();

    void Awake()
    {
        s_All.Add(this);
        _director = FindFirstObjectByType<MinionDirector>();
        _visual = new GameObject("Visual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 导出的模型：+y 顺着柄朝锤头，砸击面朝 +z（转半圈之后）。转成柄朝 +z、砸击面朝 −y
            var m = Instantiate(model, _visual, false);
            m.name = "Model";
            m.transform.localRotation = Quaternion.Euler(0f, 0f, 180f) * Quaternion.Euler(90f, 0f, 0f) * Quaternion.Euler(0f, 180f, 0f);
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (bodyMaterial != null)
                {
                    if (_bodyInstance == null)
                        _bodyInstance = new Material(bodyMaterial) { name = bodyMaterial.name + " (hammer)" };
                    r.sharedMaterial = _bodyInstance;
                }
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                Destroy(c);
        }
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
        foreach (var w in _waves)
            if (w.go != null) Destroy(w.go);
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

    /// <summary>悬着：柄竖着、锤头在上，慢慢转。原点（握的地方）在 _floatCenter 附近。</summary>
    void Float(float dt)
    {
        _floatTime += dt;
        _floatYaw += floatSpin * dt;
        var rot = Quaternion.Euler(0f, _floatYaw, 0f) * Quaternion.Euler(-90f, 0f, 0f);   // +z（柄朝锤头）朝上
        transform.SetPositionAndRotation(_floatCenter + Vector3.up * (Mathf.Sin(_floatTime * floatSpeed) * floatRange), rot);
    }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return Vector3.Distance(p, a + ab * k);
    }

    void PlaceInHand(ControllerHand.State s, bool left)
    {
        Quaternion rot = s.rotation * Quaternion.Euler(holdEuler);
        Vector3 palm = s.position + s.rotation * ControllerHandVisual.PalmOffset(left);
        transform.SetPositionAndRotation(palm, rot);
    }

    void Update()
    {
        float dt = Time.deltaTime;
        UpdateWaves(dt);
        if (!owned)
        {
            Held = false;
            if (_visual.gameObject.activeSelf) _visual.gameObject.SetActive(false);
            return;
        }
        if (!_visual.gameObject.activeSelf) _visual.gameObject.SetActive(true);
        bool tracked = false;
        if (Held)
        {
            var hand = ControllerHand.Get(leftHand);
            var s = hand.Read();
            tracked = s.tracked || hand.Override.HasValue;
            if (tracked)
            {
                if (!s.gripDown)
                {
                    Held = false;
                    Sfx.Play("tool_release", transform.position);
                    // 松手：悬在原地，柄竖起来
                    BeginFloat(transform.position, transform.eulerAngles.y);
                }
                else
                    PlaceInHand(s, leftHand);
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
                if (DistanceToSegment(palm, transform.TransformPoint(gripA), transform.TransformPoint(gripB)) > grabRadius)
                    continue;
                leftHand = left;
                Held = true;
                tracked = true;
                hand.Haptic(0.5f, 0.05f);
                Sfx.Play("tool_grab", transform.position);
                PlaceInHand(hs, left);
                _hasLast = false;
                _touching = true;   // 刚拿到手：先别把"本来就挨着"当成一砸
            }
        }
        if (!Held)
        {
            Float(dt);
            _glow = Mathf.MoveTowards(_glow, 0.35f, dt * 2f);
            ApplyGlow();
            return;
        }

        // 锤头的速度
        Vector3 head = HeadPosition;
        if (_hasLast && dt > 1e-5f)
            _velocity = Vector3.Lerp(_velocity, (head - _lastHead) / dt, 0.6f);
        else
            _velocity = Vector3.zero;
        _lastHead = head;
        _hasLast = true;
        if (VelocityOverride.HasValue)
            _velocity = VelocityOverride.Value;
        float speed = _velocity.magnitude;
        if (_cool > 0f && _cool - dt <= 0f)
            Sfx.Play("hammer_ready", transform.position);
        _cool = Mathf.Max(0f, _cool - dt);
        // 挥起来的那一下"呜"：速度从慢到快越过门槛时响一次
        if (Held && speed > hitSpeed * 1.4f && _lastSpeed <= hitSpeed * 1.4f)
            Sfx.Play("hammer_swing", transform.position, Mathf.InverseLerp(hitSpeed, fullSpeed, speed) * 0.6f + 0.4f);
        _lastSpeed = speed;

        if (tracked && Time.timeScale > 0f)
        {
            HitMinions(speed);
            CheckSlam(speed);
            // 挥动时的轻震。击中的震动和它后面的静默期间不发
            // （新的一次震动会把正在震的那次顶掉，用户 2026-11-24：击中的震动没有生效，就是被每帧的轻震顶掉的）
            if (swingBuzz > 0f && speed > hitSpeed && Time.unscaledTime >= _impactUntil)
                ControllerHand.Get(leftHand).Haptic(swingBuzz * Mathf.InverseLerp(hitSpeed, fullSpeed, speed), 0.02f, swingHz);
        }
        // 石爆的余震：击中的那一下之后，石头炸开的这段时间手柄跟着震，由强到弱
        float now = Time.unscaledTime;
        if (Time.timeScale > 0f && now >= _rumbleFrom && now < _rumbleUntil)
        {
            float u = Mathf.InverseLerp(_rumbleFrom, _rumbleUntil, now);
            ControllerHand.Get(leftHand).Haptic(Mathf.Lerp(rumbleAmp.x, rumbleAmp.y, u), 0.05f, rumbleHz);
            Rumbles++;
        }

        // 发光纹：冷却中暗；否则平时微亮，越快越亮
        float want = _cool > 0f ? 0.08f : Mathf.Lerp(0.5f, 2.2f, Mathf.InverseLerp(hitSpeed * 0.5f, fullSpeed, speed));
        _glow = Mathf.MoveTowards(_glow, want, dt * (want > _glow ? 12f : 3f));
        ApplyGlow();
    }

    float _impactUntil, _rumbleFrom = -1f, _rumbleUntil = -1f;
    /// <summary>上一次击中的震动：强度、多久；石爆的余震一共发了几帧（测试用）。</summary>
    public float LastImpactAmp { get; private set; }
    public float LastImpactSeconds { get; private set; }
    public int Rumbles { get; private set; }

    /// <summary>
    /// 击中的那一下：一次短促的满强度震动（用户 2026-11-24），之后静默 impactQuiet 秒，不让别的震动把它糊掉。
    /// rumble：这一下之后接石爆的余震（石头炸开的时候震）。
    /// </summary>
    void Impact(float seconds, bool rumble)
    {
        float now = Time.unscaledTime;
        _impactUntil = now + seconds + impactQuiet;
        LastImpactAmp = 1f;
        LastImpactSeconds = seconds;
        ControllerHand.Get(leftHand).Haptic(1f, seconds, impactHz);
        if (rumble)
        {
            _rumbleFrom = now + seconds + rumbleDelay;
            _rumbleUntil = _rumbleFrom + rumbleSeconds;
        }
        else if (now < _rumbleUntil)
            _rumbleFrom = Mathf.Max(_rumbleFrom, now + seconds + rumbleDelay);   // 余震中又打中一下：让这一下先震完
    }

    void ApplyGlow()
    {
        if (_bodyInstance != null)
            _bodyInstance.SetColor(EmissionId, Color.white * _glow);
    }

    /// <summary>锤头的方盒子里离 p 最近的点（世界坐标）。</summary>
    Vector3 ClosestOnHead(Vector3 p)
    {
        Vector3 l = transform.InverseTransformPoint(p) - headCenter;
        l = new Vector3(Mathf.Clamp(l.x, -headHalf.x, headHalf.x), Mathf.Clamp(l.y, -headHalf.y, headHalf.y), Mathf.Clamp(l.z, -headHalf.z, headHalf.z));
        return transform.TransformPoint(l + headCenter);
    }

    float Power(float speed, float from) => Mathf.InverseLerp(from, fullSpeed, Mathf.Min(speed, fullSpeed));

    void HitMinions(float speed)
    {
        if (_director == null || speed < hitSpeed)
            return;
        float now = Time.time;
        _tmp.Clear();
        foreach (var m in _director.Active)
            _tmp.Add(m);
        foreach (var m in _tmp)
        {
            if (m == null || m.Dead || m.Held)
                continue;
            if (_recent.TryGetValue(m, out float until) && now < until)
                continue;
            Vector3 c = m.BodyCenter;
            if (Vector3.Distance(ClosestOnHead(c), c) > minionRadius)
                continue;
            _recent[m] = now + 0.5f;
            Hits++;
            float p = Power(speed, hitSpeed);
            Vector3 v = Vector3.ClampMagnitude(_velocity, fullSpeed);
            if (m.Friendly)
            {
                // 雇佣兵：不掉血，直接打到的被打倒
                Vector3 away = _director.Room.InverseTransformVector(v);
                m.Knockdown(0f, new Vector2(away.x, away.z), allyKnock, allyDownSeconds);
            }
            else
                m.Punch(v * hitThrow, Mathf.Lerp(hitDamageMin, hitDamageMax, p));
            BombFx.Puff(c, 0.12f, new Color(0.72f, 0.70f, 0.68f));
            Sfx.Play("hammer_hit", c);
            // 打中了：重重震一下（用户 2026-11-24：击中的震动要更强）
            Impact(impactSeconds.x, false);
        }
    }

    /// <summary>锤头碰到了什么表面：返回碰到的点、表面的法线、是什么。没碰到返回 false。</summary>
    bool FindContact(out Vector3 point, out Vector3 normal, out string what, out bool wagon)
    {
        point = default; normal = Vector3.up; what = ""; wagon = false;
        if (_director == null || _director.track == null)
            return false;
        // 墙、矿车：有碰撞体的，用锤头的盒子去碰
        int mask = (SpellLayers.RoomSurface >= 0 ? 1 << SpellLayers.RoomSurface : 0) | 1;   // 墙的碎块 + Default（矿车、车站）
        int n = Physics.OverlapBoxNonAlloc(HeadPosition, headHalf, _overlap, transform.rotation, mask, QueryTriggerInteraction.Ignore);
        Vector3 head = HeadPosition;
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var c = _overlap[i];
            if (c == null || c.transform.IsChildOf(transform))
                continue;
            bool isWall = c.GetComponentInParent<BreakableWall>() != null;
            var w = _director.Wagon;
            bool isWagon = !isWall && w != null && c.transform.IsChildOf(w.transform);
            if (!isWall && !isWagon)
                continue;
            Vector3 cp = c is MeshCollider mc && !mc.convex ? c.bounds.ClosestPoint(head) : c.ClosestPoint(head);
            float d = (cp - head).sqrMagnitude;
            if (d >= best)
                continue;
            best = d;
            point = cp;
            wagon = isWagon;
            what = isWagon ? "wagon" : "wall";
            normal = isWall ? c.GetComponentInParent<BreakableWall>().Inward : (head - cp).sqrMagnitude > 1e-6f ? (head - cp).normalized : Vector3.up;
        }
        if (best < float.MaxValue)
            return true;
        // 地板、家具的顶面：按房间的布局算（它们没有碰撞体）。看锤头盒子最低的那个角
        float lowest = float.MaxValue;
        Vector3 low = head;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = transform.TransformPoint(headCenter + new Vector3((i & 1) == 0 ? -headHalf.x : headHalf.x, (i & 2) == 0 ? -headHalf.y : headHalf.y, (i & 4) == 0 ? -headHalf.z : headHalf.z));
            float h = _director.Room.InverseTransformPoint(corner).y - _director.FloorY;   // 离地板多高（可以是负的）
            if (h < lowest) { lowest = h; low = corner; }
        }
        float top = _director.FurnitureTopUnder(_director.ToRoom(low), 0.02f);   // 这个点下面的家具顶面离地多高（没有是 0）
        float above = _director.Room.InverseTransformPoint(low).y - _director.FloorY - top;
        if (above > 0.012f)
            return false;
        point = low - _director.Room.up * above;
        normal = _director.Room.up;
        what = top > 0.02f ? "furniture" : "floor";
        return true;
    }

    void CheckSlam(float speed)
    {
        bool touching = FindContact(out Vector3 point, out Vector3 normal, out string what, out bool wagon);
        bool began = touching && !_touching;
        _touching = touching;
        if (!began || _cool > 0f)
            return;
        float into = Vector3.Dot(_velocity, -normal);
        if (into < slamSpeed)
            return;
        Slam(point, normal, Power(into, slamSpeed), what, wagon);
    }

    float _lastSpeed;

    /// <summary>在 point 砸了一下（测试也直接调）：冲击波，圈里的敌人、雇佣兵、墙、矿车都受影响。</summary>
    public void Slam(Vector3 point, Vector3 normal, float power, string what, bool directOnWagon)
    {
        Slams++;
        _cool = slamCooldown;
        LastPower = power;
        LastSurface = what;
        float radius = LastRadius = Mathf.Lerp(waveRadiusMin, waveRadiusMax, power);
        // 砸得够重：石头炸开，范围里的都挨一下
        float blastPower = Mathf.InverseLerp(slamSpeed, fullSpeed, blastSpeed);
        bool blast = power >= blastPower;
        float blastR = LastBlastRadius = blast ? Mathf.Lerp(blastRadiusMin, blastRadiusMax, Mathf.InverseLerp(blastPower, 1f, power)) : 0f;
        if (blast)
        {
            Blasts++;
            SpawnBlast(point, normal, blastR);
            Sfx.Play("stone_blast", point);
        }
        // 砸中了：一次短促的强震，越重稍长一点；有石爆的话后面接余震
        Impact(blast ? impactSeconds.y : Mathf.Lerp(impactSeconds.x, impactSeconds.y, power), blast);
        Sfx.Play("hammer_slam", point, Mathf.Lerp(0.5f, 1f, power));
        Sfx.Play("hammer_shockwave", point, Mathf.Lerp(0.4f, 1f, power));
        SpawnWave(point, normal, radius);
        BombFx.Puff(point + normal * 0.03f, Mathf.Lerp(0.12f, 0.22f, power), new Color(0.72f, 0.70f, 0.68f));
        if (_director == null)
            return;
        float strength = Mathf.Lerp(0.45f, 1f, power);
        // 小人：影响按 (1 − d/R)² 递减
        _tmp.Clear();
        foreach (var m in _director.Active)
            _tmp.Add(m);
        int touched = 0;
        foreach (var m in _tmp)
        {
            if (m == null || m.Dead || m.Held)
                continue;
            float d = Vector3.Distance(m.transform.position, point);
            bool inBlast = blast && d < blastR;
            if (d >= radius && !inBlast)
                continue;
            float f = d < radius ? (1f - d / radius) * (1f - d / radius) * strength : 0f;
            Vector3 awayW = Vector3.ProjectOnPlane(m.transform.position - point, _director.Room.up);
            if (awayW.sqrMagnitude < 1e-4f) awayW = Vector3.ProjectOnPlane(transform.forward, _director.Room.up);
            Vector3 awayR = _director.Room.InverseTransformVector(awayW.normalized);
            var away = new Vector2(awayR.x, awayR.z);
            touched++;
            if (m.Friendly)
            {
                // 雇佣兵：不掉血，被冲击波扫到的晕一会儿
                if (inBlast)
                    m.Stun(allyStun);
                else if (f > 0.05f)
                    m.Stun(allyStun * f);
                continue;
            }
            if (inBlast)
                m.Knockdown(Mathf.Max(blastDamage, waveDamage * f), away, Mathf.Max(blastKnock, waveKnock * f), Mathf.Max(blastStun, waveStun * f));
            else if (f > 0.3f)
                m.Knockdown(waveDamage * f, away, waveKnock * f, waveStun * f);
            else
            {
                m.ApplyHit(waveDamage * f, away);
                m.Stun(waveStun * f);
            }
        }
        // 墙：和法术一样的面积伤害，中心在砸的地方（砸在地板上离墙近也会波及墙脚）
        if (Time.unscaledTime - _wallsAt > 2f)
        {
            _wallsAt = Time.unscaledTime;
            _walls = FindObjectsByType<BreakableWall>(FindObjectsSortMode.None);
        }
        var impact = new SpellImpact(point, new WallDamageProfile(wallPeak * strength, wallSigma * Mathf.Lerp(0.7f, 1f, power)));
        foreach (var w in _walls)
            if (w != null && w.isActiveAndEnabled)
                w.TakeSpellImpact(impact);
        // 矿车：直接砸在车上震得多；冲击波扫到也会震一下
        var wagon = _director.Wagon;
        int spill = 0;
        if (directOnWagon)
            spill = Mathf.Max(1, Mathf.RoundToInt(wagonDirectSpill * strength));
        else if (wagon != null)
        {
            float d = Vector3.Distance(wagon.transform.position, point);
            if (d < radius)
                spill = Mathf.RoundToInt(wagonWaveSpill * (1f - d / radius) * (1f - d / radius) * strength + 0.35f);
        }
        if (directOnWagon || spill > 0)
            _director.ShakeWagon(spill);
        Debug.Log($"[StoneHammer] 砸在 {what}：力度 {power:F2}，冲击波半径 {radius:F2} m，{(blast ? $"石爆 {blastR:F2} m，" : "")}波及小人 {touched} 个，矿车震出 {spill} 枚");
    }

    // ---------------------------------------------------------------- 石爆的样子

    /// <summary>石头从 point 炸开，朝表面的外面（地板上朝上，墙上朝屋里）。</summary>
    void SpawnBlast(Vector3 point, Vector3 normal, float radius)
    {
        if (blastPrefab == null)
        {
            Debug.LogWarning("[StoneHammer] 石爆的特效预制体没有接上（blastPrefab 为空），这一下只有伤害没有画面。运行 CallMeMerlin/Setup Repair Gun", this);
            return;
        }
        var vfx = Instantiate(blastPrefab);
        // 特效自己按"地面朝上"摆；先随便给个水平方向，再整个绕撞击点转到表面的法线上
        Vector3 flat = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        vfx.Play(new PixPlays.ElementalVFX.VfxData(point, point + flat.normalized, 1.5f, radius * blastVfxScale));
        Quaternion tilt = Quaternion.FromToRotation(Vector3.up, normal);
        foreach (Transform child in vfx.transform)
        {
            child.position = point + tilt * (child.position - point);
            child.rotation = tilt * child.rotation;
        }
    }

    // ---------------------------------------------------------------- 冲击波的样子

    void SpawnWave(Vector3 point, Vector3 normal, float radius)
    {
        if (waveMaterial == null)
            return;
        var go = new GameObject("HammerWave");
        go.transform.SetPositionAndRotation(point + normal * 0.015f, Quaternion.LookRotation(normal));
        var mesh = new Mesh { name = "HammerWave" };
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = waveMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _waves.Add(new Wave { go = go, mesh = mesh, radius = radius, normal = normal });
    }

    readonly List<Vector3> _wv = new();
    readonly List<Color> _wc = new();
    readonly List<Vector3> _wuv = new();
    readonly List<Vector4> _wk = new();
    readonly List<int> _wt = new();

    void UpdateWaves(float dt)
    {
        for (int i = _waves.Count - 1; i >= 0; i--)
        {
            var w = _waves[i];
            w.t += dt / Mathf.Max(0.05f, waveSeconds);
            if (w.t >= 1f)
            {
                Destroy(w.mesh);
                Destroy(w.go);
                _waves.RemoveAt(i);
                continue;
            }
            // 一圈往外扩的环：先快后慢，越往外越淡越细
            float e = 1f - (1f - w.t) * (1f - w.t);
            float thick = Mathf.Clamp(w.radius / 1.2f, 0.45f, 1.4f);   // 小的一圈细，大的一圈粗
            float r = w.radius * e, width = Mathf.Lerp(0.30f, 0.10f, e) * thick, alpha = 1f - w.t * w.t;
            const int seg = 40;
            _wv.Clear(); _wc.Clear(); _wuv.Clear(); _wk.Clear(); _wt.Clear();
            for (int k = 0; k <= seg; k++)
            {
                float a = k * Mathf.PI * 2f / seg;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                _wv.Add(dir * Mathf.Max(0f, r - width)); _wv.Add(dir * (r + width * 0.3f));
                var col = new Color(1f, 1f, 1f, alpha);
                _wc.Add(col); _wc.Add(col);
                _wuv.Add(new Vector3(0f, 0f, 1f)); _wuv.Add(new Vector3(1f, 0f, 1f));
                var kind = new Vector4(1f, 0f, 0f, 0f);     // RepairBeam.shader 的"线"：中间亮、两边柔
                _wk.Add(kind); _wk.Add(kind);
                if (k < seg)
                {
                    int b = k * 2;
                    _wt.Add(b); _wt.Add(b + 1); _wt.Add(b + 3); _wt.Add(b); _wt.Add(b + 3); _wt.Add(b + 2);
                }
            }
            w.mesh.Clear();
            w.mesh.SetVertices(_wv);
            w.mesh.SetColors(_wc);
            w.mesh.SetUVs(0, _wuv);
            w.mesh.SetUVs(1, _wk);
            w.mesh.SetTriangles(_wt, 0, false);
            w.mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (w.radius * 2.5f));
        }
    }
}
