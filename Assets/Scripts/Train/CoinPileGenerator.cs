using UnityEngine;

/// <summary>
/// 车斗里的金币堆，只由一枚枚金币堆成（没有金色的填充体）。
/// 挂在车厢的 CoinPile 子物体上（原点 = 车斗内底面中心），形状跟着车厢的墙高和斜壁走。
///
/// 做法：先定义一个看不见的"堆形"曲面（边缘水位 + 中间鼓包），然后在这个曲面上铺几层金币：
/// 最上面一层铺得最密，往下每一层沿曲面下沉一枚多金币的厚度、错开半格，用来遮住上层金币之间的缝隙。
/// 更深的部分看不见，不生成。每层用抖动网格（每格一枚、格内随机偏移）摆放，比纯随机分布更均匀、不容易露底。
///
/// <see cref="Fill"/> = 剩余金币 / 容量，容量按车斗内容积换算（<see cref="coinsPerLiter"/>）。
/// 填充越多水位越高；接近满时中间鼓起、冒出车口。墙加高后容量变大，同样多的金币看起来就没那么满。
/// 金币用归一化坐标和固定种子摆放，数量或墙高变化时，已有的金币只跟着曲面升降，不会整体跳动。
/// </summary>
public class CoinPileGenerator : ProceduralMesh
{
    public MineWagonGenerator wagon;

    [Header("数量")]
    [Min(0)] public int coins = 40;
    [Tooltip("每升车斗容积能装多少枚金币。初始墙高（约 14 L）× 3 ≈ 40 枚，即开局刚好装满。")]
    [Min(0.1f)] public float coinsPerLiter = 3f;

    [Header("堆形")]
    [Tooltip("填满时中间比边缘高出多少（米）。")]
    public float fullPeak = 0.12f;
    [Tooltip("填满时边缘水位离上沿还差多少（米），负数表示边缘也高出上沿。")]
    public float fullRimGap = 0.02f;

    [Header("金币")]
    public float coinRadius = 0.042f;
    [Tooltip("三视图里厚度约为直径的 22%；堆里的金币略薄一点，免得堆得太蓬。")]
    public float coinThickness = 0.016f;
    [Range(6, 12)] public int coinSides = 10;
    public CoinShape.Detail coinDetail = CoinShape.Detail.Pile;
    [Tooltip("每层的覆盖率（金币总面积 / 曲面面积），从最上层往下。覆盖率大于 1 才能盖住缝隙。")]
    public float[] layerCoverage = { 1.3f, 0.6f };
    [Tooltip("相邻两层之间沿曲面下沉的距离，以金币厚度为单位。")]
    public float layerGapInThickness = 1.6f;
    [Range(0f, 45f)] public float coinTiltJitter = 18f;
    [Tooltip("可见金币数量的上限（性能保护）。")]
    public int maxVisibleCoins = 100;
    public int seed = 12345;

    public int Capacity => wagon == null ? 1 : Mathf.Max(1, Mathf.RoundToInt(wagon.InnerVolume * 1000f * coinsPerLiter));
    public float Fill => Mathf.Clamp01(coins / (float)Capacity);
    public int VisibleCoins { get; private set; }

    /// <summary>改金币数量（例如被偷、捡回）后调用，会立即重建。</summary>
    public void SetCoins(int count)
    {
        coins = Mathf.Max(0, count);
        Rebuild();
    }

    // ---------------------------------------------------------------- 堆形曲面（局部坐标，y = 0 是车斗内底面）

    float WallTop => wagon.RimY - wagon.InnerFloorY;

    Vector2 InnerHalfAt(float y) =>
        wagon.OuterHalfAt(y + wagon.wallThickness) - Vector2.one * wagon.wallThickness;

    /// <summary>
    /// 铺满车底一层需要的填充比例。低于它时金币全部平躺在车底（水位不升）；
    /// 高于它之后，剩下的部分才让水位上升。这样少量金币不会悬在半空。
    /// </summary>
    float FloorCoverFill
    {
        get
        {
            Vector2 floor = InnerHalfAt(coinThickness);
            float coins1 = layerCoverage.Length > 0 ? layerCoverage[0] : 1f;
            float slots = coins1 * 4f * floor.x * floor.y / (Mathf.PI * coinRadius * coinRadius);
            return Mathf.Clamp(slots / Capacity, 0f, 0.9f);
        }
    }

    /// <summary>铺满车底之后的"堆高进度" 0..1。</summary>
    float Rise
    {
        get
        {
            float f0 = FloorCoverFill;
            return Mathf.Clamp01((Fill - f0) / (1f - f0));
        }
    }

    // 水位随堆高进度上升；中间的鼓包到快满时才明显长高，所以只有接近满载才会冒出车口。
    float Level => Mathf.Lerp(coinThickness * 0.5f, WallTop - fullRimGap, Mathf.Pow(Rise, 0.75f));
    float Peak => Mathf.Lerp(0f, fullPeak, Rise * Rise * Rise);

