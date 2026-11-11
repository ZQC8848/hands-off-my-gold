using UnityEngine;

/// <summary>
/// 法杖：按住握键握在一只手柄上，扳机发射。现在只有火杖（点射火球），之后加蓄力和水、风、土三根。
///  - 按着握键时杖握在手里、跟着手柄走；松开握键杖就留在原地悬着（不受重力）：绕自己的中点慢慢自由转动，
///    在几厘米的范围里慢慢飘，外面有一圈隔着任何东西都看得见的描边，方便找回来；
///    手伸到杖旁边再按握键，重新握住。开局时杖出现在手柄的位置，按握键拿起来；
///  - 从杖尖沿杖的方向直着瞄准。自动吸附（<see cref="aimAssist"/>）和指示线（<see cref="showAimLine"/>）默认都关着；
///  - 握着杖扣扳机（越过阈值的那一下）发射一枚火球：复用原来 Projectile 法术的特效和伤害（落点有溅射），手柄震一下。
/// 法术效果直接调用场景里 ProjectileBehaviour 物体上的效果组件，不经过原来的手势识别。
/// </summary>
public class Wand : MonoBehaviour
{
    public bool leftHand;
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

    [Header("发射")]
    [Tooltip("两发之间的最短间隔（秒）。")]
    public float fireInterval = 0.28f;
    public float projectileSpeed = 9f, maxDistance = 12f;

    [Header("瞄准辅助")]
    [Tooltip("自动吸附到瞄准方向附近的小人。默认关。")]
    public bool aimAssist;
    [Tooltip("显示从杖尖到落点的指示线和落点光圈。默认关。")]
    public bool showAimLine;
    [Tooltip("瞄准方向这么多度以内的小人会被吸附（取最近瞄准线的一个）。只在 aimAssist 开着时有用。")]
    public float assistAngle = 7f;
    public Color lineColor = new Color(1f, 0.55f, 0.2f, 0.35f);

    public ControllerHand Hand { get; private set; }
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
    /// <summary>杖现在握在手里。松开握键后是 false，杖悬在原地。</summary>
    public bool Held { get; private set; }
    /// <summary>杖悬着，而且这只手就在它旁边（按握键会握住它，所以这时不该去抓别的东西）。</summary>
    public bool HandNear { get; private set; }

    Transform _visual, _ring;
    readonly System.Collections.Generic.List<GameObject> _outline = new();
    bool _outlineOn;
    Vector3 _floatCenter;
    Quaternion _floatRot = Quaternion.identity;
    float _floatTime;
    LineRenderer _line;
    ISpellEffect[] _effects;
    bool _triggerDown;
    float _cooldown;

    void Awake()
    {
        Hand = ControllerHand.Get(leftHand);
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

    void Update()
    {
        var s = Hand.Read();
        bool tracked = s.tracked || Hand.Override.HasValue;
        if (tracked)
        {
            Quaternion handRot = s.rotation * Quaternion.Euler(gripEuler);
            Vector3 handGrip = s.position + s.rotation * gripOffset;
            if (!Visible)
            {
                // 第一次看到手柄：杖出现在手的位置，悬着，等玩家按握键拿
                Visible = true;
                Place(handGrip, handRot);
                BeginFloat();
            }
            // 悬着时：手在杖身旁边、而且没抓着别的东西，按握键就握住
            bool near = !Held && DistanceToShaft(handGrip) <= grabRadius && !MinionGrabber.IsHolding(Handedness);
            HandNear = near;
            if (Held && !s.gripDown)
            {
                Held = false;                       // 松开握键：杖留在原地
                BeginFloat();
            }
            else if (near && s.gripDown)
            {
                Held = true;
                HandNear = false;
                Hand.Haptic(0.4f, 0.04f);
            }
            if (Held)
                Place(handGrip, handRot);
        }
        else
            HandNear = false;                       // 手柄丢了：杖停在原地，握着的状态不变，追踪回来接着跟手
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
        if (!aiming)
        {
            _triggerDown = false;
            return;
        }
        UpdateAim(Rotation * Vector3.forward);

        _cooldown -= Time.deltaTime;
        bool down = s.triggerDown;
        if (down && !_triggerDown && _cooldown <= 0f)
            Fire();
        _triggerDown = down;
    }

    UnityEngine.XR.Hands.Handedness Handedness =>
        leftHand ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;

    void Place(Vector3 grip, Quaternion rot)
    {
        Grip = grip;
        Rotation = rot;
        _visual.SetPositionAndRotation(grip, rot);
        Tip = grip + rot * Vector3.forward * tipDistance;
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

        foreach (var mf in _visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null)
                continue;
            var mesh = SmoothNormals(mf.sharedMesh);
            int subMeshes = mesh.subMeshCount;
            foreach (var mat in new[] { mask, edge })
            {
                var go = new GameObject(mat == mask ? "Mask" : "Edge");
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
                if (m.Dead || m.Held)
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
        AimPoint = Physics.Raycast(Tip, dir, out RaycastHit hit, maxDistance, SpellLayers.ProjectileAimMask)
            ? hit.point
            : Tip + dir * maxDistance;
        if (_line == null)
            return;
        _line.SetPosition(0, Tip);
        _line.SetPosition(1, AimPoint);
        _ring.position = AimPoint + Vector3.up * 0.003f;
    }

    /// <summary>发射一枚（由扳机触发；测试脚本也可以直接调）。</summary>
    public void Fire()
    {
        if (_effects == null || _effects.Length == 0)
        {
            var source = FindFirstObjectByType<ProjectileBehaviour>(FindObjectsInactive.Include);
            _effects = source != null ? source.GetComponents<ISpellEffect>() : new ISpellEffect[0];
            if (_effects.Length == 0)
                Debug.LogWarning("[Wand] 场景里没有 ProjectileBehaviour，火球放不出来");
        }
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
        foreach (var e in _effects)
            e.OnSpellActivate(payload);
        Hand.Haptic(0.6f, 0.06f);
    }
}
