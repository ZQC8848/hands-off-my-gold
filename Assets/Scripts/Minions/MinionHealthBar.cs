using UnityEngine;

/// <summary>
/// 小人头顶的血条：只有大块头和雇佣兵有。平时隐藏，受伤后显示几秒；始终正对相机。
/// 两个方片：深色底和上面一条按血量缩短的彩色条（血多是绿的，少了变黄、变红）。
/// </summary>
public class MinionHealthBar : MonoBehaviour
{
    public float showSeconds = 2.5f;
    /// <summary>血条的宽、高（米，真实尺寸）和离小人头顶的高度（小人自己的单位）。</summary>
    public float width = 0.09f, height = 0.012f, headOffset = 2.9f;

    Transform _fill;
    MeshRenderer _fillRenderer, _backRenderer;
    MaterialPropertyBlock _block;
    Minion _owner;
    float _left;
    static Material s_Material;
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");

    public static MinionHealthBar Create(Minion owner)
    {
        var go = new GameObject("HealthBar");
        go.transform.SetParent(owner.transform, false);
        var bar = go.AddComponent<MinionHealthBar>();
        bar._owner = owner;
        if (s_Material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            s_Material = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
        }
        bar._block = new MaterialPropertyBlock();
        bar._backRenderer = Quad(go.transform, "Back", new Color(0.08f, 0.08f, 0.1f), 0f);
        bar._fillRenderer = Quad(go.transform, "Fill", Color.green, -0.0005f);
        bar._fill = bar._fillRenderer.transform;
        go.SetActive(false);
        return bar;
    }

    static MeshRenderer Quad(Transform parent, string name, Color color, float z)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        q.name = name;
        Destroy(q.GetComponent<Collider>());
        q.transform.SetParent(parent, false);
        q.transform.localPosition = new Vector3(0f, 0f, z);
        var r = q.GetComponent<MeshRenderer>();
        r.sharedMaterial = s_Material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        var block = new MaterialPropertyBlock();
        block.SetColor(BaseColor, color);
        r.SetPropertyBlock(block);
        return r;
    }

    /// <summary>显示血条（fraction 是剩余血量的比例），几秒后自动隐藏。</summary>
    public void Show(float fraction)
    {
        fraction = Mathf.Clamp01(fraction);
        _left = showSeconds;
        gameObject.SetActive(true);
        // 小人整体缩放过，这里除回去，让血条保持真实尺寸
        float s = Mathf.Max(_owner.transform.lossyScale.y, 1e-4f);
        transform.localPosition = new Vector3(0f, headOffset, 0f);
        transform.localScale = Vector3.one / s;
        _backRenderer.transform.localScale = new Vector3(width + 0.006f, height + 0.006f, 1f);
        _fill.localScale = new Vector3(width * fraction, height, 1f);
        _fill.localPosition = new Vector3(-width * (1f - fraction) * 0.5f, 0f, -0.0005f);
        Color c = fraction > 0.5f ? Color.Lerp(Color.yellow, Color.green, (fraction - 0.5f) * 2f) : Color.Lerp(Color.red, Color.yellow, fraction * 2f);
        _block.SetColor(BaseColor, c);
        _fillRenderer.SetPropertyBlock(_block);
    }

    public void Hide() => gameObject.SetActive(false);

    void LateUpdate()
    {
        _left -= Time.deltaTime;
        if (_left <= 0f)
        {
            Hide();
            return;
        }
        var cam = Camera.main;
        if (cam != null)
            transform.rotation = Quaternion.LookRotation(transform.position - cam.transform.position, Vector3.up);
    }
}
