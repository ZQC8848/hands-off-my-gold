using UnityEngine;

/// <summary>
/// 法杖：按住握键握在一只手柄上，扳机发射。现在只有火杖（点射火球），之后加蓄力和水、风、土三根。
///  - 按着握键时杖握在手里、跟着手柄走；松开握键杖就留在原地悬着（不受重力）：绕自己的中点慢慢自由转动，
///    在几厘米的范围里慢慢飘，外面有一圈隔着任何东西都看得见的描边，方便找回来；
///    手伸到杖旁边再按握键，重新握住。开局时杖出现在手柄的位置，按握键拿起来；
///  - 从杖尖沿杖的方向直着瞄准。自动吸附（<see cref="aimAssist"/>）和指示线（<see cref="showAimLine"/>）默认都关着；
///  - 握着杖按住扳机开始蓄力，松开时出手：
///      · 按住期间手柄一直在震，越来越强；杖尖前面逐渐淡入一个这个元素的法阵（正对着杖指的方向），越转越快；
///      · 没蓄满（<see cref="chargeTime"/> 秒）就松开：发射一枚弹体（复用 Projectile 法术的特效和伤害，落点有溅射）；
///      · 蓄满的那一下法阵弹一下放大到 1.2 倍，之后一直保持；这时松开：放一道光束，持续 <see cref="beamDuration"/> 秒，
///        跟着杖走可以扫射（伤害复用 Beam 法术的结算）。光束期间不能再蓄力。
///      · 蓄力途中松开握键（杖脱手）：取消，什么都不发。
/// 法术效果直接调用场景里 ProjectileBehaviour 物体上的效果组件，不经过原来的手势识别。
/// </summary>
public class Wand : MonoBehaviour
{
    /// <summary>蓄满后松开放什么。</summary>
    public enum ChargedAttack { Beam, Blast }

    static readonly System.Collections.Generic.List<Wand> s_All = new();
    /// <summary>场景里所有的杖（界面的提示用）。</summary>
    public static System.Collections.Generic.IReadOnlyList<Wand> All => s_All;
    /// <summary>这只手现在握着的杖（没握着是 null）。场景里可以有好几根杖，一只手一次只能握一根。</summary>
    public static Wand HeldIn(bool left)
    {
        foreach (var w in s_All)
            if (w.Held && w.leftHand == left)
                return w;
        return null;
    }
    /// <summary>这只手旁边有没有悬着的、按握键就能握住的杖。</summary>
    public static bool AnyNear(bool left)
    {
        foreach (var w in s_All)
            if (w.HandNear && w._nearLeft == left)
                return true;
        return false;
    }

    [Tooltip("现在握着（或者上一次握着）这根杖的是哪只手。两只手都能拿任何一根杖（用户 2026-11-12）：" +
             "哪只手在杖旁边按握键就握在哪只手里，这个值跟着变。开局时杖出现在这只手旁边。")]
    public bool leftHand;
    [Tooltip("这根杖是不是已经归玩家。没归玩家的杖不出现，要在商店里买（ShopGoods）；买下时调用 Grant。")]
    public bool owned = true;
    bool _nearLeft;
    public MagicElement element = MagicElement.Fire;

    [Header("握持")]
    [Tooltip("杖相对手柄的位置和朝向：让杖看起来握在手里、指向手柄指的方向。")]
    public Vector3 gripOffset = new Vector3(0.006f, -0.030f, -0.038f);   // 握着手柄时拳心的位置，见 ControllerHandVisual.PalmOffset
    public Vector3 gripEuler = new Vector3(-10f, 0f, 0f);
    [Tooltip("杖尖离握的位置多远（米）。模型总长 0.41，握在离底部 0.075 的地方。")]
    public float tipDistance = 0.335f;
    [Tooltip("握的位置离模型底部多远（米）。")]
    public float gripHeight = 0.075f;
    [Tooltip("法杖的模型（留空就用一个临时的细长方块）。")]
    public GameObject model;
    [Tooltip("手离杖身多近、按握键才能握住悬在空中的杖（米）。")]
    public float grabRadius = 0.12f;
    [Tooltip("开局时杖出现在手柄旁边的什么位置（手柄自己的坐标，米）。几根杖错开放，免得叠在一起。")]
    public Vector3 spawnOffset;

    [Header("悬浮（没握着的时候）")]
    [Tooltip("飘动的范围（米）和快慢（越大越快）。")]
    public float floatRange = 0.03f;
    public float floatSpeed = 0.5f;
    [Tooltip("自由转动的速度（度/秒）。")]
    public float floatSpin = 18f;
    [Tooltip("描边的 shader（CallMeMerlin/WandOutline）、颜色和粗细（现实里的宽度，米；离远了跟着变细）。")]
    public Shader outlineShader;
    public Color outlineColor = new Color(1f, 0.85f, 0.4f, 1f);
    public float outlineWidth = 0.006f;

    [Header("会转的部件（模型里名叫 Fan 的子物体，风杖的小风扇）")]
    [Tooltip("平时的转速、蓄满时的转速（度/秒）。蓄力时从前者加速到后者。")]
    public float fanIdleSpeed = 120f, fanMaxSpeed = 1800f;

