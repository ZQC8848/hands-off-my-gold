using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人的透视描边：隔着墙、家具、火车都看得见的一圈边，和悬着的法杖是同一种做法（shader CallMeMerlin/WandOutline），颜色不同。
/// 把身上每个正在显示的网格复制两份叠在原处：一份只写模板（自己的轮廓），一份沿法线往外推一圈、只画在模板之外。
/// 蒙皮网格的两份共用原来的骨骼，跟着动作一起动。现在用在火车司机身上，以后友军也用它（代替脚下光圈）。
/// </summary>
public class MinionOutline : MonoBehaviour
{
    [Tooltip("描边的 shader（CallMeMerlin/WandOutline）；不填就按名字找。")]
    public Shader outlineShader;
    public Color color = new Color(0.35f, 0.85f, 1f, 1f);
    [Tooltip("现实里的宽度（米）；离远了跟着变细，但不会细过、粗过下面两个屏幕比例。")]
    public float width = 0.004f;
    public float minScreen = 0.0015f, maxScreen = 0.008f;

    readonly List<GameObject> _copies = new();
    Material _mask, _edge, _clear;

    void Start() => Build();

    void OnDestroy()
    {
        if (_mask != null) Destroy(_mask);
        if (_edge != null) Destroy(_edge);
        if (_clear != null) Destroy(_clear);
    }

    /// <summary>描边的颜色（比如罢工时变灰）。</summary>
    public void SetColor(Color c)
    {
        color = c;
        if (_edge != null)
            _edge.SetColor("_Color", c);
    }

    public void SetVisible(bool on)
    {
        foreach (var go in _copies)
            if (go != null) go.SetActive(on);
    }

    /// <summary>重新生成描边（换了帽子之类的外形之后调用）。</summary>
    public void Build()
    {
        foreach (var go in _copies)
            if (go != null) Destroy(go);
        _copies.Clear();
        var shader = outlineShader != null ? outlineShader : Shader.Find("CallMeMerlin/WandOutline");
        if (shader == null)
        {
            Debug.LogWarning("[MinionOutline] 找不到 CallMeMerlin/WandOutline，没有描边");
            return;
        }
        if (_mask == null)
        {
            // 队列和法杖的描边一样：所有遮罩先画，再画所有的边
            _mask = new Material(shader) { renderQueue = 4000 };
            _mask.SetFloat("_Width", 0f);
            _mask.SetFloat("_ColorMask", 0f);
            _mask.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
            _mask.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
            // 收尾：边画完之后把轮廓里的模板位清掉。不清的话这一位一直留到后面的渲染步骤：夜市那一层要求模板正好等于 1，
            // 轮廓范围里多了这一位就全被裁掉 —— 商品球、锁链盖不到样品身上，样品的脸（半透明）也画不出来（用户 2026-11-24）
            _clear = new Material(shader) { renderQueue = 4002 };
            _clear.SetFloat("_Width", 0f);
            _clear.SetFloat("_ColorMask", 0f);
            _clear.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
            _clear.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Zero);
            _edge = new Material(shader) { renderQueue = 4001 };
            _edge.SetFloat("_ColorMask", 15f);
            _edge.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
            _edge.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);
        }
        _edge.SetColor("_Color", color);
        _edge.SetFloat("_Width", width);
        _edge.SetFloat("_MinScreen", minScreen);
        _edge.SetFloat("_MaxScreen", maxScreen);

        foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>())
        {
            if (smr.sharedMesh == null || !smr.enabled)
                continue;
            foreach (var mat in new[] { _mask, _edge, _clear })
            {
                var go = new GameObject(mat == _mask ? "OutlineMask" : mat == _edge ? "OutlineEdge" : "OutlineClear");
                go.transform.SetParent(smr.transform.parent, false);
                go.transform.SetLocalPositionAndRotation(smr.transform.localPosition, smr.transform.localRotation);
                go.transform.localScale = smr.transform.localScale;
                go.layer = smr.gameObject.layer;
                var copy = go.AddComponent<SkinnedMeshRenderer>();
                copy.sharedMesh = smr.sharedMesh; // 身体本来就是平滑法线，直接用
                copy.bones = smr.bones;
                copy.rootBone = smr.rootBone;
                copy.localBounds = smr.localBounds;
                copy.updateWhenOffscreen = smr.updateWhenOffscreen;
                Setup(copy, mat, smr.sharedMesh.subMeshCount);
                _copies.Add(go);
            }
        }
        foreach (var mf in GetComponentsInChildren<MeshFilter>())
        {
            var source = mf.GetComponent<MeshRenderer>();
            if (mf.sharedMesh == null || source == null || !source.enabled || _copies.Contains(mf.gameObject))
                continue;
            var mesh = SmoothNormals(mf.sharedMesh);
            foreach (var mat in new[] { _mask, _edge, _clear })
            {
                var go = new GameObject(mat == _mask ? "OutlineMask" : mat == _edge ? "OutlineEdge" : "OutlineClear");
                go.transform.SetParent(mf.transform, false);
                go.layer = mf.gameObject.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                Setup(go.AddComponent<MeshRenderer>(), mat, mesh.subMeshCount);
                _copies.Add(go);
            }
        }
    }

    static void Setup(Renderer r, Material mat, int subMeshes)
    {
        var mats = new Material[subMeshes];
        for (int i = 0; i < subMeshes; i++)
            mats[i] = mat;
        r.sharedMaterials = mats;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
    }

    /// <summary>复制一份网格，同一位置的顶点共用平均后的法线（硬边的低模往外推会裂开）。网格不可读时原样返回。</summary>
    static Mesh SmoothNormals(Mesh src)
    {
        if (!src.isReadable)
            return src;
        var mesh = Instantiate(src);
        var verts = mesh.vertices;
        var normals = mesh.normals;
        var sum = new Dictionary<Vector3Int, Vector3>();
        Vector3Int Key(Vector3 v) => new Vector3Int(Mathf.RoundToInt(v.x * 2000f), Mathf.RoundToInt(v.y * 2000f), Mathf.RoundToInt(v.z * 2000f));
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
}
