using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Random = UnityEngine.Random;

/// <summary>
/// 可被法术逐步打碎的墙：预切割成 Voronoi 碎块，命中后裂纹从命中点沿碎块边界蔓延，受力够了的碎块脱落。
///
/// 两种用法：
/// - 编辑器原型：挂在一个缩放过的 Cube 上，Awake 时按网格尺寸自动搭建，实心灰色。
/// - 真实墙（RoomWalls 运行时创建）：调用 <see cref="Build"/> 传入墙面矩形，overlay 模式下完好部分只写深度、
///   颜色 alpha 为 0（透视里看到的就是真墙），只有裂纹叠加上去；碎块脱落后才换成灰色实心材质。
///
/// 墙面坐标：墙的局部 x-y 平面，单位米，原点在墙的左下角（UV2 和命中点都用这个坐标）。墙厚沿局部 +z，
/// 正面（-z 那一面）朝玩家。
///
/// 预切割：种子在网格上，每格一个，格内偏移由整数哈希（PCG）算出。VoronoiCrackWall shader 用同一个哈希
/// 算出同一组种子，所以画出的裂纹就是碎块的真实切缝，墙多大都可以。每个种子的 Voronoi 单元由墙面矩形依次
/// 被它和周围 5x5 格种子的中垂线裁剪得到，再沿墙厚挤出成棱柱。
///
/// 伤害：每次冲击是一个高斯面积伤害（见 <see cref="SpellImpact"/>），碎块按冲击中心到它表面的 3D 距离受力，
/// 累计受力超过 fragmentStrength 就脱落；打开 enableCollapse 时，剩下的碎块少于 collapseRemaining 会整面墙塌掉。墙没有总血量。
/// 同一处重复命中主要加深裂纹（命中点附近的缝变宽），半径只稍微扩大。
/// 脱落的碎块沿墙面法线朝远离施法者的一侧推出、抛起后落地，静止一段时间再缩小消失。
///
/// 渲染：还在墙上的碎块不各自画，而是每面墙合并成一个 mesh（"Intact"，submesh 0 墙面、1 切面），一面墙 2 个
/// draw call；碎块脱落时才给它自己加 MeshRenderer，同时把合并 mesh 去掉它重建一次（同一帧多块脱落只重建一次）。
/// 碰撞体仍然每块一个，命中检测和脱落都靠它。
///
/// 洞后面：holeMaskMaterial 不为空时，墙背面放一块写 stencil 的遮罩，ArenaPortal 的竞技场只在 stencil 区域里画，
/// 完好的碎块写了深度会挡住它，所以竞技场只从洞里露出来。
/// </summary>
public class BreakableWall : MonoBehaviour, ISpellDamageable
{
    const int MaxHits = 16;

    /// <summary>任意一面墙第一次被打出洞时触发（ArenaPortal 用它激活竞技场）。</summary>
    public static event Action<BreakableWall> FirstBreach;
    static bool s_AnyBreach;

    [Header("材质")]
    [Tooltip("墙面材质（VoronoiCrackWall）。为空时用自身 MeshRenderer 的材质。")]
    public Material crackMaterial;
    [Tooltip("切面材质。")]
    public Material insideMaterial;
    [Tooltip("还连在墙上的碎块的切面材质（WallInside 着色器：商店传送门的门洞里不画）。为空时用 insideMaterial。")]
    public Material insideAttachedMaterial;
    [Tooltip("写 stencil 的洞口遮罩材质，为空时不放遮罩（洞后面什么都不显示）。")]
    public Material holeMaskMaterial;
    [Tooltip("真实墙：完好部分透明（只写深度），只叠加裂纹；碎块脱落后换成实心灰色。")]
    public bool overlayOnRealSurface;

    [Header("预切割")]
    [Tooltip("网格边长（米），每格一个 Voronoi 种子，约等于碎块大小。")]
    public float cellSize = 0.45f;
    [Tooltip("固定随机种子，同一个值每次切出同样的图案。")]
    public int patternSeed = 1234;
    [Tooltip("种子在格子内的抖动比例。0 是规则网格，1 是完全随机。")]
    [Range(0f, 1f)] public float jitter = 0.85f;

    [Header("受力")]
    [Tooltip("碎块累计受力达到这个值就脱落。各法术对墙的伤害见它们的 WallDamageProfile（峰值伤害 + 高斯 σ）。")]
    public float fragmentStrength = 25f;
    [Tooltip("打掉足够多碎块后整面墙塌掉。关掉时墙只会被一块块打掉。")]
    public bool enableCollapse = false;
    [Tooltip("剩余碎块比例低于这个值时整面墙塌掉（enableCollapse 打开时才生效）。")]
    [Range(0f, 1f)] public float collapseRemaining = 0.35f;

    [Header("裂纹")]
    [Tooltip("裂纹蔓延范围 = 冲击在墙面上的作用半径（2.5σ，冲击中心离墙越远越小）。打在已有裂纹上时，"
             + "范围只在原有基础上再扩大这次作用半径的这个比例；伤害主要用来加深裂纹。")]
    [Range(0f, 1f)] public float repeatHitGrowFraction = 0.15f;
    public float crackMaxRadius = 2.5f;
    [Tooltip("墙面上冲击点的伤害每点让裂纹加深多少。深度 0 是细缝，越深命中点附近的缝越宽。")]
    public float crackDepthPerDamage = 0.03f;
    public float crackMaxDepth = 2.5f;
    [Tooltip("距离已有命中点小于这个值时，合并成同一处裂纹。")]
    public float crackMergeDistance = 0.3f;
    [Tooltip("裂纹半径扩大到目标值的速度（米/秒）。")]
    public float crackSpreadSpeed = 2.5f;
    [Tooltip("裂纹加深到目标值的速度（每秒）。")]
    public float crackDeepenSpeed = 6f;

    [Header("碎块")]
    [Tooltip("碎块脱落时沿墙面法线、朝远离施法者一侧的速度（米/秒）。")]
    public float pushSpeed = 1.6f;
    [Tooltip("脱落时额外向上的速度（米/秒），让碎块先抛起再落地。")]
    public float upSpeed = 0.8f;
    [Tooltip("沿墙面方向的随机散开速度（米/秒）。")]
    public float scatterSpeed = 0.5f;
    [Tooltip("落地静止后再停留多久才开始缩小（秒）。")]
    public float restSeconds = 2f;
    [Tooltip("一直没有静止下来时，最多存在多久（秒）。")]
    public float maxLifetime = 8f;
    public float shrinkSeconds = 0.6f;
    [Tooltip("密度（kg/m³），用来算碎块质量。")]
    public float density = 1500f;
    [Tooltip("墙底下没有碰撞体时（MR 里没有地板），自动在墙底高度放一块不可见的地板。")]
    public bool createFloorIfMissing = true;

