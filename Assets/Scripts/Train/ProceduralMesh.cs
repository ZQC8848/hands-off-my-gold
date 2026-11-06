using UnityEngine;

/// <summary>
/// 程序化网格组件的基类：编辑器里改参数立刻重建（[ExecuteAlways] + OnValidate），运行时调用 <see cref="Rebuild"/> 重建。
/// 编辑器和游戏走同一个 Build 函数，所以 Inspector 里看到的就是游戏里的结果。
/// 网格是运行时对象（不存进场景），场景加载或脚本重编译后自动重新生成。
/// </summary>
[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public abstract class ProceduralMesh : MonoBehaviour
{
    [Tooltip("调色板材质（TrainPalette）。所有火车和铁轨模块共用这一个。")]
    public Material paletteMaterial;

    Mesh _mesh;
    bool _dirty = true;
    readonly MeshBuilder _builder = new();

    public Mesh Mesh => _mesh;
    public int TriangleCount { get; private set; }

    protected abstract void Build(MeshBuilder b);

    /// <summary>参数改完后立即重建网格。</summary>
    public void Rebuild()
    {
        if (_mesh == null)
        {
            _mesh = new Mesh { name = GetType().Name, hideFlags = HideFlags.DontSave };
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }
        if (paletteMaterial != null)
            GetComponent<MeshRenderer>().sharedMaterial = paletteMaterial;
        _builder.Clear();
        Build(_builder);
        _builder.WriteTo(_mesh);
        TriangleCount = _builder.TriangleCount;
        _dirty = false;
        OnRebuilt();
    }

    /// <summary>网格重建之后调用，子类在这里更新挂点（乘客位、金币堆位置等）。</summary>
    protected virtual void OnRebuilt() { }

    protected virtual void OnEnable() => Rebuild();

    // OnValidate 里不能直接改 MeshFilter，标记一下，下一次 Update 再重建。
    protected virtual void OnValidate() => _dirty = true;

    protected virtual void Update()
    {
        if (_dirty)
            Rebuild();
    }

    protected virtual void OnDestroy()
    {
        if (_mesh == null)
            return;
        if (Application.isPlaying)
            Destroy(_mesh);
        else
            DestroyImmediate(_mesh);
    }
}
