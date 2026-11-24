using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 车斗里的金币堆：只由一枚枚金币堆成，没有填充体。车上的钱就是 <see cref="Count"/>。
/// 挂在车厢的 CoinPile 子物体上（原点 = 车斗内底面中心，局部坐标和车厢平行）。
///
/// 堆法（模拟把金币一枚枚倒进去）：
///  1. 车斗内表面（车底 + 四面斜壁）做成 1 cm 一格的高度场。
///  2. 每枚金币从一个偏向中间的随机位置落下；脚下比自然坡度（<see cref="reposeAngle"/>）陡就往低处滚，直到站得住。
///  3. 金币贴着脚下最高的几个点躺下，按脚下坡度倾斜，再加一点随机歪斜，少数会斜立着靠在别的金币上。
///  4. 把这枚金币"盖"进高度场（按 <see cref="looseness"/> 加厚，模拟金币之间的空隙），下一枚就堆在它上面。
/// 所以金币越多，中间越高，自然堆成一座金币山；新加的金币只是摞在最上面，已有的金币一枚都不动。
/// 从车外落回来的金币用 <see cref="Deposit"/> 按它的落点加进来。
///
/// 交互：只有上面没压着金币的（<see cref="IsFree"/>）才能拿走，拿走后不会有金币悬空。
/// 被完全埋住的金币不画（省面数）。另外生成一个简化的碰撞面（HeapCollider 子物体，Debris 层），
/// 让落下来的金币先在堆上弹一下、滚一下再被吸收。
///
/// 装满之后照收，但堆不再往上长：金币只能堆成从车斗口沿往中间按自然坡度鼓起来的一座小山（见 <see cref="Fits"/>），
/// 再多的只计数不显示（拿走一枚就从这部分补一枚上来）。以前没有这个上限：金币滚到车斗边上就停住，堆成一根比车斗壁高好几倍的柱子，
/// 柱子中间"被埋住不画"的金币从侧面看是空的，上面那几层就浮在车厢上空（用户 2026-11-24）。超过 <see cref="maxCoins"/> 枚也只计数。
/// </summary>
public class CoinPileGenerator : ProceduralMesh
{
    public MineWagonGenerator wagon;

    [Header("数量")]
    [Tooltip("开局（或编辑器里预览）的金币数。运行时用 SetCoins / Deposit / RemoveCoin 改。")]
    [Min(0)] public int coins = 40;
    [Tooltip("每升车斗容积能装多少枚金币（只用来算 Capacity，装满后照收）。")]
    [Min(0.1f)] public float coinsPerLiter = 3f;
    [Tooltip("最多显示和模拟多少枚，超出部分只计数。")]
    public int maxCoins = 240;

    [Header("堆形")]
    [Tooltip("金币堆的自然坡度（度）：比它陡金币就往下滚。")]
    [Range(10f, 50f)] public float reposeAngle = 26f;
    [Tooltip("金币落点偏向中间的程度：落点的标准差占车斗半宽的比例。越小中间越尖。")]
    [Range(0.1f, 1f)] public float centerBias = 0.6f;
    [Tooltip("松散系数：每枚金币把高度场垫高几倍厚度（金币之间有空隙）。越大同样多的金币堆得越高。")]
    [Range(1f, 4f)] public float looseness = 1.25f;
    [Tooltip("车斗口沿以上，金币山最陡能有多陡（度）：比这还高的地方放不下金币，多出来的只计数。")]
    [Range(10f, 60f)] public float heapAngle = 34f;
    [Tooltip("紧贴车斗口沿的金币最多能高出口沿多少（米）。")]
    public float rimAllowance = 0.02f;
    [Tooltip("随机歪斜的最大角度（度）。")]
    [Range(0f, 40f)] public float tiltJitter = 10f;
    [Tooltip("斜立金币的比例。")]
    [Range(0f, 0.3f)] public float leanChance = 0.05f;
    public int seed = 12345;

    [Header("金币")]
    public float coinRadius = 0.042f;
    public float coinThickness = 0.016f;
    [Range(6, 12)] public int coinSides = 10;

    const float Cell = 0.01f;

    public struct HeapCoin
    {
        public int uid;             // 固定编号（序号会因为拿走金币而变，外部用它来认金币）
        public Vector3 position;   // 局部坐标（CoinPile 空间），金币中心
        public Quaternion rotation; // 局部旋转，金币正面朝 rotation * up
        public bool hidden;         // 暂时不画（被悬停替身顶替着）
        public bool covered;        // 被完全埋住，不画
        public bool free;           // 上面没压着别的金币，可以拿
    }

