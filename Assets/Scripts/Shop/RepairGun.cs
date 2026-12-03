using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 墙壁修复枪（设计文档 §12.7；用户 2026-11-23 定的做法）。夜市里买，买下后悬在球原来的位置。
///
/// 握：只能握在握把上 —— 手（拳心）靠近握把、按住握键才拿得起来，拿着的时候握把就在拳心里；左右手都行。松开握键枪悬在原地。
/// 用：扣住扳机，枪口投出一个四棱锥的扫描范围，落在墙上是一个矩形框。框里有洞就一块块补回去：
///     碎块从墙脚飞回原位（<see cref="BreakableWall.RepairOne"/>），洞从边上往中间收；有敌人正从洞里钻过的那几块先跳过。
///     补好的墙和新的一样，还能再被打破；谁打的洞都能补。没照到洞的时候光是暗的，不耗能量。
/// 能量：按补回去的面积扣（<see cref="capacity"/> 平方米，差不多够补完整个房间），只用枪侧面的表盘显示。
///     用完枪变成一团烟消失，要再用得再买。
/// 模型是 Blender 做的（Docs/art-pipeline/repair-gun/blender/），零件：Body、Glow（枪口的光）、Trigger（跟着真的扳机动）、
/// NeedleL / NeedleR（表盘指针）、AntennaBall（修的时候一跳一跳）。
///
/// 这个物体自己的坐标：+z 枪口朝前，+y 朝上，原点在机身底面中间（建模时的原点）。
/// </summary>
public class RepairGun : MonoBehaviour
{
    static readonly List<RepairGun> s_All = new();
    public static IReadOnlyList<RepairGun> All => s_All;

    /// <summary>这只手现在握着的修复枪（没有是 null）。握着枪的手不拿法杖、不抓小人、不捡金币。</summary>
    public static RepairGun HeldIn(bool left)
    {
        foreach (var g in s_All)
            if (g.Held && g.leftHand == left)
                return g;
        return null;
    }

    /// <summary>拳心是不是正靠在某把悬着的修复枪的握把上（这时按握键拿的是枪，不是旁边的法杖）。</summary>
    public static bool NearGrip(Vector3 palm)
    {
        foreach (var g in s_All)
            if (g.owned && !g.Held
                && DistanceToSegment(palm, g.transform.TransformPoint(g.gripTop), g.transform.TransformPoint(g.gripBottom)) <= g.grabRadius)
                return true;
        return false;
    }

    [Header("模型")]
    public GameObject model;
    public Material bodyMaterial, glowMaterial, beamMaterial;

    [Header("归属")]
    [Tooltip("是不是已经归玩家。没买的不出现；买下时 ShopGoods 调用 Grant。")]
    public bool owned;
    [Tooltip("商店里的价格（金币）。")]
    public int price = 25;

    [Header("握持")]
    [Tooltip("握把的两头（枪自己的坐标）：手靠近这一段才握得住，握住时拳心在这一段的中点。")]
    public Vector3 gripTop = new Vector3(0f, -0.012f, -0.052f), gripBottom = new Vector3(0f, -0.092f, -0.066f);
    [Tooltip("拳心离握把多近、按握键才握得住（米）。")]
    public float grabRadius = 0.11f;
    [Tooltip("握着时枪相对手柄的朝向。")]
    // 握持的朝向（用户 2026-11-24）：道具的握把要和手柄的握把重合。按 PICO 手柄的模型量，手柄的握把（拳头握成的筒）
    // 比手柄"朝前"的方向上仰大约 22°，朝大拇指那头。
    // 枪的握把比竖直前倾 10°，所以枪身朝下转 58°：握把落在手柄的握把上，枪口朝拳头前面。
    public Vector3 holdEuler = new Vector3(58f, 0f, 0f);
    public float floatRange = 0.012f, floatSpeed = 1.1f, floatSpin = 14f;

    [Header("扫描")]
    [Tooltip("枪口的位置和它半宽、半高（枪自己的坐标）。")]
    public Vector3 muzzle = new Vector3(0f, 0.035f, 0.112f);
    public Vector2 mouthHalf = new Vector2(0.040f, 0.013f);
    [Tooltip("四棱锥横向、纵向的半张角（度）和最远照多远（米）。")]
    public float halfAngleH = 20f, halfAngleV = 14f, range = 3.5f;
    [Tooltip("每秒补几块；一块从墙脚飞回原位用多久（秒）。")]
    public float piecesPerSecond = 12f, flySeconds = 0.35f;
    [Tooltip("敌人离一块碎块多近（水平距离，米）时这块先不补。")]
    public float enemyClearance = 0.7f;

