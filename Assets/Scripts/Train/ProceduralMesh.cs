using System.Collections.Generic;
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
    readonly MeshBuilder _partBuilder = new();
    readonly Dictionary<string, Mesh> _parts = new();

    public Mesh Mesh => _mesh;
    public int TriangleCount { get; private set; }

    protected abstract void Build(MeshBuilder b);

    /// <summary>主网格之后调用，子类在这里用 <see cref="BuildPart"/> 生成会动的部件。</summary>
    protected virtual void BuildParts() { }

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
        OnBuilt(_builder);
        _builder.WriteTo(_mesh);
        TriangleCount = _builder.TriangleCount;
        BuildParts();
        _dirty = false;
        OnRebuilt();
    }

    /// <summary>
    /// 生成一个会动的部件（车轮、连杆等）：在子物体 name 上单独放一个网格，pivot 是子物体在本物体里的位置，
    /// build 里照常用本物体的局部坐标加几何体，构建器会自动换算到以 pivot 为原点。
    /// 子物体的旋转不会被重置，所以动画转到一半时重建也不会跳。
    /// </summary>
    protected Transform BuildPart(string name, Vector3 pivot, System.Action<MeshBuilder> build)
    {
        var t = transform.Find(name);
        if (t == null)
        {
            t = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)).transform;
            t.SetParent(transform, false);
        }
        t.localPosition = pivot;
        if (!_parts.TryGetValue(name, out var mesh) || mesh == null)
        {
            mesh = new Mesh { name = GetType().Name + "." + name, hideFlags = HideFlags.DontSave };
            _parts[name] = mesh;
        }
        t.GetComponent<MeshFilter>().sharedMesh = mesh;
        if (paletteMaterial != null)
            t.GetComponent<MeshRenderer>().sharedMaterial = paletteMaterial;
        _partBuilder.Clear();
        _partBuilder.Transform = Matrix4x4.Translate(-pivot);
        build(_partBuilder);
        _partBuilder.WriteTo(mesh);
        TriangleCount += _partBuilder.TriangleCount;
        return t;
    }

    /// <summary>主网格的几何体加完、还没写进网格时调用，子类可以在这里拿构建器里的数据另作他用（铁轨把它切成一节一节）。</summary>
    protected virtual void OnBuilt(MeshBuilder b) { }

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
        Release(_mesh);
        foreach (var m in _parts.Values)
            Release(m);
        _parts.Clear();
    }

    static void Release(Mesh m)
    {
        if (m == null)
            return;
        if (Application.isPlaying)
            Destroy(m);
        else
            DestroyImmediate(m);
    }
}