    readonly List<HeapCoin> _coins = new();
    int _nextUid = 1;
    int _overflow;                  // 超过 maxCoins 的部分，只计数
    float[] _base, _height;
    int _nx, _nz;
    Vector2 _half;                  // 高度场覆盖的半宽（车斗开口内侧）
    float _builtWall = -1f;
    System.Random _rng;
    bool _dirtyCoins = true;
    MeshCollider _collider;
    Mesh _colliderMesh;

    /// <summary>车上的金币数（含超出显示上限的部分）。</summary>
    public int Count => _coins.Count + _overflow;
    public int Capacity => wagon == null ? 1 : Mathf.Max(1, Mathf.RoundToInt(wagon.InnerVolume * 1000f * coinsPerLiter));
    public float Fill => Mathf.Clamp01(Count / (float)Capacity);
    public int VisibleCoins { get; private set; }
    public IReadOnlyList<HeapCoin> Coins => _coins;

    // ---------------------------------------------------------------- 对外接口

    /// <summary>直接设成 count 枚（重新堆一遍）。开局清空用 SetCoins(0)。</summary>
    public void SetCoins(int count)
    {
        coins = Mathf.Max(0, count);
        _dirtyCoins = true;
        Rebuild();
    }

    /// <summary>在世界坐标 worldPos 附近加一枚金币（落回车里的金币按它的落点）。</summary>
    public void Deposit(Vector3 worldPos)
    {
        EnsureField();
        _rng ??= new System.Random(seed);
        Vector3 p = transform.InverseTransformPoint(worldPos);
        if (_coins.Count >= maxCoins || !(AddCoin(new Vector2(p.x, p.z)) || AddCoinRandom()))
            _overflow++;
        else
            RefreshFlags();
        coins = Count;
        RebuildMeshOnly();
    }

