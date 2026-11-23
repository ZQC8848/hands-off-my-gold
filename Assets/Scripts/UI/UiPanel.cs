using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// 游戏里的一块平面界面（用户 2026-11-23 选的"深色圆角板"）：不透明的深色圆角底板、金色细描边、白字，
/// 主按钮是金色的。暂停菜单、商品说明、操作提示都用它搭，样子统一。
///
/// 全部是代码搭的网格和 TextMeshPro 的 3D 文字，不用 Canvas（Screen Space 的 Canvas 在 XR 里不显示，
/// World Space 的要另配一套射线和事件系统）。画在最前面（不做深度测试），先后靠 renderQueue：
/// 一块面板占 baseQueue 起的 20 个号，层号越大越靠前，文字在最上面。
///
/// 朝向：面板的 +Z 背对着看的人（文字的正面朝 -Z），所以摆的时候 forward = 面板位置 - 眼睛位置。
/// 淡入淡出、按钮的悬停都按不受暂停影响的时间走（暂停时 Time.timeScale 是 0）。
/// </summary>
public class UiPanel : MonoBehaviour
{
    // ---- 配色（sRGB）
    public static readonly Color Plate = new Color32(0x1C, 0x1C, 0x1E, 0xFF);
    public static readonly Color Gold = new Color32(0xFF, 0xC8, 0x1A, 0xFF);
    public static readonly Color ButtonGrey = new Color32(0x3A, 0x3A, 0x3D, 0xFF);
    public static readonly Color TextWhite = new Color32(0xFF, 0xFF, 0xFF, 0xFF);
    public static readonly Color TextDim = new Color32(0xB8, 0xB8, 0xBC, 0xFF);
    public static readonly Color TextDark = new Color32(0x1C, 0x1C, 0x1E, 0xFF);
    public static readonly Color Danger = new Color32(0xE2, 0x4B, 0x4B, 0xFF);
    public const string GoldHex = "#FFC81A";

    /// <summary>底板用的材质（CallMeMerlin/UiPanel）和文字用的字体、材质（画在最前面的那种）。GameUi 在启动时填。</summary>
    public static Material PanelMaterial;
    public static TMP_FontAsset Font;
    public static Material TextMaterial;
    public static bool Ready => PanelMaterial != null && Font != null && TextMaterial != null;

    /// <summary>
    /// 界面单独的层（"GameUi"）：渲染器里有一个排在最后的通道专门画它，这样夜市里晚画的半透明物体（灯笼的光晕、
    /// 封印球）不会盖在界面上。层不存在时（没运行过 CallMeMerlin/Setup Game UI）留在默认层。
    /// </summary>
    public static int Layer
    {
        get
        {
            if (s_Layer < 0)
            {
                s_Layer = LayerMask.NameToLayer("GameUi");
                if (s_Layer < 0) s_Layer = 0;
            }
            return s_Layer;
        }
    }
    static int s_Layer = -1;

    public class Button
    {
        public string name;
        public Vector2 center, size;
        public Transform root;
        public Material material;
        public TextMeshPro label;
        public System.Action onClick;
        public bool primary, enabled = true;
        public float hover;   // 0–1，悬停的过渡
        public Color color, textColor;
    }

    public readonly List<Button> Buttons = new();
    /// <summary>底板的大小（米）。</summary>
    public Vector2 Size { get; private set; }
    /// <summary>现在的不透明度 0–1，和要去的不透明度。</summary>
    public float Alpha { get; private set; }
    public float TargetAlpha { get; private set; }
    public bool Shown => TargetAlpha > 0f;
    /// <summary>射线现在指着的按钮（没有是 null）。</summary>
    public Button Hovered { get; private set; }
    public float fadeSeconds = 0.15f;
    /// <summary>出现时从这个比例放大到 1。</summary>
    public float popFrom = 0.9f;

    int _queue;
    Material _textMat;
    readonly List<Material> _materials = new();
    readonly List<TextMeshPro> _texts = new();
    readonly List<float> _textAlpha = new();
    readonly List<Mesh> _meshes = new();
    float _appliedAlpha = -1f;
    Vector3 _scale = Vector3.one;

    static readonly int ColorId = Shader.PropertyToID("_Color"), AlphaId = Shader.PropertyToID("_Alpha");

    public static UiPanel Create(string name, int baseQueue, Transform parent = null)
    {
        var go = new GameObject(name);
        go.layer = Layer;
        if (parent != null)
            go.transform.SetParent(parent, false);
        var p = go.AddComponent<UiPanel>();
        p._queue = baseQueue;
        p._textMat = new Material(TextMaterial) { renderQueue = baseQueue + 15 };
        go.SetActive(false);
        return p;
    }

    /// <summary>底板：深色圆角矩形，外面一圈金色细边。</summary>
    public void AddPlate(Vector2 size, float radius, float outline = 0.004f)
    {
        Size = size;
        AddRect("Outline", Vector2.zero, size + Vector2.one * outline * 2f, radius + outline, Gold, 0);
        AddRect("Plate", Vector2.zero, size, radius, Plate, 1);
    }

