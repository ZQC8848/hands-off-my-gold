using UnityEngine;

/// <summary>
/// 法杖：握在一只手柄上，扳机发射。现在只有火杖（点射火球），之后加蓄力和水、风、土三根。
///  - 杖跟着手柄走；从杖尖沿杖的方向瞄准，瞄准方向附近有小人时轻微吸附到它身上；
///  - 一条淡淡的指示线从杖尖连到落点，落点有一个光圈；
///  - 扣扳机（越过阈值的那一下）发射一枚火球：复用原来 Projectile 法术的特效和伤害（落点有溅射），手柄震一下。
/// 法术效果直接调用场景里 ProjectileBehaviour 物体上的效果组件，不经过原来的手势识别。
/// </summary>
public class Wand : MonoBehaviour
{
    public bool leftHand;
    public MagicElement element = MagicElement.Fire;

    [Header("握持")]
    [Tooltip("杖相对手柄的位置和朝向：让杖看起来握在手里、指向手柄指的方向。")]
    public Vector3 gripOffset = new Vector3(0f, -0.02f, 0.02f);
    public Vector3 gripEuler = new Vector3(-10f, 0f, 0f);
    [Tooltip("杖尖离握的位置多远（米）。模型总长 0.41，握在离底部 0.075 的地方。")]
    public float tipDistance = 0.335f;
    [Tooltip("握的位置离模型底部多远（米）。")]
    public float gripHeight = 0.075f;
    [Tooltip("法杖的模型（留空就用一个临时的细长方块）。")]
    public GameObject model;

    [Header("发射")]
    [Tooltip("两发之间的最短间隔（秒）。")]
    public float fireInterval = 0.28f;
    public float projectileSpeed = 9f, maxDistance = 12f;

    [Header("瞄准辅助")]
    [Tooltip("瞄准方向这么多度以内的小人会被吸附（取最近瞄准线的一个）。")]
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
    /// <summary>这一帧手柄在追踪、杖显示着。</summary>
    public bool Visible { get; private set; }

    Transform _visual, _ring;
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
        bool show = s.tracked || Hand.Override.HasValue;
        Visible = show;
        _visual.gameObject.SetActive(show);
        _line.enabled = show;
        _ring.gameObject.SetActive(show);
        if (!show)
        {
            _triggerDown = false;
            return;
        }
        Quaternion rot = s.rotation * Quaternion.Euler(gripEuler);
        Vector3 grip = s.position + s.rotation * gripOffset;
        Grip = grip;
        Rotation = rot;
        _visual.SetPositionAndRotation(grip, rot);
        Tip = grip + rot * Vector3.forward * tipDistance;
        UpdateAim(rot * Vector3.forward);

        _cooldown -= Time.deltaTime;
        bool down = s.triggerDown;
        if (down && !_triggerDown && _cooldown <= 0f)
            Fire();
        _triggerDown = down;
    }

    /// <summary>沿杖的方向瞄准；附近有小人就吸附到它身上。然后找落点。</summary>
    void UpdateAim(Vector3 forward)
    {
        Vector3 dir = forward;
        var director = MinionDirector.Instance;
        if (director != null && assistAngle > 0f)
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