    class Piece
    {
        public GameObject go;
        public Mesh mesh;
        public Vector2 seed; // 墙面坐标
        public Collider collider;
        public float stress;
        public float volume;
        public bool attached = true;
        /// <summary>修复枪刚把它补回去，样子还在飞回来的路上：逻辑上已经在墙上了（挡路、算入口），画面上等它飞到位再并进墙里。</summary>
        public bool arriving;
        public Vector3 restLocal;   // 在墙里的位置（墙的局部坐标），补回去时用
        public float area;          // 墙面上占多大（平方米）
        // 合并 mesh 用：顶点已平移到墙的局部坐标。
        public Vector3[] vertices;
        public Vector3[] normals;
        public Vector2[] uv0;
        public Vector2[] uv2;
        public int[] outerTriangles;
        public int[] cutTriangles;
    }

    readonly List<Piece> _pieces = new List<Piece>();
    readonly Vector4[] _hitArray = new Vector4[MaxHits];
    readonly float[] _hitTargetRadius = new float[MaxHits];
    readonly float[] _hitTargetDepth = new float[MaxHits];
    int _hitCount;
    int _attachedCount;
    bool _collapsed;
    bool _built;
    Vector3 _origin;          // 墙面坐标原点（墙的左下前角，局部坐标）
    Material _attachedMaterial;
    Material _detachedMaterial;
    Material _insideMaterial;
    Material _insideAttached;   // 墙上碎块侧面的材质（这面墙自己的一份，门洞规则要按墙改）
    Material _holeMask;         // 洞口遮罩的材质（同上）
    bool _marketView;
    readonly List<Collider> _marketDisabled = new List<Collider>();
    Mesh _intactMesh;
    bool _intactDirty;
    readonly List<Collider> _detachedColliders = new List<Collider>();
    readonly Material[] _uniformTargets = new Material[2];
    readonly List<Vector3> _combinedVertices = new List<Vector3>();
    readonly List<Vector3> _combinedNormals = new List<Vector3>();
    readonly List<Vector2> _combinedUv0 = new List<Vector2>();
    readonly List<Vector2> _combinedUv2 = new List<Vector2>();
    readonly List<int> _combinedOuter = new List<int>();
    readonly List<int> _combinedCut = new List<int>();

    static readonly int WallHitsId = Shader.PropertyToID("_WallHits");
    static readonly int WallHitCountId = Shader.PropertyToID("_WallHitCount");
    static readonly int CellSizeId = Shader.PropertyToID("_CellSize");
    static readonly int JitterId = Shader.PropertyToID("_Jitter");
    static readonly int PatternSeedId = Shader.PropertyToID("_PatternSeed");
    static readonly int OverlayId = Shader.PropertyToID("_Overlay");
    static readonly int WallShocksId = Shader.PropertyToID("_WallShocks");
    static readonly int WallShockCountId = Shader.PropertyToID("_WallShockCount");

    // 冲击波：墙面上从撞击点扩出去的一圈亮环（xy = 墙面坐标，z = 当前半径，w = 强度 1 → 0）
    const int MaxShocks = 4;
    readonly Vector4[] _shocks = new Vector4[MaxShocks];
    readonly float[] _shockAge = new float[MaxShocks];
    int _shockCount;
    [Header("冲击波（小人在墙外撞墙）")]
    [Tooltip("亮环扩到多大（米）、用多久（秒）。")]
    public float shockRadius = 1.1f, shockSeconds = 0.5f;
    Vector3? _pushOverride;   // 这次脱落的碎块朝哪边飞（世界方向）；空 = 远离相机

    public bool IsCollapsed => _collapsed;
    public int PieceCount => _pieces.Count;
    /// <summary>预切割时的墙体包围盒（墙的局部坐标）。</summary>
    public Bounds LocalBounds { get; private set; }