    [Header("能量")]
    [Tooltip("一把枪一共能补多少平方米的墙。")]
    public float capacity = 30f;
    [Tooltip("指针的角度（度，从正上方起，朝枪口为正）：满、空。和模型上的刻度一致。")]
    public float fullAngle = 58f, emptyAngle = -58f;

    public bool leftHand;
    public bool Held { get; private set; }
    public bool Visible => owned;
    /// <summary>剩余能量 0–1。</summary>
    public float Energy { get; private set; } = 1f;
    /// <summary>这一帧在不在往墙上补东西（测试、提示用）。</summary>
    public bool Repairing { get; private set; }
    /// <summary>扣着扳机、光照着的那面墙（没有是 null）。</summary>
    public BreakableWall Target { get; private set; }
    public int PiecesRepaired { get; private set; }
    /// <summary>握把的中点（世界坐标）。</summary>
    public Vector3 GripCenter => transform.TransformPoint((gripTop + gripBottom) * 0.5f);
    public Vector3 MuzzlePosition => transform.TransformPoint(muzzle);

    Transform _visual, _trigger, _needleL, _needleR, _ball;
    MeshRenderer _glow;
    MaterialPropertyBlock _glowBlock;
    Vector3 _ballScale = Vector3.one;
    float _triggerAnim, _repairTimer, _floatTime, _beamLevel, _wallsAt = -10f;
    Vector3 _floatCenter;
    float _floatYaw;
    BreakableWall[] _walls = new BreakableWall[0];
    MinionDirector _director;
    readonly Vector2[] _quad = new Vector2[4];
    readonly Vector3[] _far = new Vector3[4];

    Mesh _beamMesh;
    GameObject _beam;
    readonly List<Vector3> _bv = new();
    readonly List<Color> _bc = new();
    readonly List<int> _bt = new();
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly Color k_Blue = new Color(0.30f, 0.85f, 1f, 1f);

    void Awake()
    {
        s_All.Add(this);
        BuildVisual();
        _director = FindFirstObjectByType<MinionDirector>();
        Show(owned);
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
        if (_beam != null) Destroy(_beam);
    }

    void BuildVisual()
    {
        _visual = new GameObject("Visual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 导出的模型枪口朝 -z：转半圈
            var m = Instantiate(model, _visual, false);
            m.name = "Model";
            m.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            foreach (var r in m.GetComponentsInChildren<MeshRenderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                bool glow = r.name == "Glow";
                if (glow) _glow = r;
                var mat = glow ? glowMaterial : bodyMaterial;
                if (mat != null) r.sharedMaterial = mat;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                Destroy(c);
            foreach (var t in m.GetComponentsInChildren<Transform>())
            {
                switch (t.name)
                {
                    case "Trigger": _trigger = t; break;
                    case "NeedleL": _needleL = t; break;
                    case "NeedleR": _needleR = t; break;
                    case "AntennaBall": _ball = t; _ballScale = t.localScale; break;
                }
            }
        }
        _glowBlock = new MaterialPropertyBlock();

        _beam = new GameObject("RepairBeam");
        _beamMesh = new Mesh { name = "RepairBeam" };
        _beamMesh.MarkDynamic();
        _beam.AddComponent<MeshFilter>().sharedMesh = _beamMesh;
        var br = _beam.AddComponent<MeshRenderer>();
        br.sharedMaterial = beamMaterial;
        br.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        br.receiveShadows = false;
        _beam.SetActive(false);
    }

    void Show(bool on)
    {
        if (_visual != null && _visual.gameObject.activeSelf != on)
            _visual.gameObject.SetActive(on);
        if (!on && _beam != null && _beam.activeSelf)
            _beam.SetActive(false);
    }

    /// <summary>商店里买下了：归玩家，能量加满，悬在指定的位置等玩家握住握把。</summary>
    public void Grant(Vector3 center, float yaw)
    {
        owned = true;
        Held = false;
        Energy = 1f;
        PiecesRepaired = 0;
        Show(true);
        // center 是球心：枪的原点在机身底面，往下挪一点让整把枪的中间在球心
        BeginFloat(center + Vector3.down * 0.0f, yaw);
        Float(0f);
    }

    void BeginFloat(Vector3 at, float yaw)
    {
        _floatCenter = at;
        _floatYaw = yaw;
        _floatTime = 0f;
    }

    /// <summary>悬着：竖直放正，慢慢转、小幅度上下飘（握把一直朝下，好找）。</summary>
    void Float(float dt)
    {
        _floatTime += dt;
        _floatYaw += floatSpin * dt;
        float t = _floatTime * floatSpeed;
        transform.SetPositionAndRotation(_floatCenter + Vector3.up * (Mathf.Sin(t) * floatRange), Quaternion.Euler(0f, _floatYaw, 0f));
    }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float k = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
        return Vector3.Distance(p, a + ab * k);
    }