    [Header("发射")]
    [Tooltip("两发之间的最短间隔（秒）。")]
    public float fireInterval = 0.28f;
    public float projectileSpeed = 9f, maxDistance = 12f;
    [Tooltip("弹体的伤害 = 火球的伤害 × 这个比例（火球的数值在 ProjectileDamageEffect 上）。")]
    public float projectileDamageScale = 1f;

    [Header("蓄力")]
    [Tooltip("蓄满后松开放什么：火杖是光束，风杖是一阵风。")]
    public ChargedAttack chargedAttack = ChargedAttack.Beam;
    [Tooltip("按住扳机多久算蓄满（秒）。蓄满后松开放光束，之前松开发弹体。")]
    public float chargeTime = 1.2f;
    [Tooltip("光束持续多久（秒）。")]
    public float beamDuration = 1.5f;
    [Tooltip("光束每隔多久结算一次伤害（秒）。")]
    public float beamTick = 0.2f;
    [Tooltip("光束每次结算的伤害 = 普通弹体（火球）的伤害 × 这个比例。")]
    public float beamDamageScale = 0.8f;
    [Tooltip("光束的判定半径（米）：光束扫过的这么粗的一条里的东西都算打中。")]
    public float beamRadius = 0.2f;
    [Tooltip("光束最长多远（米）。素材的火焰宽度大约是长度的十分之一，太长了在房间里会很粗。")]
    public float beamRange = 5f;
    [Tooltip("光束特效（这个元素的 BeamVfx 预制体）和它的缩放。")]
    public PixPlays.ElementalVFX.BaseVfx beamPrefab;
    public float beamScale = 1f;
    [Tooltip("震动强度：刚按下 → 蓄满。")]
    public float hapticMin = 0.05f, hapticMax = 0.7f;

    [Header("风爆（蓄满后松开，chargedAttack = Blast）")]
    [Tooltip("一阵风的特效（这个元素的 Blast 预制体）和它的大小参数（特效按它缩放）。")]
    public PixPlays.ElementalVFX.BaseVfx blastPrefab;
    public float blastVfxRadius = 1f;
    [Tooltip("风吹到多远（米）、扇形的半角（度）。杖前面这个扇形里的小人都被吹到。")]
    public float blastRange = 3.3f, blastAngle = 30f;
    [Tooltip("杖指着的落点周围这么远以内的小人也算被吹到（米）：站着往脚边指时，扇形扫不到地上的一大片。")]
    public float blastSplash = 0f;
    [Tooltip("被吹到的小人被推出去多远（米）、倒地多久（秒）。")]
    public float blastKnockback = 0.9f, blastDownTime = 0.5f;

    [Header("法阵")]
    [Tooltip("法阵的 shader（CallMeMerlin/WandCircle）和几层贴图（从大到小叠在一起，相邻两层反着转）。")]
    public Shader circleShader;
    public Texture2D[] circleTextures;
    [Tooltip("法阵的直径（米）、离杖尖多远（米）。")]
    public float circleSize = 0.16f, circleAhead = 0.03f;
    [Tooltip("按住多久后法阵开始出现、多久完全显现（秒）。")]
    public float circleFadeStart = 0.3f, circleFadeEnd = 0.9f;
    [Tooltip("法阵转速（度/秒）：刚出现 → 蓄满。")]
    public float circleSpinMin = 30f, circleSpinMax = 420f;
    [Tooltip("蓄满时法阵放大到多少倍。")]
    public float circleFullScale = 2f;

    [Header("瞄准辅助")]
    [Tooltip("自动吸附到瞄准方向附近的小人。默认关。")]
    public bool aimAssist;
    [Tooltip("显示从杖尖到落点的指示线和落点光圈。默认关。")]
    public bool showAimLine;
    [Tooltip("瞄准方向这么多度以内的小人会被吸附（取最近瞄准线的一个）。只在 aimAssist 开着时有用。")]
    public float assistAngle = 7f;
    public Color lineColor = new Color(1f, 0.55f, 0.2f, 0.35f);

    /// <summary>握着这根杖的那只手的手柄（没握着时是上一次握着它的那只手）。</summary>
    public ControllerHand Hand => ControllerHand.Get(leftHand);
    /// <summary>杖尖的世界坐标和瞄准方向（吸附之后的）。</summary>
    public Vector3 Tip { get; private set; }
    public Vector3 AimDirection { get; private set; }
    public Vector3 AimPoint { get; private set; }
    public int ShotsFired { get; private set; }
    /// <summary>握的位置（世界坐标）。杖身是从这里到 <see cref="Tip"/> 的一段，近战判定用。</summary>
    public Vector3 Grip { get; private set; }
    /// <summary>杖的朝向（+Z 指向杖尖）。</summary>
    public Quaternion Rotation { get; private set; } = Quaternion.identity;
    /// <summary>杖已经出现在场景里（握着或悬着）。</summary>
    public bool Visible { get; private set; }
    /// <summary>已经按住扳机蓄了多久（秒）；没在蓄力是 0。</summary>
    public float Charge { get; private set; }
    public bool Charged => Charge >= chargeTime;
    /// <summary>光束正在放。</summary>
    public bool Beaming => _beamLeft > 0f;
    public int BeamsFired { get; private set; }
    public int BlastsFired { get; private set; }
    /// <summary>上一阵风吹到了几个小人（测试用）。</summary>
    public int LastBlastHits { get; private set; }
    /// <summary>光束一共结算过多少次伤害（测试用）。</summary>
    public int BeamTicks { get; private set; }
    /// <summary>法阵现在的不透明度（0–1）和相对大小（测试用）。</summary>
    public float CircleAlpha { get; private set; }
    public float CircleScale { get; private set; } = 1f;
    /// <summary>杖现在握在手里。松开握键后是 false，杖悬在原地。</summary>
    public bool Held { get; private set; }
    /// <summary>杖悬着，而且这只手就在它旁边（按握键会握住它，所以这时不该去抓别的东西）。</summary>
    public bool HandNear { get; private set; }