    void Awake()
    {
        // 编辑器原型：缩放过的 Cube。墙的缩放折算进尺寸后归一：墙面坐标就是米，碎块作为子物体不会被拉伸。
        var mf = GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null)
            return;
        var scale = transform.localScale;
        transform.localScale = Vector3.one;
        var src = mf.sharedMesh.bounds;
        var bounds = new Bounds(Vector3.Scale(src.center, scale),
            Vector3.Scale(src.size, new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z))));
        var meshRenderer = GetComponent<MeshRenderer>();
        if (crackMaterial == null && meshRenderer != null)
            crackMaterial = meshRenderer.sharedMaterial;
        Build(bounds);

        // 原来的整块墙不再渲染，也不再参与碰撞；命中都落在碎块上，再通过 GetComponentInParent 找到这里。
        if (meshRenderer != null)
            meshRenderer.enabled = false;
        foreach (var c in GetComponents<Collider>())
            c.enabled = false;
        var rb = GetComponent<Rigidbody>();
        if (rb != null)
            rb.isKinematic = true;
    }

    /// <summary>
    /// 按墙的局部包围盒预切割。正面在 bounds.min.z（朝 -z），厚度沿 +z。只能调用一次。
    /// </summary>
    public void Build(Bounds bounds)
    {
        if (_built)
            return;
        _built = true;
        float t0 = Time.realtimeSinceStartup;
        _origin = bounds.min;
        LocalBounds = bounds;

        _attachedMaterial = new Material(crackMaterial) { name = $"{crackMaterial.name} ({name}, attached)" };
        _attachedMaterial.SetFloat(OverlayId, overlayOnRealSurface ? 1f : 0f);
        _detachedMaterial = new Material(crackMaterial) { name = $"{crackMaterial.name} ({name}, detached)" };
        _detachedMaterial.SetFloat(OverlayId, 0f);
        foreach (var m in new[] { _attachedMaterial, _detachedMaterial })
        {
            m.SetFloat(CellSizeId, cellSize);
            m.SetFloat(JitterId, jitter);
            m.SetFloat(PatternSeedId, patternSeed);
        }
        _uniformTargets[0] = _attachedMaterial;
        _uniformTargets[1] = _detachedMaterial;
        ApplyCrackUniforms();
        _insideMaterial = insideMaterial != null ? insideMaterial : _detachedMaterial;
        if (insideAttachedMaterial != null)
            _insideAttached = new Material(insideAttachedMaterial) { name = $"{insideAttachedMaterial.name} ({name})" };
        if (holeMaskMaterial != null)
            _holeMask = new Material(holeMaskMaterial) { name = $"{holeMaskMaterial.name} ({name})" };

        Vector2 size = bounds.size;
        int cols = Mathf.CeilToInt(size.x / cellSize), rows = Mathf.CeilToInt(size.y / cellSize);
        // 墙外一圈格子的种子也可能"占"到墙内一小块，所以也要切，否则和 shader 的无限网格对不上。
        for (int cy = -1; cy <= rows; cy++)
        {
            for (int cx = -1; cx <= cols; cx++)
            {
                var poly = VoronoiCell(cx, cy, size);
                if (poly.Count < 3)
                    continue;
                var mesh = BuildPrism(poly, size, bounds.size.z, out var centroid2, out float area);
                if (area < 1e-4f)
                    continue;
                mesh.name = $"WallFragment_{cx}_{cy}";

                var go = new GameObject($"Fragment_{cx}_{cy}");
                go.transform.SetParent(transform, false);
                var localPos = _origin + new Vector3(centroid2.x, centroid2.y, bounds.size.z * 0.5f);
                go.transform.localPosition = localPos;
                go.layer = SpellLayers.RoomSurface >= 0 ? SpellLayers.RoomSurface : gameObject.layer;
                go.AddComponent<MeshFilter>().sharedMesh = mesh; // 渲染器等脱落时再加
                var col = go.AddComponent<MeshCollider>();
                col.convex = true; // 赋值时就在加载阶段烘好凸包，脱落那一帧不用再烘
                col.sharedMesh = mesh;

                var vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    vertices[i] += localPos;
                var uv2 = new List<Vector2>();
                mesh.GetUVs(2, uv2);
                _pieces.Add(new Piece
                {
                    go = go, mesh = mesh, collider = col, seed = SeedPosition(cx, cy), volume = area * bounds.size.z,
                    restLocal = localPos, area = area,
                    vertices = vertices, normals = mesh.normals, uv0 = mesh.uv, uv2 = uv2.ToArray(),
                    outerTriangles = mesh.GetTriangles(0), cutTriangles = mesh.GetTriangles(1),
                });
            }
        }
        _attachedCount = _pieces.Count;
        CreateIntactRenderer();

        if (holeMaskMaterial != null)
            CreateHoleMask(bounds);

        Debug.Log($"[BreakableWall] {name} 预切割完成：{size.x:F2}x{size.y:F2}m，{_pieces.Count} 块，" +
                  $"overlay={overlayOnRealSurface}，用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
    }

    void CreateIntactRenderer()
    {
        var go = new GameObject("Intact");
        go.transform.SetParent(transform, false);
        go.layer = SpellLayers.RoomSurface >= 0 ? SpellLayers.RoomSurface : gameObject.layer;
        _intactMesh = new Mesh { name = $"{name}_Intact" };
        _intactMesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = _intactMesh;
        var r = go.AddComponent<MeshRenderer>();
        // 还在墙上的碎块，侧面用门洞里不画的那个材质；掉下来的碎块用 _insideMaterial
        r.sharedMaterials = new[] { _attachedMaterial, _insideAttached != null ? _insideAttached : _insideMaterial };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        RebuildIntactMesh();
    }

    /// <summary>把还在墙上的碎块合并成一个 mesh（墙的局部坐标）。</summary>
    void RebuildIntactMesh()
    {
        _intactDirty = false;
        _combinedVertices.Clear(); _combinedNormals.Clear(); _combinedUv0.Clear(); _combinedUv2.Clear();
        _combinedOuter.Clear(); _combinedCut.Clear();
        foreach (var piece in _pieces)
        {
            if (!piece.attached || piece.arriving) continue;
            int b = _combinedVertices.Count;
            _combinedVertices.AddRange(piece.vertices);
            _combinedNormals.AddRange(piece.normals);
            _combinedUv0.AddRange(piece.uv0);
            _combinedUv2.AddRange(piece.uv2);
            foreach (int i in piece.outerTriangles) _combinedOuter.Add(b + i);
            foreach (int i in piece.cutTriangles) _combinedCut.Add(b + i);
        }
        _intactMesh.Clear();
        _intactMesh.indexFormat = _combinedVertices.Count > 65535
            ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        _intactMesh.SetVertices(_combinedVertices);
        _intactMesh.SetNormals(_combinedNormals);
        _intactMesh.SetUVs(0, _combinedUv0);
        _intactMesh.SetUVs(2, _combinedUv2);
        _intactMesh.subMeshCount = 2;
        _intactMesh.SetTriangles(_combinedOuter, 0, false);
        _intactMesh.SetTriangles(_combinedCut, 1, false);
        _intactMesh.RecalculateBounds();
    }

    void LateUpdate()
    {
        if (_intactDirty)
            RebuildIntactMesh();
    }

    Mesh _holeMaskMesh;

    /// <summary>
    /// 把洞口遮罩往四边各加宽一点（墙自己的局部坐标：x 负方向、x 正方向、y 负方向、y 正方向，米）。
    /// 遮罩贴在墙的背面，比墙面靠外一个墙厚；两面墙在墙角相接时，两块遮罩各自往外错开，中间留下一条哪块都不盖的缝，
    /// 墙全打掉以后那条缝里露出的是真实房间（用户 2026-11-12）。加宽之后相邻的遮罩在墙角叠上。
    /// 由 RoomWalls 按墙角的形状决定每一边加不加：加宽的部分不能伸进房间里。
    /// </summary>
    public void ExtendHoleMask(float xMin, float xMax, float yMin, float yMax)
    {
        if (_holeMaskMesh == null)
            return;
        var b = LocalBounds;
        float z = b.max.z;
        _holeMaskMesh.SetVertices(new[]
        {
            new Vector3(b.min.x - xMin, b.min.y - yMin, z), new Vector3(b.max.x + xMax, b.min.y - yMin, z),
            new Vector3(b.max.x + xMax, b.max.y + yMax, z), new Vector3(b.min.x - xMin, b.max.y + yMax, z),
        });
        _holeMaskMesh.RecalculateBounds();
    }

    void CreateHoleMask(Bounds bounds)
    {
        // 墙背面的一块四边形，写 stencil；竞技场只在 stencil 区域里画，再被完好碎块的深度挡住。
        var go = new GameObject("HoleMask");
        go.transform.SetParent(transform, false);
        go.layer = gameObject.layer;
        var mesh = new Mesh { name = "WallHoleMask" };
        _holeMaskMesh = mesh;
        float z = bounds.max.z;
        mesh.SetVertices(new[]
        {
            new Vector3(bounds.min.x, bounds.min.y, z), new Vector3(bounds.max.x, bounds.min.y, z),
            new Vector3(bounds.max.x, bounds.max.y, z), new Vector3(bounds.min.x, bounds.max.y, z),
        });
        mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
        mesh.RecalculateBounds();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = _holeMask != null ? _holeMask : holeMaskMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static readonly int DoorStencilRefId = Shader.PropertyToID("_DoorStencilRef");
    static readonly int DoorStencilCompId = Shader.PropertyToID("_DoorStencilComp");
    static readonly int DoorStencilReadMaskId = Shader.PropertyToID("_DoorStencilReadMask");
    static readonly int StencilRefId = Shader.PropertyToID("_StencilRef");
    static readonly int StencilCompId = Shader.PropertyToID("_StencilComp");
    static readonly int StencilReadMaskId = Shader.PropertyToID("_StencilReadMask");

    /// <summary>
    /// 玩家进了商店（夜市）之后墙怎么办。夜市里没有房间的墙，但隔着传送门的门洞回头看，要看到房间：
    /// 墙上的裂纹、破洞，和破洞外面白天的小镇（用户 2026-11-11）。所以进夜市后墙不关掉，改成：
    ///   只在门洞里画 —— 门洞（ShopPortal）写模板值 4，墙和碎块只在模板第 2 位是 1 的地方画；
    ///   洞口遮罩也只在门洞里写，把 4 改成 5，白天的小镇只在 5 的地方画（NightMarket 的白天替身）；
    ///   遮罩排到门洞后面画（渲染队列 +2，门洞是 +1）；
    ///   不挡东西 —— 这面墙下面的碰撞体都关掉（和以前整面墙关掉时一样），出来时再打开。
    /// </summary>
    public void SetMarketView(bool market)
    {
        if (_marketView == market || !_built)
            return;
        _marketView = market;
        foreach (var m in new[] { _attachedMaterial, _detachedMaterial, _insideAttached })
        {
            if (m == null || !m.HasProperty(DoorStencilRefId))
                continue;
            m.SetInt(DoorStencilRefId, market ? 4 : 3);
            m.SetInt(DoorStencilCompId, (int)(market ? UnityEngine.Rendering.CompareFunction.Equal : UnityEngine.Rendering.CompareFunction.NotEqual));
            m.SetInt(DoorStencilReadMaskId, market ? 4 : 255);
        }
        if (_holeMask != null && holeMaskMaterial != null)
        {
            _holeMask.SetInt(StencilRefId, market ? 5 : holeMaskMaterial.GetInt(StencilRefId));
            _holeMask.SetInt(StencilCompId, (int)(market ? UnityEngine.Rendering.CompareFunction.Equal : UnityEngine.Rendering.CompareFunction.Always));
            _holeMask.SetInt(StencilReadMaskId, market ? 4 : 255);
            _holeMask.renderQueue = holeMaskMaterial.renderQueue + (market ? 2 : 0);
        }
        if (market)
        {
            _marketDisabled.Clear();
            foreach (var c in GetComponentsInChildren<Collider>())
                if (c.enabled) { c.enabled = false; _marketDisabled.Add(c); }
        }
        else
        {
            foreach (var c in _marketDisabled)
                if (c != null) c.enabled = true;
            _marketDisabled.Clear();
        }
    }

    // Awake 里设置的材质数组在进入运行后的头几帧会丢（编辑器实测，原因未查明），所以 Start 再提交一次，
    // 之后每次变化都整组重新提交。
    void Start()
    {
        if (!_built)
            return;
        ApplyCrackUniforms();
        // 天花板这类水平面不补地板：它下面本来就是房间，补的话会在天花板高度放一块大碰撞体，挡住法术和碎块。
        bool horizontal = Mathf.Abs(Vector3.Dot(transform.forward, Vector3.up)) > 0.7f;
        if (createFloorIfMissing && !horizontal)
            EnsureFloor();
    }

    void ApplyCrackUniforms()
    {
        foreach (var m in _uniformTargets)
        {
            if (m == null) continue;
            m.SetVectorArray(WallHitsId, _hitArray);
            m.SetFloat(WallHitCountId, _hitCount);
        }
    }

    void EnsureFloor()
    {
        // 墙底的世界高度；往下 0.35m 以内已经有碰撞体（真实地板、场景地面）就不用补。
        if (_pieces.Count == 0)
            return;
        float bottom = float.MaxValue;
        var b = LocalBounds;
        for (int i = 0; i < 8; i++)
        {
            var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
            bottom = Mathf.Min(bottom, transform.TransformPoint(corner).y);
        }
        var center = transform.TransformPoint(_origin + new Vector3(0.5f, 0f, 0f));
        var probe = new Vector3(center.x, bottom + 0.05f, center.z) - transform.forward * 0.5f;
        if (Physics.Raycast(probe, Vector3.down, 0.35f, ~0, QueryTriggerInteraction.Ignore))
            return;
        var floor = new GameObject($"{name}_Floor");
        floor.transform.SetParent(transform.parent, false);
        floor.transform.position = new Vector3(center.x, bottom - 0.5f, center.z);
        floor.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        if (SpellLayers.RoomFloor >= 0)
            floor.layer = SpellLayers.RoomFloor;
        var box = floor.AddComponent<BoxCollider>();
        box.size = new Vector3(20f, 1f, 20f); // 1m 厚，防止碎块穿透
        Debug.Log($"[BreakableWall] {name} 下方没有地面，补了一块不可见地板，顶面高度 {bottom:F2}m");
    }

    void OnDestroy()
    {
        if (_attachedMaterial != null) Destroy(_attachedMaterial);
        if (_detachedMaterial != null) Destroy(_detachedMaterial);
        if (_insideAttached != null) Destroy(_insideAttached);
        if (_holeMask != null) Destroy(_holeMask);
        if (_intactMesh != null) Destroy(_intactMesh);
    }

    void Update()
    {
        // 裂纹半径和深度平滑增长到目标值，看起来是从命中点往外蔓延、逐渐加深。
        bool changed = false;
        for (int i = 0; i < _hitCount; i++)
        {
            var h = _hitArray[i];
            float r = Mathf.MoveTowards(h.z, _hitTargetRadius[i], crackSpreadSpeed * Time.deltaTime);
            float d = Mathf.MoveTowards(h.w, _hitTargetDepth[i], crackDeepenSpeed * Time.deltaTime);
            if (r == h.z && d == h.w)
                continue;
            _hitArray[i] = new Vector4(h.x, h.y, r, d);
            changed = true;
        }
        // 修好的地方裂纹淡到 0 之后把这一处去掉
        for (int i = _hitCount - 1; i >= 0; i--)
        {
            if (_hitTargetDepth[i] > 0f || _hitArray[i].w > 0f)
                continue;
            _hitCount--;
            _hitArray[i] = _hitArray[_hitCount];
            _hitTargetRadius[i] = _hitTargetRadius[_hitCount];
            _hitTargetDepth[i] = _hitTargetDepth[_hitCount];
            _hitArray[_hitCount] = Vector4.zero;
            changed = true;
        }
        if (changed)
            ApplyCrackUniforms();
        if (_shockCount > 0)
            UpdateShocks();
    }

    void UpdateShocks()
    {
        int n = 0;
        for (int i = 0; i < _shockCount; i++)
        {
            float age = _shockAge[i] + Time.deltaTime;
            if (age >= shockSeconds)
                continue;
            float k = age / shockSeconds;
            // 先快后慢地扩开，同时变淡
            _shocks[n] = new Vector4(_shocks[i].x, _shocks[i].y, shockRadius * (1f - (1f - k) * (1f - k)), 1f - k);
            _shockAge[n] = age;
            n++;
        }
        _shockCount = n;
        foreach (var m in _uniformTargets)
        {
            if (m == null) continue;
            m.SetVectorArray(WallShocksId, _shocks);
            m.SetFloat(WallShockCountId, _shockCount);
        }
    }

    // ── 小人从墙外撞墙（BreachDirector 用）─────────────────────────────────────

    /// <summary>墙面的宽和高（米）。墙面坐标的原点在左下角。</summary>
    public Vector2 Size => LocalBounds.size;
    /// <summary>天花板这类水平的面。</summary>
    public bool Horizontal => Mathf.Abs(Vector3.Dot(transform.forward, Vector3.up)) > 0.7f;
    /// <summary>朝房间里面的法线（世界方向）。</summary>
    public Vector3 Inward => -transform.forward;
    /// <summary>世界坐标里的点投到墙面上的墙面坐标。</summary>
    public Vector2 WallPoint(Vector3 world) => (Vector2)transform.InverseTransformPoint(world) - (Vector2)_origin;
    /// <summary>墙面坐标 → 世界坐标。depth01：0 是朝房间的那一面，1 是背面。</summary>
    public Vector3 WorldPoint(Vector2 p, float depth01 = 0.5f) =>
        transform.TransformPoint(new Vector3(_origin.x + p.x, _origin.y + p.y, Mathf.Lerp(LocalBounds.min.z, LocalBounds.max.z, depth01)));

    /// <summary>每掉一块碎块（或者整面墙塌掉）加一。别的脚本用它判断墙上的洞有没有变。</summary>
    public int OpenVersion { get; private set; }

    Piece[,] _raster;       // 墙面按 RasterStep 分格，每格属于哪块碎块（碎块是种子的 Voronoi 格，离哪个种子最近就属于哪块）
    bool[,] _openGrid;
    public const float RasterStep = 0.05f;

    /// <summary>
    /// 墙面上哪些地方是通的：按 RasterStep 分格，[i, j] 是墙面坐标 ((i + 0.5) * step, (j + 0.5) * step) 那一格。
    /// 第一次调用时算出每格属于哪块碎块（之后不变），以后每次只查那块掉了没有。返回的数组会被下一次调用覆盖。
    /// </summary>
    public bool[,] OpenGrid()
    {
        if (!_built || _pieces.Count == 0)
            return null;
        if (_raster == null)
        {
            Vector2 size = Size;
            int nx = Mathf.Max(1, Mathf.CeilToInt(size.x / RasterStep)), ny = Mathf.Max(1, Mathf.CeilToInt(size.y / RasterStep));
            _raster = new Piece[nx, ny];
            _openGrid = new bool[nx, ny];
            // 每块碎块只更新它种子周围两个 cellSize 以内的格子（种子是抖动过的网格点，最近的种子不会比这更远），
            // 比每格查一遍所有碎块快几十倍；万一有格子没被覆盖到，再单独查一遍
            var best = new float[nx, ny];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    best[i, j] = float.MaxValue;
            int reach = Mathf.CeilToInt(cellSize * 2f / RasterStep);
            foreach (var piece in _pieces)
            {
                int ci = Mathf.FloorToInt(piece.seed.x / RasterStep), cj = Mathf.FloorToInt(piece.seed.y / RasterStep);
                for (int i = Mathf.Max(0, ci - reach); i <= Mathf.Min(nx - 1, ci + reach); i++)
                    for (int j = Mathf.Max(0, cj - reach); j <= Mathf.Min(ny - 1, cj + reach); j++)
                    {
                        float d = (piece.seed - new Vector2((i + 0.5f) * RasterStep, (j + 0.5f) * RasterStep)).sqrMagnitude;
                        if (d < best[i, j]) { best[i, j] = d; _raster[i, j] = piece; }
                    }
            }
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                {
                    if (_raster[i, j] != null)
                        continue;
                    var p = new Vector2((i + 0.5f) * RasterStep, (j + 0.5f) * RasterStep);
                    foreach (var piece in _pieces)
                    {
                        float d = (piece.seed - p).sqrMagnitude;
                        if (d < best[i, j]) { best[i, j] = d; _raster[i, j] = piece; }
                    }
                }
        }
        int w = _raster.GetLength(0), h = _raster.GetLength(1);
        for (int i = 0; i < w; i++)
            for (int j = 0; j < h; j++)
                _openGrid[i, j] = _collapsed || !_raster[i, j].attached;
        return _openGrid;
    }

    /// <summary>p 这里是不是已经有洞：离它最近的那块、以及种子在 radius 内的碎块都已经脱落。</summary>
    public bool IsOpenAt(Vector2 p, float radius)
    {
        if (!_built || _pieces.Count == 0)
            return false;
        Piece nearest = null;
        float best = float.MaxValue;
        foreach (var piece in _pieces)
        {
            float d = (piece.seed - p).sqrMagnitude;
            if (d < best) { best = d; nearest = piece; }
            if (d <= radius * radius && piece.attached)
                return false;
        }
        return !nearest.attached;
    }

    /// <summary>墙外撞了一下，还没破：裂纹扩到 crackRadius、加深 depth，墙面上扩出一圈冲击波。</summary>
    public void Pound(Vector2 p, float crackRadius, float depth)
    {
        if (_collapsed || !_built)
            return;
        AddCrack(p, crackRadius, depth / Mathf.Max(1e-4f, crackDepthPerDamage));
        AddShock(p);
    }

    /// <summary>把 p 周围 radius 内的碎块全部打掉（至少打掉离 p 最近的那一块），碎块朝 push 方向飞。返回脱落了几块。</summary>
    public int BreachAt(Vector2 p, float radius, Vector3 push)
    {
        if (_collapsed || !_built)
            return 0;
        AddCrack(p, radius + cellSize, 1.2f / Mathf.Max(1e-4f, crackDepthPerDamage));
        AddShock(p);
        var broken = new List<Piece>();
        Piece nearest = null;
        float best = float.MaxValue;
        foreach (var piece in _pieces)
        {
            float d = (piece.seed - p).sqrMagnitude;
            if (d < best) { best = d; nearest = piece; }
            if (piece.attached && d <= radius * radius)
                broken.Add(piece);
        }
        if (nearest != null && nearest.attached && !broken.Contains(nearest))
            broken.Add(nearest);
        Vector3 from = WorldPoint(p) - push.normalized * 0.3f;
        _pushOverride = push;
        foreach (var piece in broken)
            Detach(piece, from);
        _pushOverride = null;
        Debug.Log($"[BreakableWall] {name} 被从外面撞穿：墙面 ({p.x:F2}, {p.y:F2})，半径 {radius:F2}m，脱落 {broken.Count} 块");
        return broken.Count;
    }

    // ---------------------------------------------------------------- 修复（墙壁修复枪，用户 2026-11-23）

    /// <summary>墙面坐标的点在不在凸四边形 quad 里（四个角按顺序给，顺逆时针都行）。</summary>
    static bool InQuad(Vector2 p, Vector2[] quad)
    {
        int sign = 0;
        for (int i = 0; i < quad.Length; i++)
        {
            Vector2 a = quad[i], b = quad[(i + 1) % quad.Length];
            float c = (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x);
            if (Mathf.Abs(c) < 1e-9f) continue;
            int s = c > 0f ? 1 : -1;
            if (sign == 0) sign = s;
            else if (s != sign) return false;
        }
        return true;
    }

    /// <summary>quad 圈住的范围里还有几块是掉了的（修复枪用它决定亮不亮、耗不耗电）。</summary>
    public int MissingIn(Vector2[] quad)
    {
        if (!_built) return 0;
        int n = 0;
        foreach (var piece in _pieces)
            if (!piece.attached && InQuad(piece.seed, quad))
                n++;
        return n;
    }

    /// <summary>整面墙多大（平方米，按碎块加起来）。</summary>
    public float TotalArea
    {
        get
        {
            float a = 0f;
            foreach (var piece in _pieces) a += piece.area;
            return a;
        }
    }

    /// <summary>墙上现在掉了多少（平方米）。</summary>
    public float MissingArea
    {
        get
        {
            float a = 0f;
            foreach (var piece in _pieces)
                if (!piece.attached) a += piece.area;
            return a;
        }
    }

    /// <summary>
    /// 把 quad 圈住的范围里的一块补回去：挑挨着完好部分最近的那块（洞从边上往中间收），blocked 返回真的跳过
    /// （有敌人正从那儿钻过去，用户 2026-11-23：等它过去再补）。补回去的那块立刻挡路、算进"墙是好的"，
    /// 样子从 flyFrom（世界坐标，一般是墙脚）飞回原位，seconds 秒后并进墙里。
    /// 返回补的那块的面积（平方米），没有能补的返回 0；at 是它在墙上的位置（世界坐标）。
    /// </summary>
    public float RepairOne(Vector2[] quad, System.Func<Vector3, bool> blocked, Vector3 flyFrom, float seconds, out Vector3 at)
    {
        at = default;
        if (!_built)
            return 0f;
        Piece best = null;
        float bestScore = float.MaxValue;
        foreach (var piece in _pieces)
        {
            if (piece.attached || !InQuad(piece.seed, quad))
                continue;
            // 离最近的完好碎块多远：越近越先补
            float near = float.MaxValue;
            foreach (var other in _pieces)
                if (other.attached)
                    near = Mathf.Min(near, (other.seed - piece.seed).sqrMagnitude);
            if (near >= bestScore)
                continue;
            if (blocked != null && blocked(transform.TransformPoint(piece.restLocal)))
                continue;
            bestScore = near;
            best = piece;
        }
        if (best == null)
            return 0f;
        Reattach(best, flyFrom, seconds);
        at = transform.TransformPoint(best.restLocal);
        return best.area;
    }

    void Reattach(Piece piece, Vector3 flyFrom, float seconds)
    {
        // 整面塌过的墙：补回第一块就不再算"塌了"
        _collapsed = false;
        Sfx.Play("brick_fly", flyFrom);
        if (piece.go != null)
        {
            // 掉下去的那块还没消失：直接收掉
            _detachedColliders.Remove(piece.collider);
            Destroy(piece.go);
        }
        var go = new GameObject("Fragment_Repaired");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = piece.restLocal;
        go.layer = SpellLayers.RoomSurface >= 0 ? SpellLayers.RoomSurface : gameObject.layer;
        go.AddComponent<MeshFilter>().sharedMesh = piece.mesh;
        var col = go.AddComponent<MeshCollider>();
        col.convex = true;
        col.sharedMesh = piece.mesh;
        if (_marketView)
        {
            col.enabled = false;
            _marketDisabled.Add(col);
        }
        piece.go = go;
        piece.collider = col;
        piece.attached = true;
        piece.stress = 0f;
        _attachedCount++;
        OpenVersion++;
        HealCracks();
        if (seconds <= 0f || !isActiveAndEnabled)
        {
            _intactDirty = true;
            return;
        }
        piece.arriving = true;
        StartCoroutine(FlyBack(piece, flyFrom, seconds));
    }

    IEnumerator FlyBack(Piece piece, Vector3 flyFrom, float seconds)
    {
        // 飞回来的样子：一块实心的碎块（和掉下去的一样），从 flyFrom 抛到原位，边飞边转正、长大
        var visual = new GameObject("Fragment_FlyBack");
        visual.transform.SetParent(transform, false);
        visual.AddComponent<MeshFilter>().sharedMesh = piece.mesh;
        var r = visual.AddComponent<MeshRenderer>();
        r.sharedMaterials = new[] { _detachedMaterial, _insideMaterial };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Vector3 from = transform.InverseTransformPoint(flyFrom), to = piece.restLocal;
        Quaternion spin = Random.rotation;
        for (float t = 0f; t < seconds; t += Time.deltaTime)
        {
            float k = t / seconds, e = 1f - (1f - k) * (1f - k);
            Vector3 p = Vector3.Lerp(from, to, e);
            visual.transform.localPosition = p + Vector3.back * (Mathf.Sin(k * Mathf.PI) * 0.25f);   // 先往房间里鼓出来一点再贴回墙上
            visual.transform.localRotation = Quaternion.Slerp(spin, Quaternion.identity, e);
            visual.transform.localScale = Vector3.one * Mathf.Lerp(0.25f, 1f, e);
            yield return null;
        }
        Sfx.Play("brick_seat", visual.transform.position);
        Destroy(visual);
        piece.arriving = false;
        _intactDirty = true;
    }

    /// <summary>周围已经没有缺口的裂纹慢慢淡掉（淡到 0 之后在 Update 里去掉）。</summary>
    void HealCracks()
    {
        for (int i = 0; i < _hitCount; i++)
        {
            Vector2 c = _hitArray[i];
            float reach = _hitTargetRadius[i] + cellSize;
            bool open = false;
            foreach (var piece in _pieces)
                if (!piece.attached && (piece.seed - c).sqrMagnitude <= reach * reach) { open = true; break; }
            if (!open)
                _hitTargetDepth[i] = 0f;
        }
    }

    void AddShock(Vector2 p)
    {
        int i = _shockCount < MaxShocks ? _shockCount++ : 0;
        _shocks[i] = new Vector4(p.x, p.y, 0f, 1f);
        _shockAge[i] = 0f;
    }

    /// <summary>
    /// 高斯面积伤害：每块碎块按"冲击中心到碎块表面最近点"的 3D 距离 d 受力 <c>D₀·exp(−d²/2σ²)</c>。
    /// 冲击中心离墙面 h 米时，墙面上的作用半径是 √(R² − h²)，墙面上的峰值伤害是 D₀·exp(−h²/2σ²)。
    /// </summary>
    public void TakeSpellImpact(SpellImpact impact)
    {
        if (_collapsed || !_built)
            return;
        Vector3 local = transform.InverseTransformPoint(impact.Center);
        // 冲击中心到墙体的距离：在正面前方、背面后方分别算到对应面，落在墙厚里面算 0。
        float h = local.z < _origin.z ? _origin.z - local.z
                : local.z > LocalBounds.max.z ? local.z - LocalBounds.max.z : 0f;
        float range = impact.Range;
        if (h >= range)
            return;
        float planeRadius = Mathf.Sqrt(range * range - h * h);
        float planeDamage = impact.DamageAt(h);
        Vector2 p = (Vector2)local - (Vector2)_origin;

        AddCrack(p, planeRadius, planeDamage);

        var broken = new List<Piece>();
        int touched = 0;
        float reach = planeRadius + cellSize * 1.5f; // 先用种子距离粗筛，再算到碎块表面的精确距离
        foreach (var piece in _pieces)
        {
            if (!piece.attached || (piece.seed - p).sqrMagnitude > reach * reach)
                continue;
            float d = Vector3.Distance(piece.collider.ClosestPoint(impact.Center), impact.Center);
            float damage = impact.DamageAt(d);
            if (damage <= 0f)
                continue;
            touched++;
            piece.stress += damage;
            if (piece.stress >= fragmentStrength)
                broken.Add(piece);
        }

        foreach (var piece in broken)
            Detach(piece, impact.Center);
        Sfx.Play(broken.Count > 0 ? "wall_chunk_break" : "wall_crack", impact.Center, Mathf.Clamp01(planeDamage / 20f) * 0.6f + 0.4f);

        Debug.Log($"[BreakableWall] {name} 冲击：峰值 {impact.PeakDamage:F0}，σ {impact.Sigma:F2}m，离墙 {h:F2}m → 墙面峰值 {planeDamage:F1}，" +
                  $"作用半径 {planeRadius:F2}m，受力 {touched} 块，脱落 {broken.Count} 块，剩余 {_attachedCount}/{_pieces.Count}，裂纹 {_hitCount} 处");

        if (enableCollapse && _attachedCount <= _pieces.Count * collapseRemaining)
            StartCoroutine(Collapse(impact.Center));
    }

    void AddCrack(Vector2 p, float radius, float planeDamage)
    {
        // 靠近已有裂纹就合并，否则新开一处；满了就并到最近的一处。
        int nearest = -1;
        float nearestDist = float.MaxValue;
        for (int i = 0; i < _hitCount; i++)
        {
            float d = Vector2.Distance(p, _hitArray[i]);
            if (d < nearestDist) { nearestDist = d; nearest = i; }
        }

        float depth = planeDamage * crackDepthPerDamage;
        if (nearest >= 0 && (nearestDist < crackMergeDistance || _hitCount == MaxHits))
        {
            // 打在已有裂纹上：主要加深，范围只稍微扩大（至少覆盖到这次冲击的大半个作用半径）。
            _hitTargetDepth[nearest] = Mathf.Min(crackMaxDepth, _hitTargetDepth[nearest] + depth);
            float grown = Mathf.Max(_hitTargetRadius[nearest], radius) + radius * repeatHitGrowFraction;
            _hitTargetRadius[nearest] = Mathf.Min(crackMaxRadius, Mathf.Max(grown, nearestDist + radius * 0.5f));
        }
        else
        {
            _hitArray[_hitCount] = new Vector4(p.x, p.y, 0f, 0f);
            _hitTargetRadius[_hitCount] = Mathf.Min(crackMaxRadius, radius);
            _hitTargetDepth[_hitCount] = Mathf.Min(crackMaxDepth, depth);
            _hitCount++;
            ApplyCrackUniforms();
        }
    }

    void Detach(Piece piece, Vector3 hitPoint)
    {
        piece.attached = false;
        OpenVersion++;
        _attachedCount--;

        // 从合并 mesh 里去掉（LateUpdate 统一重建），自己开始渲染。真实墙：掉下来的碎块是实心灰色（裂纹线仍然保留）。
        _intactDirty = true;
        var r = piece.go.AddComponent<MeshRenderer>();
        r.sharedMaterials = new[] { _detachedMaterial, _insideMaterial };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // 掉下来的碎块不再挡法术，也不推玩家，只和地板碰撞（见 SpellLayers）。
        if (SpellLayers.Debris >= 0)
            piece.go.layer = SpellLayers.Debris;

        var t = piece.go.transform;
        // 移出墙的层级：飞走的碎块不再算墙的一部分，不会继续吃伤害。
        t.SetParent(transform.parent, true);

        // 碎块和邻居的碰撞体是贴合的：不忽略的话，一加刚体就和还在墙上的邻居互相挤住，卡在原位动不了。
        // 和墙上碎块（RoomSurface 层）的碰撞已经由层矩阵排除（SpellLayers），这里只需和同一面墙已经掉下的碎块互相忽略；
        // 落地仍然会和地板碰撞。没有 Debris 层时退回到和所有碎块忽略。
        var col = piece.collider;
        if (SpellLayers.Debris >= 0)
        {
            foreach (var other in _detachedColliders)
                if (other != null)
                    Physics.IgnoreCollision(col, other);
            _detachedColliders.Add(col);
        }
        else
        {
            foreach (var other in _pieces)
                if (other != piece && other.collider != null)
                    Physics.IgnoreCollision(col, other.collider);
        }

        var rb = piece.go.AddComponent<Rigidbody>();
        rb.mass = Mathf.Max(0.2f, piece.volume * density);
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic; // 薄碎块，防止穿过地板

        // 竖直的墙：沿墙面法线推出去，方向取远离施法者（相机）的一侧；再加一点向上和沿墙面的散开，抛物线落地。
        // 天花板这类水平面：不推，碎块直接掉进房间，只带一点散开。
        Vector3 normal = transform.forward;
        var cam = Camera.main;
        if (_pushOverride.HasValue)
            normal = Vector3.Dot(_pushOverride.Value, normal) >= 0f ? normal : -normal;
        else if (cam != null && Vector3.Dot(cam.transform.position - transform.position, normal) > 0f)
            normal = -normal;
        Vector3 along = Vector3.ProjectOnPlane(t.position - hitPoint, normal);
        along = along.sqrMagnitude > 1e-6f ? along.normalized : Random.insideUnitSphere;
        bool horizontal = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) > 0.7f;
        rb.linearVelocity = horizontal
            ? along * (scatterSpeed * Random.Range(0.3f, 0.8f))
            : normal * (pushSpeed * Random.Range(0.8f, 1.2f))
              + Vector3.up * (upSpeed * Random.Range(0.6f, 1.2f))
              + along * (scatterSpeed * Random.Range(0.5f, 1f));
        rb.angularVelocity = Random.insideUnitSphere * 3f;

        piece.go.AddComponent<FragmentCleanup>().Begin(rb, restSeconds, maxLifetime, shrinkSeconds);

        if (!s_AnyBreach)
        {
            s_AnyBreach = true;
            FirstBreach?.Invoke(this);
        }
    }

    IEnumerator Collapse(Vector3 point)
    {
        _collapsed = true;
        OpenVersion++;
        Debug.Log($"[BreakableWall] {name} 剩余碎块低于 {collapseRemaining:P0}，整面塌掉");
        // 从命中点由近到远依次脱落，不在同一帧给所有碎块加刚体。
        Vector2 p = transform.InverseTransformPoint(point) - _origin;
        _pieces.Sort((a, b) => (a.seed - p).sqrMagnitude.CompareTo((b.seed - p).sqrMagnitude));
        foreach (var piece in _pieces)
        {
            if (!piece.attached) continue;
            Detach(piece, point);
            yield return null;
        }
    }

    // ── 网格种子（和 VoronoiCrackWall.shader 的 Pcg / SeedInCell 保持一致）──────────────

    static uint Pcg(uint v)
    {
        unchecked
        {
            uint state = v * 747796405u + 2891336453u;
            uint word = ((state >> (int)((state >> 28) + 4u)) ^ state) * 277803737u;
            return (word >> 22) ^ word;
        }
    }

    /// <summary>格子 (cx, cy) 的种子在墙面坐标里的位置（米）。</summary>
    Vector2 SeedPosition(int cx, int cy)
    {
        unchecked
        {
            uint h = Pcg((uint)cx + Pcg((uint)cy + Pcg((uint)patternSeed)));
            float jx = (h & 0xFFFFu) / 65535f - 0.5f;
            float jy = (h >> 16) / 65535f - 0.5f;
            return new Vector2(cx + 0.5f + jx * jitter, cy + 0.5f + jy * jitter) * cellSize;
        }
    }

    /// <summary>
    /// 格子 (cx, cy) 种子的 Voronoi 单元与墙面矩形 [0,size] 的交集：矩形依次被它和周围 5x5 格种子的中垂线裁剪
    /// （只留它这一侧）。结果是逆时针的凸多边形（墙面坐标）。
    /// </summary>
    List<Vector2> VoronoiCell(int cx, int cy, Vector2 size)
    {
        var poly = new List<Vector2> { Vector2.zero, new Vector2(size.x, 0f), size, new Vector2(0f, size.y) };
        Vector2 a = SeedPosition(cx, cy);
        var next = new List<Vector2>(8);
        for (int dy = -2; dy <= 2 && poly.Count >= 3; dy++)
        {
            for (int dx = -2; dx <= 2 && poly.Count >= 3; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                Vector2 b = SeedPosition(cx + dx, cy + dy);
                Vector2 n = a - b;              // 指向 a 一侧
                float c = Vector2.Dot(n, (a + b) * 0.5f);
                next.Clear();
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 p = poly[i], q = poly[(i + 1) % poly.Count];
                    float dp = Vector2.Dot(n, p) - c, dq = Vector2.Dot(n, q) - c;
                    if (dp >= 0) next.Add(p);
                    if ((dp >= 0) != (dq >= 0))
                        next.Add(Vector2.Lerp(p, q, dp / (dp - dq)));
                }
                (poly, next) = (next, poly);
            }
        }
        return poly;
    }

    /// <summary>
    /// 把墙面上的凸多边形沿墙厚挤出成棱柱。submesh 0 是墙面（正反两面和墙的外轮廓侧面），submesh 1 是切面。
    /// 顶点以质心为原点（z 以墙厚中点为原点）；UV0 按墙面平面映射，UV2 存顶点的墙面坐标（米）。
    /// </summary>
    static Mesh BuildPrism(List<Vector2> poly, Vector2 size, float depth, out Vector2 c2, out float area)
    {
        // 多边形面积和质心（鞋带公式）
        area = 0f;
        c2 = Vector2.zero;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 p = poly[i], q = poly[(i + 1) % poly.Count];
            float cross = p.x * q.y - q.x * p.y;
            area += cross;
            c2 += (p + q) * cross;
        }
        area *= 0.5f;
        if (Mathf.Abs(area) < 1e-8f)
        {
            area = 0f;
            return new Mesh();
        }
        c2 /= 6f * area;
        area = Mathf.Abs(area);
        float zFront = -depth * 0.5f, zBack = depth * 0.5f;
        Vector2 center = c2;

        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var uv0 = new List<Vector2>();
        var uv2 = new List<Vector2>();
        var outer = new List<int>();
        var cut = new List<int>();

        int AddVert(Vector2 p, float z, Vector3 n, Vector2 uv)
        {
            verts.Add(new Vector3(p.x - center.x, p.y - center.y, z));
            normals.Add(n);
            uv0.Add(uv);
            uv2.Add(p);
            return verts.Count - 1;
        }

        // Unity 中 Cross(b-a, c-a) 朝向的一侧是正面。
        void AddTri(List<int> list, int a, int b, int c, Vector3 n)
        {
            if (Vector3.Dot(Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]), n) < 0f)
                (b, c) = (c, b);
            list.Add(a); list.Add(b); list.Add(c);
        }

        Vector2 PlanarUV(Vector2 p) => new Vector2(p.x / size.x, p.y / size.y);

        // 正面（-z，朝玩家）和背面（+z）
        foreach (var (z, n) in new[] { (zFront, Vector3.back), (zBack, Vector3.forward) })
        {
            int start = verts.Count;
            foreach (var p in poly)
                AddVert(p, z, n, PlanarUV(p));
            for (int i = 1; i < poly.Count - 1; i++)
                AddTri(outer, start, start + i, start + i + 1, n);
        }

        // 侧面：落在墙外轮廓上的边算墙面，其余是切面。
        const float eps = 1e-4f;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 p = poly[i], q = poly[(i + 1) % poly.Count];
            Vector2 e = q - p;
            if (e.sqrMagnitude < 1e-10f) continue;
            Vector3 n = new Vector3(e.y, -e.x, 0f).normalized;
            if (Vector2.Dot(new Vector2(n.x, n.y), p - center) < 0f) n = -n; // 朝外
            bool onBorder =
                (Mathf.Abs(p.x) < eps && Mathf.Abs(q.x) < eps) ||
                (Mathf.Abs(p.x - size.x) < eps && Mathf.Abs(q.x - size.x) < eps) ||
                (Mathf.Abs(p.y) < eps && Mathf.Abs(q.y) < eps) ||
                (Mathf.Abs(p.y - size.y) < eps && Mathf.Abs(q.y - size.y) < eps);
            float len = e.magnitude;
            int a0 = AddVert(p, zFront, n, new Vector2(0f, 0f));
            int b0 = AddVert(q, zFront, n, new Vector2(len, 0f));
            int b1 = AddVert(q, zBack, n, new Vector2(len, depth));
            int a1 = AddVert(p, zBack, n, new Vector2(0f, depth));
            var list = onBorder ? outer : cut;
            AddTri(list, a0, b0, b1, n);
            AddTri(list, a0, b1, a1, n);
        }

        var mesh = new Mesh();
        mesh.SetVertices(verts);
        mesh.SetNormals(normals);
        mesh.SetUVs(0, uv0);
        mesh.SetUVs(2, uv2);
        mesh.subMeshCount = 2;
        mesh.SetTriangles(outer, 0);
        mesh.SetTriangles(cut, 1);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>碎块落地静止一段时间后缩小并销毁；一直静止不下来就在 maxLifetime 时强制收尾。</summary>
    class FragmentCleanup : MonoBehaviour
    {
        public void Begin(Rigidbody rb, float rest, float maxLifetime, float shrink) =>
            StartCoroutine(Run(rb, rest, maxLifetime, shrink));

        bool _landed;

        /// <summary>第一次重重落地时响一声。</summary>
        void OnCollisionEnter(Collision c)
        {
            if (_landed || c.relativeVelocity.magnitude < 1.2f)
                return;
            _landed = true;
            Sfx.Play("rubble_land", transform.position);
        }

        IEnumerator Run(Rigidbody rb, float rest, float maxLifetime, float shrink)
        {
            float born = Time.time;
            float still = 0f;
            // 先让它飞一会儿，避免刚脱落、速度还没起来时被当成静止。
            yield return new WaitForSeconds(0.3f);
            while (Time.time - born < maxLifetime)
            {
                bool resting = rb.IsSleeping() || (rb.linearVelocity.sqrMagnitude < 0.01f && rb.angularVelocity.sqrMagnitude < 0.05f);
                still = resting ? still + Time.deltaTime : 0f;
                if (still >= rest)
                    break;
                yield return null;
            }
            var start = transform.localScale;
            for (float t = 0; t < shrink; t += Time.deltaTime)
            {
                transform.localScale = start * (1f - t / shrink);
                yield return null;
            }
            Destroy(gameObject);
        }
    }
}
