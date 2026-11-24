using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 买下的道具（修复枪、石之锤、雷电弓）悬着没人拿时的金色透视描边（用户 2026-11-24：和法杖同款）。
/// 做法和 <see cref="Wand"/> 的描边一样：把网格复制两份叠在原处，一份只写模板，一份往外推一圈、只画在模板之外；
/// 两份都不做深度测试，隔着墙和家具也看得见。颜色、粗细和法杖的默认值相同。
/// </summary>
public class ToolOutline
{
    public static readonly Color Gold = new Color(1f, 0.85f, 0.4f, 1f);
    public const float Width = 0.006f;

    readonly List<GameObject> _parts = new();
    Material _mask, _edge, _clear;
    bool _on;
    static readonly Dictionary<Mesh, Mesh> s_Smooth = new();

    /// <summary>给 visual 下面所有的网格建描边（建好是关着的）。找不到 shader 时什么也不建。</summary>
    public ToolOutline(Transform visual)
    {
        var shader = Shader.Find("CallMeMerlin/WandOutline");
        if (shader == null)
        {
            Debug.LogWarning("[ToolOutline] 找不到 CallMeMerlin/WandOutline，道具没有描边");
            return;
        }
        _mask = new Material(shader) { renderQueue = 4000 };
        _mask.SetFloat("_Width", 0f);
        _mask.SetFloat("_ColorMask", 0f);
        _mask.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
        _mask.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Replace);
        _edge = new Material(shader) { renderQueue = 4001 };
        _edge.SetColor("_Color", Gold);
        _edge.SetFloat("_Width", Width);
        _edge.SetFloat("_ColorMask", 15f);
        _edge.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.NotEqual);
        _edge.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Keep);
        // 收尾：边画完之后把轮廓里的模板位清掉，不留给后面的渲染步骤（见 MinionOutline 里同一处的说明）
        _clear = new Material(shader) { renderQueue = 4002 };
        _clear.SetFloat("_Width", 0f);
        _clear.SetFloat("_ColorMask", 0f);
        _clear.SetFloat("_StencilComp", (float)UnityEngine.Rendering.CompareFunction.Always);
        _clear.SetFloat("_StencilPass", (float)UnityEngine.Rendering.StencilOp.Zero);
        foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.GetComponent<MeshRenderer>() == null)
                continue;
            var mesh = SmoothNormals(mf.sharedMesh);
            foreach (var mat in new[] { _mask, _edge, _clear })
            {
                var go = new GameObject(mat == _mask ? "OutlineMask" : mat == _edge ? "OutlineEdge" : "OutlineClear");
                go.transform.SetParent(mf.transform, false);
                go.layer = mf.gameObject.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                var mats = new Material[mesh.subMeshCount];
                for (int i = 0; i < mats.Length; i++)
                    mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                go.SetActive(false);
                _parts.Add(go);
            }
        }
    }

    public void Show(bool on)
    {
        if (on == _on)
            return;
        _on = on;
        foreach (var p in _parts)
            if (p != null) p.SetActive(on);
    }

    public void Dispose()
    {
        if (_mask != null) Object.Destroy(_mask);
        if (_edge != null) Object.Destroy(_edge);
        if (_clear != null) Object.Destroy(_clear);
    }

    /// <summary>同一位置的顶点共用平均后的法线（不然低模的硬边推出去会裂开）。网格不可读时原样返回。每个网格只算一次。</summary>
    static Mesh SmoothNormals(Mesh src)
    {
        if (!src.isReadable)
            return src;
        if (s_Smooth.TryGetValue(src, out var done) && done != null)
            return done;
        var mesh = Object.Instantiate(src);
        var verts = mesh.vertices;
        var normals = mesh.normals;
        if (normals.Length != verts.Length)
            return src;
        var sum = new Dictionary<Vector3Int, Vector3>();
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
        s_Smooth[src] = mesh;
        return mesh;
    }
}