    Transform _visual, _ring, _fan;
    float _fanSpeed;
    readonly System.Collections.Generic.List<GameObject> _outline = new();
    bool _outlineOn;
    Vector3 _floatCenter;
    Quaternion _floatRot = Quaternion.identity;
    float _floatTime;
    LineRenderer _line;
    ISpellEffect[] _effects;
    readonly System.Collections.Generic.HashSet<ISpellDamageable> _beamHit = new();
    PixPlays.ElementalVFX.BaseVfx _beamVfx, _beamFading;
    float _beamLeft, _fullTime, _hapticTimer, _beamTickTimer;
    static readonly System.Collections.Generic.Dictionary<Material, Material> s_AdditiveCopies = new();
    Transform _circle;
    Material[] _circleMats = new Material[0];
    Transform[] _circleLayers = new Transform[0];
    float[] _circleAngles = new float[0];
    bool _triggerDown;
    float _cooldown;

    void Awake()
    {
        _visual = new GameObject("WandVisual").transform;
        _visual.SetParent(transform, false);
        if (model != null)
        {
            // 模型是沿自己的 +Y 立着的（底部在原点），转成沿 +Z 指向前方，再往后退到握的位置
            var holder = new GameObject("Model").transform;
            holder.SetParent(_visual, false);
            holder.localRotation = Quaternion.Euler(90f, 0f, 0f);
            holder.localPosition = new Vector3(0f, 0f, -gripHeight);
            var m = Instantiate(model, holder, false);
            foreach (var t in m.GetComponentsInChildren<Transform>(true))
                if (t.name == "Fan")
                    _fan = t;
            foreach (var r in m.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        else
        {
            // 临时外形：一根细长的方棍
            var stick = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Destroy(stick.GetComponent<Collider>());
            stick.transform.SetParent(_visual, false);
            stick.transform.localPosition = new Vector3(0f, 0f, tipDistance * 0.5f);
            stick.transform.localScale = new Vector3(0.02f, 0.02f, tipDistance);
        }
        BuildOutline();
        BuildCircle();
        if (!showAimLine)
            return;
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        var mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { color = lineColor };
        if (mat.HasProperty("_Surface"))
        {
            // 半透明
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
        _line = new GameObject("AimLine").AddComponent<LineRenderer>();
        _line.transform.SetParent(transform, false);
        _line.useWorldSpace = true;
        _line.positionCount = 2;
        _line.startWidth = 0.006f;
        _line.endWidth = 0.003f;
        _line.sharedMaterial = mat;
        _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        Destroy(ring.GetComponent<Collider>());
        _ring = ring.transform;
        _ring.SetParent(transform, false);
        _ring.localScale = new Vector3(0.12f, 0.002f, 0.12f);
        ring.GetComponent<MeshRenderer>().sharedMaterial = mat;
        ring.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>商店里买下了这根杖：归玩家，悬在指定的位置（杖的中点在 center），等玩家伸手握住。</summary>
    public void Grant(Vector3 center, Quaternion rotation)
    {
        owned = true;
        Visible = true;
        Held = false;
        Place(center - rotation * Vector3.forward * MidAlong, rotation);
        BeginFloat();
    }

    void Update()
    {
        if (!owned)
        {
            // 还没买：不出现，也不能握
            if (_visual.gameObject.activeSelf) _visual.gameObject.SetActive(false);
            if (_outlineOn)
            {
                _outlineOn = false;
                foreach (var o in _outline)
                    o.SetActive(false);
            }
            Visible = false;
            Held = false;
            HandNear = false;
            return;
        }
        var s = Hand.Read();
        bool tracked = s.tracked || Hand.Override.HasValue;
        if (tracked && !Visible)
        {
            // 第一次看到手柄：杖出现在手的位置，悬着，等玩家按握键拿
            Visible = true;
            Place(s.position + s.rotation * (GripOffset(leftHand) + spawnOffset), s.rotation * Quaternion.Euler(gripEuler));
            Sfx.Play("tool_appear", s.position);
            BeginFloat();
        }
        if (Held)
        {
            HandNear = false;
            // 手柄丢了：杖停在原地，握着的状态不变，追踪回来接着跟手
            if (tracked)
            {
                if (!s.gripDown)
                {
                    Held = false;                   // 松开握键：杖留在原地
                    Sfx.Play("tool_release", transform.position);
                    BeginFloat();
                }
                else
                    Place(s.position + s.rotation * GripOffset(leftHand), s.rotation * Quaternion.Euler(gripEuler));
            }
        }
        else if (Visible)
        {
            // 悬着时：哪只手在杖身旁边、没拿着别的东西，按握键就握在哪只手里。先看上一次握它的那只手
            HandNear = false;
            for (int k = 0; k < 2 && !Held; k++)
            {
                bool left = k == 0 ? leftHand : !leftHand;
                var hand = ControllerHand.Get(left);
                var hs = hand.Read();
                if (!hs.tracked && !hand.Override.HasValue)
                    continue;
                var handedness = left ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
                Vector3 handGrip = hs.position + hs.rotation * GripOffset(left);
                if (DistanceToShaft(handGrip) > grabRadius || MinionGrabber.IsHolding(handedness) || CoinGrabber.IsHolding(handedness) || HeldIn(left) != null
                    || HandTools.Holding(left) || HandTools.NearGrip(handGrip))
                    continue;
                if (!HandNear)
                {
                    HandNear = true;
                    _nearLeft = left;
                }
                if (hs.gripDown)
                {
                    leftHand = left;
                    Held = true;
                    HandNear = false;
                    hand.Haptic(0.4f, 0.04f);
                    Sfx.Play("tool_grab", transform.position);
                    s = hs;
                    tracked = true;
                    Place(handGrip, hs.rotation * Quaternion.Euler(gripEuler));
                }
            }
        }
        if (Visible && !Held)
            Float();
        _visual.gameObject.SetActive(Visible);
        if (_outlineOn != (Visible && !Held))
        {
            _outlineOn = Visible && !Held;
            foreach (var o in _outline)
                o.SetActive(_outlineOn);
        }
        bool aiming = Visible && Held && tracked;
        if (_line != null)
        {
            _line.enabled = aiming;
            _ring.gameObject.SetActive(aiming);
        }
        if (aiming)
            UpdateAim(Rotation * Vector3.forward);
        _cooldown -= Time.deltaTime;

        // 刚停下的光束：剩下的粒子消失之前还跟着杖走（特效销毁后这个引用自己变空）
        if (_beamFading != null && aiming)
            _beamFading.UpdateLivePositions(BeamStart, BeamEnd);

        // 光束：跟着杖走，到时间就停
        if (_beamLeft > 0f)
        {
            _beamLeft -= Time.deltaTime;
            if (!aiming || _beamLeft <= 0f)
                EndBeam();
            else
            {
                _beamVfx?.UpdateLivePositions(BeamStart, BeamEnd);
                _beamTickTimer -= Time.deltaTime;
                if (_beamTickTimer <= 0f)
                {
                    _beamTickTimer += beamTick;
                    BeamTick();
                }
                Pulse(hapticMax * 0.7f);
            }
        }
        Sfx.Hold(ref _beamSfx, _beamLeft > 0f, "fire_beam_loop", transform);

        // 蓄力：按住扳机累计时间，松开时出手
        bool down = aiming && s.triggerDown && _beamLeft <= 0f;
        if (down)
        {
            bool wasCharged = Charged;
            Charge += Time.deltaTime;
            if (Charged && !wasCharged)
            {
                _fullTime = 0f;
                Hand.Haptic(1f, 0.12f);             // 蓄满的那一下
                Sfx.Play("charge_full", Tip);
            }
            Pulse(Mathf.Lerp(hapticMin, hapticMax, Mathf.Clamp01(Charge / chargeTime)));
        }
        else
        {
            if (_triggerDown && aiming)
            {
                // 松开扳机：蓄满放光束，没蓄满发弹体
                if (Charged && chargedAttack == ChargedAttack.Blast)
                    Blast();
                else if (Charged)
                    StartBeam();
                else if (_cooldown <= 0f)
                    Fire();
            }
            Charge = 0f;                            // 杖脱手或手柄丢了：取消
        }
        _triggerDown = down;
        // 蓄力声：越蓄越高、越响，蓄满后保持
        float chargeK = Mathf.Clamp01(Charge / chargeTime);
        Sfx.Hold(ref _chargeSfx, down, Sfx.Or(element == MagicElement.Fire ? "fire_charge_loop" : "wind_charge_loop", "fire_charge_loop"),
            transform, Mathf.Lerp(0.35f, 1f, chargeK), Mathf.Lerp(0.8f, 1.4f, chargeK) * (element == MagicElement.Fire ? 1f : 1.25f));
        UpdateCircle();
        if (_fan != null && Visible)
        {
            // 小风扇：平时慢慢转，蓄力时加速，放完以后慢慢降回来。绕杖的方向转
            float k = Beaming ? 1f : Mathf.Clamp01(Charge / chargeTime);
            float want = Mathf.Lerp(fanIdleSpeed, fanMaxSpeed, k);
            _fanSpeed = want > _fanSpeed ? want : Mathf.MoveTowards(_fanSpeed, want, fanMaxSpeed * Time.deltaTime);
            _fan.Rotate(Rotation * Vector3.forward, _fanSpeed * Time.deltaTime, Space.World);
        }
    }

    /// <summary>光束的终点：沿瞄准方向，最远 <see cref="beamRange"/>。</summary>
    Vector3 BeamEnd => Tip + Vector3.ClampMagnitude(AimPoint - Tip, beamRange);
    /// <summary>光束的起点：法阵所在的平面（杖尖前面一点），光束从整个法阵圆盘喷出来。</summary>
    Vector3 BeamStart => Tip + Rotation * Vector3.forward * circleAhead;

    /// <summary>蓄力和光束期间的持续震动：每隔一小段补一下，强度随时变。</summary>
    void Pulse(float amplitude)
    {
        _hapticTimer -= Time.deltaTime;
        if (_hapticTimer > 0f)
            return;
        _hapticTimer = 0.04f;
        Hand.Haptic(amplitude, 0.06f);
    }

    /// <summary>杖握在这只手里时相对手柄的位置：拳心（左右手是镜像的）。</summary>
    static Vector3 GripOffset(bool left) => ControllerHandVisual.PalmOffset(left);

    UnityEngine.XR.Hands.Handedness Handedness =>
        leftHand ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;

    void Place(Vector3 grip, Quaternion rot)
    {
        Grip = grip;
        Rotation = rot;
        _visual.SetPositionAndRotation(grip, rot);
        Tip = grip + rot * Vector3.forward * tipDistance;
    }

    // ---------------------------------------------------------------- 法阵

    /// <summary>这个元素的法阵颜色。</summary>
    Color CircleColor => element switch
    {
        MagicElement.Fire => new Color(1f, 0.32f, 0.08f),
        MagicElement.Wind => new Color(0.7f, 1f, 0.85f),
        MagicElement.Water => new Color(0.25f, 0.6f, 1f),
        MagicElement.Earth => new Color(0.85f, 0.6f, 0.25f),
        _ => Color.white,
    };

    /// <summary>法阵：几张贴图叠在一起的发光片，挂在杖尖前面，面朝杖指的方向。</summary>
    void BuildCircle()
    {
        var shader = circleShader != null ? circleShader : Shader.Find("CallMeMerlin/WandCircle");
        if (shader == null || circleTextures == null || circleTextures.Length == 0)
            return;
        _circle = new GameObject("ChargeCircle").transform;
        _circle.SetParent(_visual, false);
        _circle.localPosition = new Vector3(0f, 0f, tipDistance + circleAhead);
        int n = circleTextures.Length;
        _circleMats = new Material[n];
        _circleLayers = new Transform[n];
        _circleAngles = new float[n];
        for (int i = 0; i < n; i++)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Destroy(quad.GetComponent<Collider>());
            quad.name = "Layer" + i;
            _circleLayers[i] = quad.transform;
            quad.transform.SetParent(_circle, false);
            // 一层比一层小，稍微错开一点免得叠在同一个平面上闪
            quad.transform.localScale = Vector3.one * circleSize * (1f - 0.22f * i);
            quad.transform.localPosition = new Vector3(0f, 0f, 0.002f * i);
            _circleMats[i] = new Material(shader) { mainTexture = circleTextures[i] };
            var r = quad.GetComponent<MeshRenderer>();
            r.sharedMaterial = _circleMats[i];
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        _circle.gameObject.SetActive(false);
    }

    void UpdateCircle()
    {
        // 目标不透明度：蓄力时按时间淡入；放光束时保持；其他时候淡出
        float target = Beaming ? 1f : Charge > 0f ? Mathf.InverseLerp(circleFadeStart, circleFadeEnd, Charge) : 0f;
        target = target * target * (3f - 2f * target);
        // 淡入跟着蓄力时间走；淡出快一点
        CircleAlpha = target >= CircleAlpha ? target : Mathf.MoveTowards(CircleAlpha, target, Time.deltaTime * 5f);
        // 蓄满的那一下弹一下：冲过 1.2 倍再回来
        bool full = Charged || Beaming;
        if (full)
            _fullTime += Time.deltaTime;
        float scale = 1f;
        if (full)
        {
            float u = Mathf.Clamp01(_fullTime / 0.3f), c1 = 2.6f, c3 = c1 + 1f;
            float back = 1f + c3 * Mathf.Pow(u - 1f, 3f) + c1 * Mathf.Pow(u - 1f, 2f);   // easeOutBack：先冲过头再回落
            scale = 1f + (circleFullScale - 1f) * back;
        }
        CircleScale = scale;
        if (_circle == null)
            return;
        bool show = CircleAlpha > 0.003f && Visible;
        if (_circle.gameObject.activeSelf != show)
            _circle.gameObject.SetActive(show);
        if (!show)
            return;
        _circle.localScale = Vector3.one * scale;
        float k = Beaming ? 1f : Mathf.Clamp01(Charge / chargeTime);
        float spin = Mathf.Lerp(circleSpinMin, circleSpinMax, k * k);
        Color c = CircleColor;
        for (int i = 0; i < _circleLayers.Length; i++)
        {
            // 相邻两层反着转，里层快一些
            _circleAngles[i] += spin * (1f + 0.35f * i) * (i % 2 == 0 ? 1f : -1f) * Time.deltaTime;
            _circleLayers[i].localRotation = Quaternion.Euler(0f, 0f, _circleAngles[i]);
            _circleMats[i].SetColor("_Color", new Color(c.r, c.g, c.b, CircleAlpha * (full ? 1.3f : 0.8f)));
        }
    }

    // ---------------------------------------------------------------- 光束

    SfxLoop _beamSfx, _chargeSfx;

    void StartBeam()
    {
        BeamsFired++;
        Sfx.Play("fire_beam_start", Tip);
        _beamLeft = beamDuration;
        _cooldown = fireInterval;
        _beamTickTimer = beamTick;
        BeamTick();
        if (beamPrefab != null)
        {
            _beamVfx = Instantiate(beamPrefab);
            _beamVfx.transform.localScale = Vector3.one * beamScale;
            // 特效自己的时长留一点余量，由我们到时间主动停
            MakeAdditive(_beamVfx.gameObject);
            _beamVfx.Play(new PixPlays.ElementalVFX.VfxData(BeamStart, BeamEnd, beamDuration + 0.5f, 0.1f));
        }
        Hand.Haptic(1f, 0.15f);
    }

    /// <summary>
    /// 把特效里普通半透明的材质换成"只加亮"的版本（每种材质只复制一次）。
    /// 素材的火焰贴图里有深色的烟，普通半透明画出来就是一块块黑；在透视画面上，画面的 alpha 还会把后面的真实世界盖住，
    /// 看起来是特效周围的黑边。改成颜色相加、不动 alpha 之后，深色的部分什么都不加，真实世界照常透出来。
    /// （和 PassthroughAdditiveAlphaFix 是同一个道理；它只处理本来就是相加混合的材质。）
    /// </summary>
    static void MakeAdditive(GameObject root)
    {
        foreach (var r in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !m.HasProperty("_DstBlend") || !m.HasProperty("_SrcBlendAlpha") || !m.HasProperty("_DstBlendAlpha"))
                    continue;
                if (!s_AdditiveCopies.TryGetValue(m, out var copy) || copy == null)
                {
                    copy = new Material(m) { name = m.name + " (additive)" };
                    copy.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                    copy.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.Zero);
                    copy.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
                    s_AdditiveCopies[m] = copy;
                }
                mats[i] = copy;
                changed = true;
            }
            if (changed)
                r.sharedMaterials = mats;
        }
    }

    /// <summary>
    /// 光束结算一次伤害：光束扫过的一条里碰到的东西各受一次冲击，大小是普通弹体的 <see cref="beamDamageScale"/> 倍
    /// （弹体的数值取自场景里 ProjectileDamageEffect 的配置，所以调火球的伤害时光束跟着变）。
    /// </summary>
    void BeamTick()
    {
        EnsureEffects();
        var source = FindProjectileDamage();
        var profile = source != null ? source.WallDamage : new WallDamageProfile(30f, 0.36f);
        profile.peakDamage *= beamDamageScale;
        Vector3 start = BeamStart, delta = BeamEnd - start;
        if (delta.sqrMagnitude < 1e-6f)
            return;
        _beamHit.Clear();
        foreach (var hit in Physics.SphereCastAll(start, beamRadius, delta.normalized, delta.magnitude,
                     SpellLayers.SpellHitMask, QueryTriggerInteraction.Collide))
            CombatTargeting.TryDamageLocal(hit.collider, new SpellImpact(hit.distance > 0f ? hit.point : start, profile), _beamHit);
        if (_beamHit.Count > 0)
            Sfx.Play("beam_sizzle", BeamEnd);
        BeamTicks++;
    }

    ProjectileDamageEffect _projectileDamage;
    ProjectileDamageEffect FindProjectileDamage()
    {
        if (_projectileDamage == null)
            _projectileDamage = FindFirstObjectByType<ProjectileDamageEffect>(FindObjectsInactive.Include);
        return _projectileDamage;
    }

    void EndBeam()
    {
        _beamLeft = 0f;
        if (_beamVfx != null)
        {
            Sfx.Play("fire_beam_end", Tip);
            _beamVfx.Stop();
            _beamFading = _beamVfx;
        }
        _beamVfx = null;
    }

    // ---------------------------------------------------------------- 风爆

    /// <summary>
    /// 一阵风：杖前面的扇形里、以及落点周围的小人，各受一次和这根杖的弹体一样大的伤害，被猛地推开、倒地一会儿。
    /// 鹅和炸药也会被吹到。只结算一次，不打墙。
    /// </summary>
    void Blast()
    {
        BlastsFired++;
        _cooldown = fireInterval;
        var pd = FindProjectileDamage();
        var profile = pd != null ? pd.WallDamage : new WallDamageProfile(30f, 0.36f);
        float damage = profile.peakDamage * projectileDamageScale;
        Vector3 origin = BeamStart, dir = Rotation * Vector3.forward;
        Vector3 aim = Tip + Vector3.ClampMagnitude(AimPoint - Tip, blastRange);
        bool InZone(Vector3 p)
        {
            Vector3 v = p - origin;
            return (v.magnitude <= blastRange && Vector3.Angle(dir, v) <= blastAngle) || (blastSplash > 0f && Vector3.Distance(p, aim) <= blastSplash);
        }
        Vector3 Push(Vector3 p)
        {
            // 推开的方向：从杖指向它，只取水平分量；正好在杖的正下方就顺着杖指的方向
            Vector3 v = Vector3.ProjectOnPlane(p - origin, Vector3.up);
            if (v.sqrMagnitude < 0.01f)
                v = Vector3.ProjectOnPlane(dir, Vector3.up);
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }
        int hits = 0;
        var director = MinionDirector.Instance;
        if (director != null)
        {
            var targets = new System.Collections.Generic.List<Minion>(director.Active);
            foreach (var m in targets)
            {
                if (m.Dead || m.Held || m.Thrown || !InZone(m.BodyCenter))
                    continue;
                Vector3 away = director.Room.InverseTransformVector(Push(m.BodyCenter));
                m.Knockdown(damage, new Vector2(away.x, away.z), blastKnockback, blastDownTime);
                hits++;
            }
        }
        foreach (var g in new System.Collections.Generic.List<Goose>(Goose.Live))
            if (g.CanBeGrabbed && InZone(g.GrabCenter))
                g.Kill(Push(g.GrabCenter) * 3f);
        foreach (var b in new System.Collections.Generic.List<Bomb>(Bomb.Live))
            if (b.CanBeGrabbed && InZone(b.GrabCenter))
                b.Knock(Push(b.GrabCenter) * 3f + Vector3.up);
        LastBlastHits = hits;
        if (blastPrefab != null)
        {
            var vfx = Instantiate(blastPrefab);
            MakeAdditive(vfx.gameObject);
            vfx.Play(new PixPlays.ElementalVFX.VfxData(origin, origin + dir, 1.2f, blastVfxRadius));
        }
        else
            Debug.LogWarning("[Wand] 一阵风的特效预制体没有接上（blastPrefab 为空），这一下只有伤害没有画面", this);
        Sfx.Play(Sfx.Or("wind_blast", "fire_beam_start"), Tip, 1f, 0.8f);
        Hand.Haptic(1f, 0.2f);
    }

    void OnEnable()
    {
        if (!s_All.Contains(this))
            s_All.Add(this);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_All.Clear();

    void OnDisable()
    {
        s_All.Remove(this);
        Held = false;
        HandNear = false;
        if (_beamLeft > 0f)
            EndBeam();
        Charge = 0f;
    }

    /// <summary>杖身中点离握点多远（沿杖的方向）。</summary>
    float MidAlong => (tipDistance - gripHeight) * 0.5f;

    void BeginFloat()
    {
        _floatCenter = Grip + Rotation * Vector3.forward * MidAlong;
        _floatRot = Rotation;
        _floatTime = 0f;
    }

    /// <summary>悬着：绕中点慢慢自由转动（转轴自己也在慢慢变），在小范围里飘。从松手那一刻的位置和朝向连续地开始。</summary>
    void Float()
    {
        _floatTime += Time.deltaTime;
        float t = _floatTime * floatSpeed;
        Vector3 axis = new Vector3(Mathf.Sin(t * 0.37f + 1.3f), Mathf.Cos(t * 0.29f), Mathf.Sin(t * 0.23f + 0.6f)).normalized;
        _floatRot = Quaternion.AngleAxis(floatSpin * Time.deltaTime, axis) * _floatRot;
        Vector3 drift = new Vector3(Mathf.Sin(t * 1.1f), Mathf.Sin(t * 0.83f), Mathf.Sin(t * 0.67f)) * floatRange;
        Vector3 center = _floatCenter + drift;
        Place(center - _floatRot * Vector3.forward * MidAlong, _floatRot);
    }

    /// <summary>
    /// 描边：把杖的网格复制两份叠在原处，一份只写模板（杖自己的轮廓），一份往外推一圈、只画在模板之外。
    /// 两份都不做深度测试，所以隔着墙和家具也看得见。法线先按位置合并平均，不然低模的硬边推出去会裂开。
    /// </summary>
    void BuildOutline()
    {
        var shader = outlineShader != null ? outlineShader : Shader.Find("CallMeMerlin/WandOutline");
        if (shader == null)
            return;
        var mask = new Material(shader) { renderQueue = 4000 };
        mask.SetFloat("_Width", 0f);
        mask.SetFloat("_ColorMask", 0f);
        mask.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
        mask.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
        var edge = new Material(shader) { renderQueue = 4001 };
        edge.SetColor("_Color", outlineColor);
        edge.SetFloat("_Width", outlineWidth);
        edge.SetFloat("_ColorMask", 15f);
        edge.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
        edge.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);

        // 收尾：边画完之后把轮廓里的模板位清掉，不留给后面的渲染步骤（见 MinionOutline 里同一处的说明）
        var clear = new Material(shader) { renderQueue = 4002 };
        clear.SetFloat("_Width", 0f);
        clear.SetFloat("_ColorMask", 0f);
        clear.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
        clear.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Zero);

        foreach (var mf in _visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null)
                continue;
            var mesh = SmoothNormals(mf.sharedMesh);
            int subMeshes = mesh.subMeshCount;
            foreach (var mat in new[] { mask, edge, clear })
            {
                var go = new GameObject(mat == mask ? "Mask" : mat == edge ? "Edge" : "Clear");
                go.transform.SetParent(mf.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var mats = new Material[subMeshes];
                for (int i = 0; i < subMeshes; i++)
                    mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                go.SetActive(false);
                _outline.Add(go);
            }
        }
    }