    /// <summary>离 worldPos 最近、radius 以内、可以拿的金币序号；没有返回 -1。</summary>
    public int FindFree(Vector3 worldPos, float radius, System.Predicate<int> exclude = null)
    {
        Vector3 p = transform.InverseTransformPoint(worldPos);
        int best = -1;
        float bestD = radius * radius;
        for (int i = 0; i < _coins.Count; i++)
        {
            if (!_coins[i].free || _coins[i].hidden || (exclude != null && exclude(i)))
                continue;
            float d = (_coins[i].position - p).sqrMagnitude;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return best;
    }

    /// <summary>最高的一枚可以拿的金币（小人偷时用）；没有返回 -1。</summary>
    public int TopFree(System.Predicate<int> exclude = null)
    {
        int best = -1;
        float bestY = float.MinValue;
        for (int i = 0; i < _coins.Count; i++)
            if (_coins[i].free && !_coins[i].hidden && (exclude == null || !exclude(i)) && _coins[i].position.y > bestY)
            {
                bestY = _coins[i].position.y;
                best = i;
            }
        return best;
    }

    public bool IsFree(int id) => id >= 0 && id < _coins.Count && _coins[id].free;

    /// <summary>固定编号对应的当前序号；不在堆里返回 -1。</summary>
    public int IndexOf(int uid)
    {
        for (int i = 0; i < _coins.Count; i++)
            if (_coins[i].uid == uid)
                return i;
        return -1;
    }

    public int UidAt(int index) => _coins[index].uid;

    public Pose CoinWorldPose(int id)
    {
        var c = _coins[id];
        return new Pose(transform.TransformPoint(c.position), transform.rotation * c.rotation);
    }

    /// <summary>暂时不画某一枚（悬停时由替身金币顶替）。</summary>
    public void SetHidden(int id, bool hidden)
    {
        if (id < 0 || id >= _coins.Count || _coins[id].hidden == hidden)
            return;
        var c = _coins[id];
        c.hidden = hidden;
        _coins[id] = c;
        RebuildMeshOnly();
    }

    /// <summary>
    /// 拿走一枚（只能拿 free 的）。序号会变：之后的金币序号减一，调用方不要缓存序号。
    /// 超出显示上限的部分优先扣（看不见的先拿）。
    /// </summary>
    public bool RemoveCoin(int id)
    {
        if (!IsFree(id))
            return false;
        _rng ??= new System.Random(seed);
        _coins.RemoveAt(id);
        if (_overflow > 0)
        {
            // 看不见的那部分补一枚到堆上，保持显示的金币数不变
            if (AddCoinRandom())
                _overflow--;
        }
        RestampAll();
        coins = Count;
        RebuildMeshOnly();
        return true;
    }

    // ---------------------------------------------------------------- 高度场

    void EnsureField()
    {
        if (wagon == null)
            return;
        if (_base != null && Mathf.Approximately(_builtWall, wagon.wallHeight))
            return;
        _builtWall = wagon.wallHeight;
        float wallTop = wagon.RimY - wagon.InnerFloorY;
        _half = InnerHalfAt(wallTop);
        _nx = Mathf.CeilToInt(_half.x * 2f / Cell) + 1;
        _nz = Mathf.CeilToInt(_half.y * 2f / Cell) + 1;
        _base = new float[_nx * _nz];
        _height = new float[_nx * _nz];
        // 车斗内表面：车底 0，靠墙处按斜壁抬高
        Vector2 floor = InnerHalfAt(0f);
        for (int j = 0; j < _nz; j++)
        for (int i = 0; i < _nx; i++)
        {
            float x = Mathf.Abs(-_half.x + i * Cell), z = Mathf.Abs(-_half.y + j * Cell);
            float hx = x > floor.x ? (x - floor.x) / Mathf.Max(wagon.flare.x, 1e-3f) : 0f;
            float hz = z > floor.y ? (z - floor.y) / Mathf.Max(wagon.flare.y, 1e-3f) : 0f;
            _base[j * _nx + i] = Mathf.Min(Mathf.Max(hx, hz), wallTop + 0.5f);
        }
        System.Array.Copy(_base, _height, _base.Length);
        _coins.Clear();
        _dirtyCoins = true;
    }

    Vector2 InnerHalfAt(float y) => wagon.OuterHalfAt(y + wagon.wallThickness) - Vector2.one * wagon.wallThickness;

    float H(float x, float z)
    {
        int i = Mathf.Clamp(Mathf.RoundToInt((x + _half.x) / Cell), 0, _nx - 1);
        int j = Mathf.Clamp(Mathf.RoundToInt((z + _half.y) / Cell), 0, _nz - 1);
        return _height[j * _nx + i];
    }

    /// <summary>金币脚下最高点：圆形范围内的最大高度。</summary>
    float MaxUnder(Vector2 c, float r)
    {
        float m = float.MinValue;
        int r0 = Mathf.CeilToInt(r / Cell);
        int ci = Mathf.RoundToInt((c.x + _half.x) / Cell), cj = Mathf.RoundToInt((c.y + _half.y) / Cell);
        for (int dj = -r0; dj <= r0; dj++)
        for (int di = -r0; di <= r0; di++)
        {
            if (di * di + dj * dj > r0 * r0)
                continue;
            int i = Mathf.Clamp(ci + di, 0, _nx - 1), j = Mathf.Clamp(cj + dj, 0, _nz - 1);
            m = Mathf.Max(m, _height[j * _nx + i]);
        }
        return m;
    }

    Vector2 Clamp(Vector2 p)
    {
        // 金币中心离墙至少留出 0.6 个半径（靠墙的会斜靠在壁上）
        float mx = _half.x - coinRadius * 0.6f, mz = _half.y - coinRadius * 0.6f;
        return new Vector2(Mathf.Clamp(p.x, -mx, mx), Mathf.Clamp(p.y, -mz, mz));
    }

    float Gauss()
    {
        double u1 = 1.0 - _rng.NextDouble(), u2 = _rng.NextDouble();
        return (float)(System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2));
    }

    /// <summary>随机找个地方落一枚；堆满了试几次都放不下返回 false。</summary>
    bool AddCoinRandom()
    {
        for (int k = 0; k < 4; k++)
            if (AddCoin(new Vector2(Gauss() * centerBias * _half.x, Gauss() * centerBias * _half.y)))
                return true;
        return false;
    }

    /// <summary>
    /// 金币中心在 (p, y) 放不放得下：车斗口沿以下随便放；口沿以上只能在"从口沿往里按 heapAngle 升高"的那座山以内。
    /// </summary>
    bool Fits(Vector2 p, float y)
    {
        float rim = wagon.RimY - wagon.InnerFloorY;
        float inset = Mathf.Max(0f, Mathf.Min(_half.x - Mathf.Abs(p.x), _half.y - Mathf.Abs(p.y)) - coinRadius * 0.6f);
        return y <= rim + rimAllowance + inset * Mathf.Tan(heapAngle * Mathf.Deg2Rad);
    }