    /// <summary>手柄的位姿 → 枪的位姿：握把的中点落在拳心。</summary>
    void PlaceInHand(ControllerHand.State s, bool left)
    {
        Quaternion rot = s.rotation * Quaternion.Euler(holdEuler);
        Vector3 palm = s.position + s.rotation * ControllerHandVisual.PalmOffset(left);
        transform.SetPositionAndRotation(palm - rot * ((gripTop + gripBottom) * 0.5f), rot);
    }

    void Update()
    {
        Repairing = false;
        if (!owned)
        {
            Held = false;
            Target = null;
            Show(false);
            return;
        }
        Show(true);
        float dt = Time.deltaTime;
        ControllerHand.State s = default;
        bool tracked = false;
        if (Held)
        {
            var hand = ControllerHand.Get(leftHand);
            s = hand.Read();
            tracked = s.tracked || hand.Override.HasValue;
            if (tracked)
            {
                if (!s.gripDown)
                {
                    // 松开握键：枪留在原地悬着
                    Held = false;
                    Sfx.Play("tool_release", transform.position);

                    BeginFloat(transform.position, transform.eulerAngles.y);
                }
                else
                    PlaceInHand(s, leftHand);
            }
        }
        else
        {
            // 悬着：哪只空着的手的拳心靠在握把上、按下握键，就握在哪只手里
            for (int k = 0; k < 2 && !Held; k++)
            {
                bool left = k == 0 ? leftHand : !leftHand;
                var hand = ControllerHand.Get(left);
                var hs = hand.Read();
                if ((!hs.tracked && !hand.Override.HasValue) || !hs.gripDown)
                    continue;
                var handedness = left ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
                if (HandTools.Busy(left))
                    continue;
                Vector3 palm = hs.position + hs.rotation * ControllerHandVisual.PalmOffset(left);
                if (DistanceToSegment(palm, transform.TransformPoint(gripTop), transform.TransformPoint(gripBottom)) > grabRadius)
                    continue;
                leftHand = left;
                Held = true;
                hand.Haptic(0.4f, 0.04f);
                Sfx.Play("tool_grab", transform.position);
                s = hs;
                tracked = true;
                PlaceInHand(s, left);
            }
        }
        if (!Held)
            Float(dt);

        // 扳机：跟着真的扳机往后扣
        float pull = Held && tracked ? s.trigger : 0f;
        if (Held && tracked && s.triggerDown) pull = Mathf.Max(pull, 1f);
        _triggerAnim = Mathf.MoveTowards(_triggerAnim, pull, dt * 14f);
        if (_trigger != null)
            _trigger.localRotation = Quaternion.Euler(-24f * _triggerAnim, 0f, 0f);

        bool firing = Held && tracked && s.triggerDown && Energy > 0f;
        if (firing)
            Scan(dt);
        else
        {
            Target = null;
            _repairTimer = 0f;
        }
        _beamLevel = Mathf.MoveTowards(_beamLevel, firing ? (Repairing ? 1f : 0.4f) : 0f, dt * 6f);
        Sfx.Hold(ref _workSfx, firing && Repairing, "repair_work_loop", transform);
        Sfx.Hold(ref _scanSfx, firing && !Repairing, "repair_scan_loop", transform);
        if (firing && !_wasFiring)
            Sfx.Play("repair_beam_on", transform.position);
        if (_wasRepairing && !Repairing && firing && Target != null && !_blocked)
            Sfx.Play("repair_done", transform.position);
        _wasFiring = firing;
        _wasRepairing = Repairing;
        _blocked = false;
        // 能量快没了：隔一会儿"嘀"一声
        if (Held && Energy > 0f && Energy < 0.15f && (_lowBeep -= dt) <= 0f)
        {
            _lowBeep = 0.8f;
            Sfx.Play("repair_low_energy", transform.position);
        }
        DrawBeam(firing);

        // 表盘、枪口的光、天线
        float angle = Mathf.Lerp(emptyAngle, fullAngle, Energy);
        if (_needleL != null) _needleL.localRotation = Quaternion.Euler(-angle, 0f, 0f);
        if (_needleR != null) _needleR.localRotation = Quaternion.Euler(-angle, 0f, 0f);
        if (_glow != null)
        {
            float low = Energy < 0.15f ? 0.5f + 0.5f * Mathf.Sin(Time.time * 14f) : 1f;
            _glowBlock.SetColor(BaseColorId, k_Blue * (Mathf.Lerp(0.55f, 1.25f, _beamLevel) * low));
            _glow.SetPropertyBlock(_glowBlock);
        }
        if (_ball != null)
        {
            float pulse = Repairing ? 1f + 0.22f * Mathf.Abs(Mathf.Sin(Time.time * 11f))
                        : Energy < 0.15f ? 1f + 0.15f * Mathf.Abs(Mathf.Sin(Time.time * 6f)) : 1f;
            _ball.localScale = _ballScale * pulse;
        }
    }