    /// <summary>复制一份网格，同一位置的顶点共用平均后的法线。网格不可读时（导入设置没开 Read/Write）原样返回。</summary>
    static Mesh SmoothNormals(Mesh src)
    {
        if (!src.isReadable)
            return src;
        var mesh = Instantiate(src);
        var verts = mesh.vertices;
        var normals = mesh.normals;
        var sum = new System.Collections.Generic.Dictionary<Vector3Int, Vector3>();
        Vector3Int Key(Vector3 v) => new Vector3Int(Mathf.RoundToInt(v.x * 20000f), Mathf.RoundToInt(v.y * 20000f), Mathf.RoundToInt(v.z * 20000f));
        for (int i = 0; i < verts.Length; i++)
        {
            var k = Key(verts[i]);
            sum.TryGetValue(k, out Vector3 n);
            sum[k] = n + normals[i];
        }
        for (int i = 0; i < verts.Length; i++)
            normals[i] = sum[Key(verts[i])].normalized;
        mesh.normals = normals;
        return mesh;
    }

    /// <summary>一个点到杖身（底部到杖尖）的距离。</summary>
    float DistanceToShaft(Vector3 p)
    {
        Vector3 a = Grip - Rotation * Vector3.forward * gripHeight, ab = Tip - a;
        float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-9f));
        return Vector3.Distance(p, a + ab * t);
    }

    /// <summary>沿杖的方向瞄准（开了吸附时，附近有小人就吸附到它身上），然后找落点。</summary>
    void UpdateAim(Vector3 forward)
    {
        Vector3 dir = forward;
        var director = MinionDirector.Instance;
        if (aimAssist && director != null && assistAngle > 0f)
        {
            float best = assistAngle;
            foreach (var m in director.Active)
            {
                if (m.Dead || m.Held || m.Friendly)
                    continue;
                Vector3 to = m.BodyCenter - Tip;
                if (to.sqrMagnitude > maxDistance * maxDistance)
                    continue;
                float angle = Vector3.Angle(forward, to);
                if (angle < best)
                {
                    best = angle;
                    dir = to.normalized;
                }
            }
        }
        AimDirection = dir;
        AimPoint = SpellLayers.SpellRaycast(Tip, dir, out RaycastHit hit, maxDistance, SpellLayers.WandAimMask)
            ? hit.point
            : Tip + dir * maxDistance;
        if (_line == null)
            return;
        _line.SetPosition(0, Tip);
        _line.SetPosition(1, AimPoint);
        _ring.position = AimPoint + Vector3.up * 0.003f;
    }

    void EnsureEffects()
    {
        if (_effects == null || _effects.Length == 0)
        {
            var source = FindFirstObjectByType<ProjectileBehaviour>(FindObjectsInactive.Include);
            _effects = source != null ? source.GetComponents<ISpellEffect>() : new ISpellEffect[0];
            if (_effects.Length == 0)
                Debug.LogWarning("[Wand] 场景里没有 ProjectileBehaviour，火球放不出来");
        }
    }

    /// <summary>发射一枚（由扳机触发；测试脚本也可以直接调）。</summary>
    public void Fire()
    {
        EnsureEffects();
        _cooldown = fireInterval;
        ShotsFired++;
        var payload = new SpellPayload
        {
            Element = element,
            Source = Tip,
            Target = AimPoint,
            Duration = Vector3.Distance(Tip, AimPoint) / Mathf.Max(projectileSpeed, 0.01f),
            HandInput = null,
        };
        // 特效照原来的走；伤害由杖自己建触发体，这样每根杖可以有自己的伤害比例
        var pd = FindProjectileDamage();
        foreach (var e in _effects)
            if (!(e is ProjectileDamageEffect))
                e.OnSpellActivate(payload);
        if (pd != null && payload.Duration > 0f)
        {
            float delay = 0f;
            var vfx = pd.GetComponent<ProjectileVfxEffect>();
            if (vfx != null && vfx.TryGetFlightDelay(element, out float d))
                delay = d;
            var profile = pd.WallDamage;
            profile.peakDamage *= projectileDamageScale;
            SpellTrigger.CreateProjectile(Tip, AimPoint, payload.Duration, Mathf.RoundToInt(pd.Damage * projectileDamageScale),
                null, profile, pd.TriggerRadius, delay);
        }
        Sfx.Play(Sfx.Or(element == MagicElement.Fire ? "fire_shoot" : "wind_shoot", "fire_shoot"), Tip, 1f, element == MagicElement.Fire ? 1f : 1.25f);
        Hand.Haptic(0.6f, 0.06f);
    }
}