    /// <summary>从 start 落下：滚到站得住的地方，躺好，盖进高度场。那里放不下（堆满了）返回 false，什么都不改。</summary>
    bool AddCoin(Vector2 start)
    {
        float tanRepose = Mathf.Tan(reposeAngle * Mathf.Deg2Rad);
        Vector2 p = Clamp(start);
        // 探测距离要跨过一整枚金币（否则邻居还在同一枚金币上，看起来是平的，金币不会滚开）
        float step = coinRadius * 1.5f;
        for (int it = 0; it < 60; it++)
        {
            float hc = MaxUnder(p, coinRadius * 0.5f);
            Vector2 bestP = p;
            float bestH = hc;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI / 4f + (float)_rng.NextDouble() * 0.3f;
                Vector2 q = Clamp(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * step);
                float hq = MaxUnder(q, coinRadius * 0.5f);
                if (hq < bestH)
                {
                    bestH = hq;
                    bestP = q;
                }
            }
            if ((hc - bestH) / step <= tanRepose || bestP == p)
                break;
            p = bestP;
        }
        // 找缝：周围一圈里有更低的空位就落进去，金币先填满缝隙
        {
            float hc = MaxUnder(p, coinRadius * 0.6f);
            Vector2 best = p;
            for (int k = 0; k < 10; k++)
            {
                float a = (float)_rng.NextDouble() * Mathf.PI * 2f, d = coinRadius * (0.4f + (float)_rng.NextDouble() * 0.8f);
                Vector2 q = Clamp(p + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d);
                float hq = MaxUnder(q, coinRadius * 0.6f);
                if (hq < hc - coinThickness * 0.3f)
                {
                    hc = hq;
                    best = q;
                }
            }
            p = best;
        }

        // 脚下的坡度：取圆周上 8 个点的高度，拟合一个斜面
        float r = coinRadius * 0.8f;
        float gx = (MaxUnder(p + new Vector2(r, 0), r * 0.4f) - MaxUnder(p - new Vector2(r, 0), r * 0.4f)) / (2f * r);
        float gz = (MaxUnder(p + new Vector2(0, r), r * 0.4f) - MaxUnder(p - new Vector2(0, r), r * 0.4f)) / (2f * r);
        Vector3 n = new Vector3(-gx, 1f, -gz).normalized;
        // 顺着坡倾斜，但不超过自然坡度（立起来的金币会在高度场里占出一根柱子，把后面的金币越垫越高）
        float slopeAng = Vector3.Angle(n, Vector3.up);
        if (slopeAng > reposeAngle)
            n = Vector3.Slerp(Vector3.up, n, reposeAngle / slopeAng).normalized;
        // 随机歪斜；少数斜靠着
        float jitter = (float)_rng.NextDouble() * tiltJitter;
        if (_rng.NextDouble() < leanChance)
            jitter = 25f + (float)_rng.NextDouble() * 15f;
        float axisAng = (float)_rng.NextDouble() * 360f;
        Vector3 tiltAxis = Quaternion.AngleAxis(axisAng, Vector3.up) * Vector3.right;
        n = Quaternion.AngleAxis(jitter, tiltAxis) * n;
        if (n.y < 0.7f)
            n = Vector3.Slerp(Vector3.up, n, 0.75f).normalized;
        float yaw = (float)_rng.NextDouble() * 360f;
        Quaternion rot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.AngleAxis(yaw, Vector3.up);