    /// <summary>归一化坐标 (u, v) ∈ [-1, 1]² 处、往下第 depth 米的曲面点。最低不会低于半枚金币厚。</summary>
    Vector3 Surface(float u, float v, float depth = 0f)
    {
        float level = Level;
        Vector2 half = InnerHalfAt(level);
        float dome = (1f - u * u) * (1f - v * v); // 边缘为 0，中间为 1
        float y = Mathf.Max(level + Peak * dome - depth, coinThickness * 0.5f);
        return new Vector3(u * half.x, y, v * half.y);
    }

    Vector3 SurfaceNormal(float u, float v, float depth)
    {
        const float e = 0.03f;
        Vector3 du = Surface(u + e, v, depth) - Surface(u - e, v, depth);
        Vector3 dv = Surface(u, v + e, depth) - Surface(u, v - e, depth);
        Vector3 n = Vector3.Cross(dv, du).normalized;
        return n.y < 0f ? -n : n;
    }

    static float Hash01(int x)
    {
        unchecked
        {
            uint h = (uint)x;
            h ^= h >> 16; h *= 0x7feb352d; h ^= h >> 15; h *= 0x846ca68b; h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0x1000000;
        }
    }

    // ---------------------------------------------------------------- 生成

    protected override void Build(MeshBuilder b)
    {
        VisibleCoins = 0;
        if (wagon == null || coins <= 0)
            return;

        Vector2 half = InnerHalfAt(Level);
        // 留出离墙一枚金币半径的边距，免得金币插进车壁
        float mu = Mathf.Max(0f, 1f - coinRadius / Mathf.Max(half.x, 0.01f));
        float mv = Mathf.Max(0f, 1f - coinRadius / Mathf.Max(half.y, 0.01f));
        float coinArea = Mathf.PI * coinRadius * coinRadius;
        // 鼓包会让曲面面积比投影面积大一些，按峰高粗略放大
        float area = 4f * half.x * half.y * (1f + Peak / Mathf.Max(half.x, half.y));

        // 1. 先在每一层生成所有候选位置（抖动网格，每层错开半格）
        var slots = new System.Collections.Generic.List<(float u, float v, float depth, int id, float key)>();
        for (int layer = 0; layer < layerCoverage.Length; layer++)
        {
            int target = Mathf.Max(1, Mathf.RoundToInt(layerCoverage[layer] * area / coinArea));
            int nx = Mathf.Max(1, Mathf.RoundToInt(Mathf.Sqrt(target * half.x / half.y)));
            int nz = Mathf.Max(1, Mathf.CeilToInt(target / (float)nx));
            float depth = layer * layerGapInThickness * coinThickness;
            float shift = layer * 0.5f;
            for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int id = ((layer * 64 + j) * 64 + i) * 8 + seed * 131;
                float cu = (i + shift + Hash01(id + 1)) / nx;
                float cv = (j + shift + Hash01(id + 2)) / nz;
                cu -= Mathf.Floor(cu);
                cv -= Mathf.Floor(cv);
                // 排序键：表层优先，同一层内随机，这样少量金币也会均匀散开而不是挤在一角
                slots.Add(((cu * 2f - 1f) * mu, (cv * 2f - 1f) * mv, depth, id, layer + Hash01(id + 6)));
            }
        }
        slots.Sort((a, c) => a.key.CompareTo(c.key));

        // 2. 可见数量：还没铺满车底时一枚对一枚；铺满之后铺满全部候选位置（表层 + 垫层）
        int visible = Fill < FloorCoverFill ? Mathf.Min(coins, slots.Count) : slots.Count;
        visible = Mathf.Min(visible, Mathf.Min(slots.Count, maxVisibleCoins));
        for (int k = 0; k < visible; k++)
            AddCoin(b, slots[k].u, slots[k].v, slots[k].depth, slots[k].id);
    }

    void AddCoin(MeshBuilder b, float u, float v, float depth, int id)
    {
        Vector3 n = SurfaceNormal(u, v, depth);
        float tilt = (Hash01(id + 3) * 2f - 1f) * coinTiltJitter;
        float yaw = Hash01(id + 4) * 360f;
        Vector3 side = Vector3.Cross(n, Mathf.Abs(n.z) < 0.9f ? Vector3.forward : Vector3.right).normalized;
        Vector3 axis = Quaternion.AngleAxis(yaw, n) * Quaternion.AngleAxis(tilt, side) * n;
        Vector3 c = Surface(u, v, depth) + n * (coinThickness * 0.5f);
        CoinShape.Add(b, c, axis, coinRadius, coinThickness, coinSides, coinDetail, yaw);
        VisibleCoins++;
    }
}