    /// <summary>一块圆角矩形。layer 0–14，越大越靠前。返回它的材质（要改颜色时用）。</summary>
    public Material AddRect(string name, Vector2 center, Vector2 size, float radius, Color color, int layer, Transform parent = null)
    {
        var mesh = RoundedRect(size, radius, color);
        _meshes.Add(mesh);
        return AddMesh(name, mesh, center, layer, parent);
    }

    /// <summary>一个圆（金币图标用）。</summary>
    public Material AddDisc(string name, Vector2 center, float radius, Color color, int layer, Transform parent = null)
    {
        return AddRect(name, center, Vector2.one * radius * 2f, radius, color, layer, parent);
    }

    /// <summary>一个空的分组（里面的东西一起挪）。</summary>
    public Transform AddGroup(string name, Vector2 center)
    {
        var t = new GameObject(name).transform;
        t.gameObject.layer = Layer;
        t.SetParent(transform, false);
        t.localPosition = new Vector3(center.x, center.y, 0f);
        return t;
    }

    Material AddMesh(string name, Mesh mesh, Vector2 center, int layer, Transform parent)
    {
        var go = new GameObject(name);
        go.layer = Layer;
        go.transform.SetParent(parent != null ? parent : transform, false);
        go.transform.localPosition = new Vector3(center.x, center.y, 0f);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        var m = new Material(PanelMaterial) { renderQueue = _queue + Mathf.Clamp(layer, 0, 14) };
        r.sharedMaterial = m;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        _materials.Add(m);
        return m;
    }

    /// <summary>
    /// 一段文字。capHeight 是大写字母的高度（米）；box 是排版的范围（米），超出宽度会换行。
    /// 支持 TextMeshPro 的富文本（比如把按键名标成金色）。
    /// </summary>
    public TextMeshPro AddText(string text, Vector2 center, Vector2 box, float capHeight, Color color,
        bool bold = true, TextAlignmentOptions align = TextAlignmentOptions.Center, Transform parent = null)
    {
        var go = new GameObject("Text");
        go.layer = Layer;
        go.transform.SetParent(parent != null ? parent : transform, false);
        // 文字的物体缩到 1%，字号和范围放大 100 倍：TextMeshPro 的字号太小时排版精度不够
        const float k = 0.01f;
        go.transform.localPosition = new Vector3(center.x, center.y, 0f);
        go.transform.localScale = Vector3.one * k;
        var t = go.AddComponent<TextMeshPro>();
        t.font = Font;
        t.fontSharedMaterial = _textMat;
        t.rectTransform.sizeDelta = box / k;
        // 大写字母的高度大约是字号的 0.7 倍；3D 文字里字号 10 是 1 个单位
        t.fontSize = capHeight / k * 10f / 0.7f;
        t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        t.alignment = align;
        t.color = color;
        t.textWrappingMode = TextWrappingModes.Normal;
        t.overflowMode = TextOverflowModes.Overflow;
        t.richText = true;
        t.raycastTarget = false;
        t.text = text;
        var r = t.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        _texts.Add(t);
        _textAlpha.Add(color.a);
        return t;
    }

    public Button AddButton(string label, Vector2 center, Vector2 size, bool primary, System.Action onClick)
    {
        var root = new GameObject("Button " + label).transform;
        root.gameObject.layer = Layer;
        root.SetParent(transform, false);
        root.localPosition = new Vector3(center.x, center.y, 0f);
        var b = new Button
        {
            name = label, center = center, size = size, root = root, primary = primary, onClick = onClick,
            color = primary ? Gold : ButtonGrey, textColor = primary ? TextDark : TextWhite,
        };
        b.material = AddRect("Fill", Vector2.zero, size, size.y * 0.42f, Color.white, 5, root);
        b.label = AddText(label, Vector2.zero, size, size.y * 0.36f, b.textColor, true, TextAlignmentOptions.Center, root);
        Buttons.Add(b);
        Paint(b);
        return b;
    }

    public void SetEnabled(Button b, bool on)
    {
        if (b.enabled == on)
            return;
        b.enabled = on;
        Paint(b);
    }

    /// <summary>按钮的底色或文字改了之后重新上色。</summary>
    public void Repaint(Button b) => Paint(b);

    void Paint(Button b)
    {
        Color c = b.color;
        if (!b.enabled)
            c = Color.Lerp(Plate, ButtonGrey, 0.45f);
        else
            c = Color.Lerp(c, Color.white, b.hover * (b.primary ? 0.35f : 0.22f));
        // 材质的颜色属性引擎自己会转成线性值，这里不能再转一次（顶点颜色才要自己转）
        b.material.SetColor(ColorId, c);
        Color tc = b.enabled ? b.textColor : new Color(0.45f, 0.45f, 0.47f, 1f);
        int i = _texts.IndexOf(b.label);
        if (i >= 0)
            _textAlpha[i] = tc.a;
        tc.a *= Alpha;
        b.label.color = tc;
        b.root.localScale = Vector3.one * (1f + 0.05f * b.hover);
    }

    // ---------------------------------------------------------------- 显示、隐藏