        // 贴着脚下最高点躺下：金币底面所在平面经过脚下各点里"最突出"的那个
        float center = float.MinValue;
        int r0 = Mathf.CeilToInt(coinRadius / Cell);
        int ci = Mathf.RoundToInt((p.x + _half.x) / Cell), cj = Mathf.RoundToInt((p.y + _half.y) / Cell);
        for (int dj = -r0; dj <= r0; dj++)
        for (int di = -r0; di <= r0; di++)
        {
            Vector2 d = new(di * Cell, dj * Cell);
            if (d.sqrMagnitude > coinRadius * coinRadius)
                continue;
            int i = Mathf.Clamp(ci + di, 0, _nx - 1), j = Mathf.Clamp(cj + dj, 0, _nz - 1);
            // 斜面上 (dx, dz) 处相对中心的高度差：-(n.x dx + n.z dz) / n.y
            float planeDy = -(n.x * d.x + n.z * d.y) / n.y;
            center = Mathf.Max(center, _height[j * _nx + i] - planeDy);
        }
        float halfT = coinThickness * 0.5f / Mathf.Max(n.y, 0.3f);
        var pos = new Vector3(p.x, center + halfT, p.y);
        if (!Fits(p, pos.y))
            return false;
        _coins.Add(new HeapCoin { uid = _nextUid++, position = pos, rotation = rot });
        Stamp(_coins[^1]);
        return true;
    }

    /// <summary>把一枚金币盖进高度场（按 looseness 加厚）。</summary>
    void Stamp(HeapCoin c)
    {
        Vector3 n = c.rotation * Vector3.up;
        float top = coinThickness * (looseness - 0.5f);
        int r0 = Mathf.CeilToInt(coinRadius / Cell);
        int ci = Mathf.RoundToInt((c.position.x + _half.x) / Cell), cj = Mathf.RoundToInt((c.position.z + _half.y) / Cell);
        for (int dj = -r0; dj <= r0; dj++)
        for (int di = -r0; di <= r0; di++)
        {
            int i = ci + di, j = cj + dj;
            if (i < 0 || j < 0 || i >= _nx || j >= _nz)
                continue;
            float x = -_half.x + i * Cell - c.position.x, z = -_half.y + j * Cell - c.position.z;
            // 投影到金币平面上，在圆盘范围内才算
            Vector3 d = new(x, -(n.x * x + n.z * z) / n.y, z);
            if (d.sqrMagnitude > coinRadius * coinRadius * 1.05f)
                continue;
            float y = c.position.y + d.y + top;
            int k = j * _nx + i;
            if (y > _height[k])
                _height[k] = y;
        }
    }

    void RestampAll()
    {
        System.Array.Copy(_base, _height, _base.Length);
        foreach (var c in _coins)
            Stamp(c);
        RefreshFlags();
    }

    /// <summary>
    /// 每枚金币：上面有没有压着别的（free），是不是被完全埋住（covered）。
    /// free 只看别的金币有没有压在它上面：按它自己倾斜的平面量高度，车斗的斜壁不算。
    /// （以前拿水平面去量，靠着斜壁的和歪得厉害的金币永远算"被压着"，车里剩下的全是这种时，
    /// 小人跳上车一枚都拿不到，下车再上车，一直循环。）
    /// </summary>
    void RefreshFlags()
    {
        float r = coinRadius * 0.5f;
        float rim = wagon != null ? wagon.RimY - wagon.InnerFloorY : float.MaxValue;
        int highest = -1;
        bool anyFree = false;
        for (int i = 0; i < _coins.Count; i++)
        {
            var c = _coins[i];
            Vector3 n = c.rotation * Vector3.up;
            float pad = coinThickness * (looseness - 0.5f);
            float top = c.position.y + pad;
            float above = 0f, minAbove = float.MaxValue;
            foreach (var o in new[] { Vector2.zero, new Vector2(r, 0), new Vector2(-r, 0), new Vector2(0, r), new Vector2(0, -r) })
            {
                float x = c.position.x + o.x, z = c.position.z + o.y;
                float field = H(x, z);
                minAbove = Mathf.Min(minAbove, field - top);
                int ci = Mathf.Clamp(Mathf.RoundToInt((x + _half.x) / Cell), 0, _nx - 1);
                int cj = Mathf.Clamp(Mathf.RoundToInt((z + _half.y) / Cell), 0, _nz - 1);
                if (field <= _base[cj * _nx + ci] + 1e-5f)
                    continue;   // 这里只有车斗的壁，没有金币
                // 这枚金币自己的上表面在这一点的高度（它是斜的）
                float own = top - (n.x * o.x + n.z * o.y) / Mathf.Max(n.y, 0.3f);
                above = Mathf.Max(above, field - own);
            }
            c.free = above < coinThickness * 0.6f;
            // 被埋住不画：上面压实了，而且从侧面也看不到（在车斗口沿以下，或者四周的堆都比它高）
            c.covered = minAbove > coinThickness * 1.5f && (top < rim || !SideExposed(c.position));
            _coins[i] = c;
            anyFree |= c.free;
            if (highest < 0 || c.position.y > _coins[highest].position.y)
                highest = i;
        }
        // 保底：互相压着边、一枚都不算 free 时，最高的那一枚可以拿
        if (!anyFree && highest >= 0)
        {
            var c = _coins[highest];
            c.free = true;
            _coins[highest] = c;
        }
    }

    /// <summary>金币旁边一圈有没有比它低的地方（有就能从侧面看到它）。</summary>
    bool SideExposed(Vector3 p)
    {
        float d = coinRadius * 1.6f;
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI / 4f;
            float x = p.x + Mathf.Cos(a) * d, z = p.z + Mathf.Sin(a) * d;
            if (Mathf.Abs(x) > _half.x || Mathf.Abs(z) > _half.y || H(x, z) < p.y)
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- 生成

    void RebuildMeshOnly()
    {
        _skipRegen = true;
        Rebuild();
        _skipRegen = false;
    }

    bool _skipRegen;

    protected override void Build(MeshBuilder b)
    {
        VisibleCoins = 0;
        if (wagon == null)
            return;
        EnsureField();
        if (!_skipRegen && (_dirtyCoins || _coins.Count + _overflow != coins))
        {
            // 按 coins 重新堆一遍（开局、墙高变了、编辑器里改了数量）
            _rng = new System.Random(seed);
            _coins.Clear();
            _overflow = 0;
            System.Array.Copy(_base, _height, _base.Length);
            for (int i = 0; i < coins; i++)
            {
                if (_coins.Count >= maxCoins || !AddCoinRandom())
                    _overflow++;
            }
            RefreshFlags();
            _dirtyCoins = false;
        }
        _rng ??= new System.Random(seed);

        foreach (var c in _coins)
        {
            if (c.hidden || c.covered)
                continue;
            Vector3 n = c.rotation * Vector3.up;
            // 上层的金币两面都看得到，用完整精度；被半埋的用低精度
            var detail = c.free ? CoinShape.Detail.Full : CoinShape.Detail.Pile;
            float yaw = Quaternion.Angle(Quaternion.identity, c.rotation);
            CoinShape.Add(b, c.position, n, coinRadius, coinThickness, coinSides, detail, yaw);
            VisibleCoins++;
        }
    }

    protected override void OnRebuilt()
    {
        if (wagon == null || _height == null)
            return;
        UpdateCollider();
    }

    /// <summary>简化碰撞面：2 cm 一格的高度场网格（堆面），让落下来的金币先在堆上弹、滚。</summary>
    void UpdateCollider()
    {
        if (_collider == null)
        {
            var t = transform.Find("HeapCollider");
            if (t == null)
            {
                t = new GameObject("HeapCollider").transform;
                t.SetParent(transform, false);
            }
            int debris = LayerMask.NameToLayer("Debris");
            if (debris >= 0)
                t.gameObject.layer = debris;
            _collider = t.GetComponent<MeshCollider>();
            if (_collider == null)
                _collider = t.gameObject.AddComponent<MeshCollider>();
            _colliderMesh = new Mesh { name = "HeapCollider", hideFlags = HideFlags.DontSave };
        }
        if (Application.isPlaying)
            _collider.sharedMaterial = Coin.Physics;
        const int stride = 2;
        int gx = (_nx - 1) / stride + 1, gz = (_nz - 1) / stride + 1;
        var verts = new Vector3[gx * gz];
        for (int j = 0; j < gz; j++)
        for (int i = 0; i < gx; i++)
        {
            int ii = Mathf.Min(i * stride, _nx - 1), jj = Mathf.Min(j * stride, _nz - 1);
            // 金币顶面大约在高度场减去空隙处
            float y = Mathf.Max(_base[jj * _nx + ii], _height[jj * _nx + ii] - coinThickness * (looseness - 1f));
            verts[j * gx + i] = new Vector3(-_half.x + ii * Cell, y, -_half.y + jj * Cell);
        }
        var tris = new List<int>((gx - 1) * (gz - 1) * 6);
        for (int j = 0; j < gz - 1; j++)
        for (int i = 0; i < gx - 1; i++)
        {
            int a = j * gx + i, b = a + 1, c = a + gx, d = c + 1;
            tris.Add(a); tris.Add(c); tris.Add(b);
            tris.Add(b); tris.Add(c); tris.Add(d);
        }
        _colliderMesh.Clear();
        _colliderMesh.vertices = verts;
        _colliderMesh.SetTriangles(tris, 0);
        _colliderMesh.RecalculateBounds();
        _collider.sharedMesh = null;
        _collider.sharedMesh = _colliderMesh;
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (_colliderMesh != null)
        {
            if (Application.isPlaying) Destroy(_colliderMesh);
            else DestroyImmediate(_colliderMesh);
        }
    }
}