    // ---------------------------------------------------------------- 扫描和修复

    static bool RayPlane(Vector3 origin, Vector3 dir, Vector3 planePoint, Vector3 normal, out float t)
    {
        float d = Vector3.Dot(dir, normal);
        t = 0f;
        if (Mathf.Abs(d) < 1e-5f)
            return false;
        t = Vector3.Dot(planePoint - origin, normal) / d;
        return t > 0f;
    }

    /// <summary>四棱锥的四条棱的方向（世界方向）：左下、右下、右上、左上。</summary>
    Vector3 CornerDir(int i)
    {
        float h = Mathf.Tan(halfAngleH * Mathf.Deg2Rad), v = Mathf.Tan(halfAngleV * Mathf.Deg2Rad);
        float sx = i == 1 || i == 2 ? 1f : -1f, sy = i >= 2 ? 1f : -1f;
        return transform.TransformDirection(new Vector3(sx * h, sy * v, 1f).normalized);
    }

    Vector3 CornerOrigin(int i)
    {
        float sx = i == 1 || i == 2 ? 1f : -1f, sy = i >= 2 ? 1f : -1f;
        return transform.TransformPoint(muzzle + new Vector3(sx * mouthHalf.x, sy * mouthHalf.y, 0f));
    }

    void Scan(float dt)
    {
        if (Time.unscaledTime - _wallsAt > 2f)
        {
            _wallsAt = Time.unscaledTime;
            _walls = FindObjectsByType<BreakableWall>(FindObjectsSortMode.None);
        }
        Vector3 origin = MuzzlePosition, forward = transform.forward;
        // 光照着哪面墙：枪口正前方最先碰到的那面（按墙面的范围算，墙上有洞也算照着）
        BreakableWall hit = null;
        float bestT = range;
        foreach (var wall in _walls)
        {
            if (wall == null || !wall.isActiveAndEnabled || wall.PieceCount == 0)
                continue;
            Vector3 normal = wall.Inward, planePoint = wall.WorldPoint(Vector2.zero, 0f);
            if (Vector3.Dot(forward, normal) >= -0.05f || !RayPlane(origin, forward, planePoint, normal, out float t) || t >= bestT)
                continue;
            Vector2 wp = wall.WallPoint(origin + forward * t), size = wall.Size;
            const float margin = 0.5f;
            if (wp.x < -margin || wp.y < -margin || wp.x > size.x + margin || wp.y > size.y + margin)
                continue;
            bestT = t;
            hit = wall;
        }
        Target = hit;
        if (hit == null)
        {
            _repairTimer = 0f;
            return;
        }
        Vector3 n = hit.Inward, pp = hit.WorldPoint(Vector2.zero, 0f);
        for (int i = 0; i < 4; i++)
        {
            Vector3 o = CornerOrigin(i), d = CornerDir(i);
            float t = RayPlane(o, d, pp, n, out float tt) ? Mathf.Min(tt, range * 1.6f) : range * 1.6f;
            _far[i] = o + d * t;
            _quad[i] = hit.WallPoint(_far[i]);
        }
        if (hit.MissingIn(_quad) == 0)
        {
            _repairTimer = 0f;
            return;
        }
        Repairing = true;
        _repairTimer += dt * piecesPerSecond;
        var hand = ControllerHand.Get(leftHand);
        int guard = 0;
        while (_repairTimer >= 1f && Energy > 0f && guard++ < 4)
        {
            _repairTimer -= 1f;
            // 先随便取一个墙脚的位置，真正的起点等知道补的是哪块再算（RepairOne 需要先给起点：用框中心正下方）
            Vector2 mid = (_quad[0] + _quad[1] + _quad[2] + _quad[3]) * 0.25f;
            Vector3 from = hit.WorldPoint(new Vector2(mid.x + Random.Range(-0.3f, 0.3f), 0.05f), 0f) + n * 0.35f;
            float area = hit.RepairOne(_quad, Blocked, from, flySeconds, out _);
            if (area <= 0f)
            {
                // 剩下的都被敌人挡着：等一等
                _repairTimer = 0f;
                Repairing = false;
                _blocked = true;
                Sfx.Play("repair_blocked", transform.position);
                break;
            }
            PiecesRepaired++;
            Energy = Mathf.Max(0f, Energy - area / Mathf.Max(0.01f, capacity));
            hand.Haptic(0.3f, 0.025f);
        }
        if (Energy <= 0f)
            Deplete();
    }