    public void Show()
    {
        TargetAlpha = 1f;
        if (!gameObject.activeSelf)
        {
            Alpha = 0f;
            _appliedAlpha = -1f;
            gameObject.SetActive(true);
            Apply();
        }
    }

    public void Hide(bool instant = false)
    {
        TargetAlpha = 0f;
        Hovered = null;
        if (instant)
        {
            Alpha = 0f;
            gameObject.SetActive(false);
        }
    }

    /// <summary>面板整体的大小（出现时的放大动画在它上面再乘一个系数）。</summary>
    public void SetScale(float s) => _scale = Vector3.one * s;

    void LateUpdate()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        Alpha = Mathf.MoveTowards(Alpha, TargetAlpha, dt / Mathf.Max(0.01f, fadeSeconds));
        foreach (var b in Buttons)
        {
            float want = b == Hovered && b.enabled ? 1f : 0f;
            if (!Mathf.Approximately(b.hover, want))
            {
                b.hover = Mathf.MoveTowards(b.hover, want, dt / 0.08f);
                Paint(b);
            }
        }
        Apply();
        if (TargetAlpha <= 0f && Alpha <= 0f)
            gameObject.SetActive(false);
    }

    void Apply()
    {
        float e = 1f - (1f - Alpha) * (1f - Alpha);
        transform.localScale = _scale * Mathf.Lerp(popFrom, 1f, e);
        if (Mathf.Approximately(Alpha, _appliedAlpha))
            return;
        _appliedAlpha = Alpha;
        foreach (var m in _materials)
            m.SetFloat(AlphaId, Alpha);
        for (int i = 0; i < _texts.Count; i++)
            _texts[i].alpha = _textAlpha[i] * Alpha;
    }

    // ---------------------------------------------------------------- 射线

    /// <summary>
    /// 一条射线（世界坐标）和这块面板的交点。打在底板范围内（含一点余量）返回 true；
    /// distance 是沿射线的距离，button 是指着的按钮（没有是 null）。
    /// </summary>
    public bool Raycast(Ray ray, out float distance, out Button button)
    {
        distance = 0f;
        button = null;
        if (!Shown)
            return false;
        Vector3 o = transform.InverseTransformPoint(ray.origin), d = transform.InverseTransformDirection(ray.direction);
        if (Mathf.Abs(d.z) < 1e-5f)
            return false;
        float t = -o.z / d.z;
        if (t <= 0f)
            return false;
        Vector3 p = o + d * t;
        const float margin = 0.03f;
        if (Mathf.Abs(p.x) > Size.x * 0.5f + margin || Mathf.Abs(p.y) > Size.y * 0.5f + margin)
            return false;
        distance = Vector3.Distance(ray.origin, transform.TransformPoint(p));
        foreach (var b in Buttons)
            if (b.enabled && Mathf.Abs(p.x - b.center.x) <= b.size.x * 0.5f && Mathf.Abs(p.y - b.center.y) <= b.size.y * 0.5f + 0.005f)
            {
                button = b;
                break;
            }
        return true;
    }

    public void SetHovered(Button b) => Hovered = b;

    // ---------------------------------------------------------------- 网格

    /// <summary>场景是线性色彩空间时，顶点颜色和材质颜色要先转成线性值，画出来才是想要的颜色。</summary>
    public static Color Linear(Color c) => QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c;

    /// <summary>以原点为中心的圆角矩形，在 XY 平面上。</summary>
    public static Mesh RoundedRect(Vector2 size, float radius, Color color, int cornerSegments = 8)
    {
        radius = Mathf.Min(radius, Mathf.Min(size.x, size.y) * 0.5f);
        var verts = new List<Vector3> { Vector3.zero };
        float hx = size.x * 0.5f - radius, hy = size.y * 0.5f - radius;
        for (int c = 0; c < 4; c++)
        {
            Vector2 corner = new Vector2(c == 0 || c == 3 ? hx : -hx, c < 2 ? hy : -hy);
            for (int i = 0; i <= cornerSegments; i++)
            {
                float a = (c * 90f + i * 90f / cornerSegments) * Mathf.Deg2Rad;
                verts.Add(new Vector3(corner.x + Mathf.Cos(a) * radius, corner.y + Mathf.Sin(a) * radius, 0f));
            }
        }
        int n = verts.Count - 1;
        var tris = new int[n * 3];
        for (int i = 0; i < n; i++)
        {
            tris[i * 3] = 0;
            tris[i * 3 + 1] = 1 + (i + 1) % n;
            tris[i * 3 + 2] = 1 + i;
        }
        var colors = new Color[verts.Count];
        Color lin = Linear(color);
        for (int i = 0; i < colors.Length; i++)
            colors[i] = lin;
        var mesh = new Mesh { name = "UiRect" };
        mesh.SetVertices(verts);
        mesh.SetColors(colors);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    void OnDestroy()
    {
        foreach (var m in _materials)
            if (m != null) Destroy(m);
        foreach (var m in _meshes)
            if (m != null) Destroy(m);
        if (_textMat != null) Destroy(_textMat);
    }
}