    bool Blocked(Vector3 at)
    {
        if (_director == null)
            return false;
        float r2 = enemyClearance * enemyClearance;
        foreach (var m in _director.Active)
        {
            if (m == null || m.Friendly)
                continue;
            Vector3 d = m.transform.position - at;
            d.y = 0f;
            if (d.sqrMagnitude < r2)
                return true;
        }
        return false;
    }

    /// <summary>能量用完：枪变成一团烟消失，不再归玩家（商店里重新上货）。</summary>
    SfxLoop _workSfx, _scanSfx;
    bool _wasFiring, _wasRepairing, _blocked;
    float _lowBeep;

    void Deplete()
    {
        Debug.Log($"[RepairGun] 能量用完：一共补了 {PiecesRepaired} 块，枪消失");
        BombFx.Smoke(transform.TransformPoint(new Vector3(0f, 0.02f, 0f)), 0.3f);
        Sfx.Play("repair_depleted", transform.position);
        if (Held)
            ControllerHand.Get(leftHand).Haptic(0.8f, 0.15f);
        owned = false;
        Held = false;
        Target = null;
        Repairing = false;
        _beamLevel = 0f;
        _reach = 0f;
        Show(false);
    }

    // ---------------------------------------------------------------- 光
    // 网格里每个顶点带：uv（各种东西自己的坐标）、kind（x：0 侧面 / 1 线 / 2 墙上的底光；y、z：扫描线的位置和方向），
    // 顶点颜色的 alpha 是基础亮度。怎么画见 RepairBeam.shader。

    /// <summary>
    /// qAB、qCD：a-b 这条边和 c-d 这条边各有多长。侧面是一头很窄、一头很宽的梯形，直接按四个角插值 uv 的话，
    /// 两个三角形的接缝会变成一条斜线；把 uv 乘上边长传下去、着色器里再除回来，就和透视贴图一样是连续的。
    /// </summary>
    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float alphaAB, float alphaCD, Vector4 kind, float qAB = 1f, float qCD = 1f)
    {
        int i = _bv.Count;
        _bv.Add(a); _bv.Add(b); _bv.Add(c); _bv.Add(d);
        Color cab = new Color(1f, 1f, 1f, alphaAB), ccd = new Color(1f, 1f, 1f, alphaCD);
        _bc.Add(cab); _bc.Add(cab); _bc.Add(ccd); _bc.Add(ccd);
        _buv.Add(new Vector3(0f, 0f, qAB)); _buv.Add(new Vector3(qAB, 0f, qAB)); _buv.Add(new Vector3(qCD, qCD, qCD)); _buv.Add(new Vector3(0f, qCD, qCD));
        // kind.w：沿长度方向走了多少（a-b 是 0，c-d 是 1），不做上面那种透视校正 —— 流动的横纹要按实际距离均匀排
        Vector4 k0 = kind, k1 = kind;
        k1.w = 1f;
        _bk.Add(k0); _bk.Add(k0); _bk.Add(k1); _bk.Add(k1);
        _bt.Add(i); _bt.Add(i + 1); _bt.Add(i + 2); _bt.Add(i); _bt.Add(i + 2); _bt.Add(i + 3);
    }

    /// <summary>一条朝着相机的柔边的线（宽度含两侧的柔光，亮芯大约占三分之一）。</summary>
    void Line(Vector3 a, Vector3 b, float wa, float wb, float alphaA, float alphaB, Vector3 eye)
    {
        Vector3 dir = (b - a).normalized;
        Vector3 sa = Vector3.Cross(dir, eye - a).normalized * (wa * 0.5f), sb = Vector3.Cross(dir, eye - b).normalized * (wb * 0.5f);
        Quad(a - sa, a + sa, b + sb, b - sb, alphaA, alphaB, new Vector4(1f, 0f, 0f, 0f));
    }

    readonly List<Vector3> _buv = new();
    readonly List<Vector4> _bk = new();
    readonly Vector3[] _tip = new Vector3[4];
    float _reach;   // 光锥伸出去多少：扣下扳机时从枪口"吹"出去，松开时收回来

    void DrawBeam(bool firing)
    {
        if (_beam == null)
            return;
        _reach = Mathf.MoveTowards(_reach, firing ? 1f : 0f, Time.deltaTime / (firing ? 0.16f : 0.11f));
        bool show = _reach > 0.01f && beamMaterial != null;
        if (_beam.activeSelf != show)
            _beam.SetActive(show);
        if (!show)
            return;
        // 没照着墙：四条棱照到最远处。松开扳机后沿用最后的位置，往回收
        if (firing && Target == null)
            for (int i = 0; i < 4; i++)
                _far[i] = CornerOrigin(i) + CornerDir(i) * range;
        float e = 1f - (1f - _reach) * (1f - _reach);
        for (int i = 0; i < 4; i++)
        {
            Vector3 o = CornerOrigin(i);
            _tip[i] = o + (_far[i] - o) * e;
        }
        var cam = Camera.main;
        Vector3 eye = cam != null ? cam.transform.position : transform.position - transform.forward;
        // 在补东西时最亮；照着墙但没有洞可补时暗一些
        float lv = Mathf.Lerp(0.5f, 1f, Mathf.InverseLerp(0.4f, 1f, _beamLevel));
        _bv.Clear(); _bc.Clear(); _bt.Clear(); _buv.Clear(); _bk.Clear();
        // 四个侧面
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            Vector3 oi = CornerOrigin(i), oj = CornerOrigin(j);
            Quad(oi, oj, _tip[j], _tip[i], lv, lv, Vector4.zero, Vector3.Distance(oi, oj), Vector3.Distance(_tip[i], _tip[j]));
        }
        // 四条棱：枪口处细，远处粗一点
        for (int i = 0; i < 4; i++)
            Line(CornerOrigin(i), _tip[i], 0.008f, 0.026f, 0.95f * lv, 0.6f * lv, eye);
        if (Target != null && firing && _reach > 0.9f)
        {
            // 墙上：一层很淡的底光加扫描线，四个角是亮的括号。离墙面一点点，免得和墙打架
            float show01 = Mathf.InverseLerp(0.9f, 1f, _reach);
            Vector3 off = Target.Inward * 0.012f;
            float k = Mathf.PingPong(Time.time * 0.9f, 1f);
            float dir = Mathf.Repeat(Time.time * 0.9f, 2f) < 1f ? 1f : -1f;
            Quad(_tip[0] + off, _tip[1] + off, _tip[2] + off, _tip[3] + off, lv * show01, lv * show01, new Vector4(2f, k, dir, 0f));
            for (int i = 0; i < 4; i++)
            {
                Vector3 c = _tip[i] + off, next = _tip[(i + 1) % 4] + off, prev = _tip[(i + 3) % 4] + off;
                Line(c, Vector3.Lerp(c, next, 0.2f), 0.036f, 0.036f, lv * show01, lv * show01, eye);
                Line(c, Vector3.Lerp(c, prev, 0.2f), 0.036f, 0.036f, lv * show01, lv * show01, eye);
            }
        }
        _beamMesh.Clear();
        _beamMesh.SetVertices(_bv);
        _beamMesh.SetColors(_bc);
        _beamMesh.SetUVs(0, _buv);
        _beamMesh.SetUVs(1, _bk);
        _beamMesh.SetTriangles(_bt, 0, false);
        _beamMesh.bounds = new Bounds(transform.position, Vector3.one * (range * 4f));
    }
}
