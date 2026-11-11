using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// 根据房间布局（<see cref="RoomLayout"/>）规划一条开口的铁轨路线（起点和终点不相连），用整个房间范围。
///
/// 流程：
/// 1. 栅格化（默认 5 cm 一格）：墙、地板外面、只能绕开的家具记为障碍；可跨的家具记下顶面高度。
/// 2. 距离场：每格到最近障碍的距离（精确欧氏距离）。
/// 3. 路线骨架：离墙 wallClearance、离家具 furnitureClearance 的等值线（两个距离场取较紧的那个，marching squares），取最长的一圈，
///    于是路线沿房间内侧绕一圈，自动绕开柜子、椅子。可跨的桌子此时当作不存在，路线会从上面经过。
/// 4. 平滑：Douglas-Peucker 简化成折线，每个拐角倒圆角（半径 cornerRadius）。圆角切进障碍时在这个拐角缩小半径。
/// 5. 起点和终点：FarApart 模式在环上取两个相距最远的地面点，保留其中较长的一段弧（起点在靠近 startHint 的那头）；
///    Loop 模式在靠近 startHint 的地面段切开一段 gapLength，首尾几乎相接。
/// 6. 高度剖面：桥面高度 = 轨道宽度范围内最高的家具顶面 + deckClearance；先沿路线膨胀，再前后各扫一遍限坡（maxSlopeDeg），
///    最后滑动平均。只会抬高，不会让轨道穿进家具。两座桥之间的地面段短于 mergeGap 时直接连成一座。
/// 7. 桥太多（超过 maxBridges）时，把最高的那座桥下面的家具改成"只能绕开"，从第 1 步重来。
/// 8. 桥墩：架空段每 pierSpacing 一根，立在正下方的支撑面上（地板或桌面），避开桌子边缘。
/// </summary>
public static class TrackPlanner
{
    [System.Serializable]
    public struct Settings
    {
        [Tooltip("栅格边长（米）。")]
        public float cell;
        [Tooltip("路线中心线离墙（和地板边界）的距离（米）。")]
        public float wallClearance;
        [Tooltip("路线中心线离只能绕开的家具的距离（米）。要给站点门架的立柱留位置，所以比车身半宽大不少。")]
        public float furnitureClearance;
        [Tooltip("开运算半径（米）：比它两倍还窄的可走区域不走，凹角的转弯半径至少是它。")]
        public float openRadius;
        public Endpoints endpoints;
        [Tooltip("列车和枕木的半宽加余量（米）。圆角切进障碍时，以它为下限缩小半径；也是采样桥面高度的横向范围。")]
        public float halfWidth;
        public float cornerRadius;
        [Tooltip("实在放不下时，拐角半径最小缩到这里。")]
        public float minCornerRadius;
        [Tooltip("简化等值线的容差（米）。")]
        public float simplifyTolerance;
        [Tooltip("橡皮筋平滑的迭代次数：把等值线贴着家具绕出来的小 S 弯拉直。0 表示不平滑。")]
        public int smoothIterations;
        [Tooltip("平滑时允许比规定距离（离墙、离家具）再靠近多少米。")]
        public float smoothSlack;
        [Tooltip("枕木底面高出家具顶面多少（米）。")]
        public float deckClearance;
        public float maxSlopeDeg;
        [Tooltip("高度剖面滑动平均的半窗口（米），让坡顶、坡底变圆。")]
        public float smoothHalfWindow;
        [Tooltip("两座桥之间的地面段短于这个长度（米）时连成一座。")]
        public float mergeGap;
        public int maxBridges;
        [Tooltip("单座桥（含坡道）最长多少米。靠墙一排桌子会连成一座很长的桥，超过就让路线绕开。")]
        public float maxBridgeLength;
        [Tooltip("起点和终点之间留的缺口长度（米）。")]
        public float gapLength;
        [Tooltip("路线采样间距（米）。")]
        public float sampleStep;
        public float pierSpacing;
        [Tooltip("轨道离下方支撑面超过这个高度才放桥墩。")]
        public float pierMinHeight;

        public static Settings Default => new()
        {
            cell = 0.05f,
            wallClearance = 1.2f,
            furnitureClearance = 0.8f,
            openRadius = 0.4f,
            endpoints = Endpoints.FarApart,
            halfWidth = 0.36f,
            cornerRadius = 0.5f,
            minCornerRadius = 0.25f,
            simplifyTolerance = 0.06f,
            smoothIterations = 400,
            smoothSlack = 0.15f,
            deckClearance = 0.1f,
            maxSlopeDeg = 25f,
            smoothHalfWindow = 0.15f,
            mergeGap = 0.6f,
            maxBridges = 1,
            maxBridgeLength = 7f,
            gapLength = 0.8f,
            sampleStep = 0.025f,
            pierSpacing = 0.6f,
            pierMinHeight = 0.05f,
        };
    }

    public enum Endpoints
    {
        /// <summary>起点和终点在房间两头：环上取两个相距最远的地面点，保留较长的一段弧。</summary>
        FarApart,
        /// <summary>绕房间一圈，起点和终点之间只留 gapLength 的缺口。</summary>
        Loop,
    }

    public struct Pier
    {
        /// <summary>桥墩顶（枕木底面中心）和底（支撑面）的世界坐标。</summary>
        public Vector3 top;
        public float bottomY;
        public Vector3 forward;
    }

    public enum SlotKind { StartGate, CoinStation, FinishGate }

    public struct Slot
    {
        public SlotKind kind;
        /// <summary>站位中心的弧长。</summary>
        public float s;
        /// <summary>站位下面的支撑面离地高度：0 是地板，大于 0 是桌面。</summary>
        public float support;
    }

    public struct Bridge
    {
        public float startS, endS, maxHeight;
        public List<int> boxes;
    }

    public class Result
    {
        public TrackPath path;
        /// <summary>每个采样点离地板的高度（和 path.Points 一一对应）。</summary>
        public List<float> heights = new();
        public List<Pier> piers = new();
        public List<Bridge> bridges = new();
        /// <summary>被改成"只能绕开"的可跨家具（RoomLayout.boxes 的序号）。</summary>
        public HashSet<int> demoted = new();
        public List<string> log = new();
        public Grid grid;
        public List<Vector2> loop, simplified;
        public int tightCorners;
        public bool ok;
        /// <summary>房间大小检查的结果（只有 <see cref="TrackGrowPlanner"/> 填）。</summary>
        public RoomFit fit;
        /// <summary>规划器预留的站位：起点门架、装金币站、终点门架，按弧长排列（只有 <see cref="TrackGrowPlanner"/> 填）。</summary>
        public List<Slot> slots = new();
        /// <summary>轨道和自己交叉的位置（上层的弧长）。</summary>
        public List<float> crossings = new();
    }

    // ---------------------------------------------------------------- 栅格

    public class Grid
    {
        public Vector2 origin; // 格子 (0,0) 的中心
        public float cell;
        public int nx, ny;
        public bool[] hard;
        /// <summary>可跨家具顶面离地高度，没有为 0。</summary>
        public float[] support;
        /// <summary>这一格最高的可跨家具序号，没有为 -1。</summary>
        public int[] owner;
        /// <summary>到最近障碍（墙或家具）的距离（米）。</summary>
        public float[] dist;
        /// <summary>到最近的墙（含地板外面、垂到地面的窗帘）的距离，和到最近的只能绕开的家具的距离（米）。</summary>
        public float[] dWall, dFurn;
        /// <summary>离墙、离家具的余量取较小值：min(到墙距离 − wallClearance, 到家具距离 − furnitureClearance)。路线骨架是它的零等值线。</summary>
        public float[] margin;
        /// <summary>
        /// 提取路线骨架用的场：对"余量 > 0"的区域做形态学开运算（先缩 openRadius 再扩回来）后的有符号距离，零等值线就是路线骨架。
        /// 比 2 × openRadius 还窄的口子和窄条被去掉（路线不会钻进去再折回来，两段轨道挨在一起），凹角被磨圆。
        /// </summary>
        public float[] contour;

        public Vector2 Center(int i, int j) => origin + new Vector2(i, j) * cell;

        public bool Cell(Vector2 p, out int i, out int j)
        {
            i = Mathf.RoundToInt((p.x - origin.x) / cell);
            j = Mathf.RoundToInt((p.y - origin.y) / cell);
            return i >= 0 && j >= 0 && i < nx && j < ny;
        }

        public float Dist(Vector2 p) => Cell(p, out int i, out int j) ? dist[j * nx + i] : 0f;
        /// <summary>离墙、离家具的余量（米），0 就是刚好在规定距离上，负数表示更近。</summary>
        public float Margin(Vector2 p) => Cell(p, out int i, out int j) ? margin[j * nx + i] : -1f;
        public float Support(Vector2 p) => Cell(p, out int i, out int j) ? support[j * nx + i] : 0f;
        public int Owner(Vector2 p) => Cell(p, out int i, out int j) ? owner[j * nx + i] : -1;
        public bool Hard(Vector2 p) => !Cell(p, out int i, out int j) || hard[j * nx + i];
    }

    internal static Grid Rasterize(RoomLayout room, Settings st, HashSet<int> demoted)
    {
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var p in room.floor)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        float pad = st.cell * 3f;
        min -= Vector2.one * pad;
        max += Vector2.one * pad;
        var g = new Grid
        {
            origin = min,
            cell = st.cell,
            nx = Mathf.CeilToInt((max.x - min.x) / st.cell) + 1,
            ny = Mathf.CeilToInt((max.y - min.y) / st.cell) + 1,
        };
        int n = g.nx * g.ny;
        g.hard = new bool[n];
        g.support = new float[n];
        g.owner = new int[n];
        var wallMask = new bool[n];
        var furnMask = new bool[n];
        const float wallHalf = 0.04f;
        for (int j = 0; j < g.ny; j++)
        for (int i = 0; i < g.nx; i++)
        {
            int k = j * g.nx + i;
            Vector2 p = g.Center(i, j);
            g.owner[k] = -1;
            bool wall = !room.InsideFloor(p);
            if (!wall)
                foreach (var (a, b) in room.walls)
                    if (DistToSegment(p, a, b) < wallHalf)
                    {
                        wall = true;
                        break;
                    }
            wallMask[k] = wall;
            bool hard = false;
            if (!wall)
            {
                for (int bi = 0; bi < room.boxes.Count; bi++)
                {
                    var box = room.boxes[bi];
                    if (box.kind == RoomLayout.BoxKind.Ignored || !box.Contains(p))
                        continue;
                    if (box.label == "Curtain" && box.kind == RoomLayout.BoxKind.Blocking)
                    {
                        // 垂到地面的窗帘挂在墙上，按墙算离墙距离
                        wall = true;
                        break;
                    }
                    if (box.kind == RoomLayout.BoxKind.Blocking || demoted.Contains(bi))
                    {
                        hard = true;
                        break;
                    }
                    float top = box.topY - room.floorY;
                    if (top > g.support[k])
                    {
                        g.support[k] = top;
                        g.owner[k] = bi;
                    }
                }
            }
            wallMask[k] = wall;
            furnMask[k] = hard;
            g.hard[k] = wall || hard;
        }
        g.dist = DistanceTransform(g.hard, g.nx, g.ny, g.cell);
        var dWall = DistanceTransform(wallMask, g.nx, g.ny, g.cell);
        var dFurn = DistanceTransform(furnMask, g.nx, g.ny, g.cell);
        g.dWall = dWall;
        g.dFurn = dFurn;
        g.margin = new float[n];
        for (int k = 0; k < n; k++)
            g.margin[k] = Mathf.Min(dWall[k] - st.wallClearance, dFurn[k] - st.furnitureClearance);

        // 开运算：腐蚀（离"余量 ≤ 0"的格子至少 openRadius）→ 膨胀（离腐蚀结果不超过 openRadius）
        var outside = new bool[n];
        for (int k = 0; k < n; k++)
            outside[k] = g.margin[k] <= 0f;
        var dIn = DistanceTransform(outside, g.nx, g.ny, g.cell);
        var eroded = new bool[n];
        for (int k = 0; k < n; k++)
            eroded[k] = dIn[k] >= st.openRadius;
        var dE = DistanceTransform(eroded, g.nx, g.ny, g.cell);
        g.contour = new float[n];
        for (int k = 0; k < n; k++)
            g.contour[k] = st.openRadius - dE[k];
        return g;
    }

    static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>Felzenszwalb–Huttenlocher 精确欧氏距离变换，先按列后按行各做一遍一维变换（用 double，避免大数相减丢精度）。</summary>
    internal static float[] DistanceTransform(bool[] mask, int nx, int ny, float cell)
    {
        const double inf = 1e10;
        var result = new float[nx * ny];
        var f = new double[nx * ny];
        for (int k = 0; k < f.Length; k++)
            f[k] = mask[k] ? 0.0 : inf;
        int m = Mathf.Max(nx, ny);
        var buf = new double[m];
        var outBuf = new double[m];
        var v = new int[m];
        var z = new double[m + 1];
        for (int i = 0; i < nx; i++)
        {
            for (int j = 0; j < ny; j++)
                buf[j] = f[j * nx + i];
            Edt1D(buf, ny, outBuf, v, z);
            for (int j = 0; j < ny; j++)
                f[j * nx + i] = outBuf[j];
        }
        for (int j = 0; j < ny; j++)
        {
            for (int i = 0; i < nx; i++)
                buf[i] = f[j * nx + i];
            Edt1D(buf, nx, outBuf, v, z);
            for (int i = 0; i < nx; i++)
                result[j * nx + i] = (float)System.Math.Sqrt(outBuf[i]) * cell;
        }
        return result;
    }

    static void Edt1D(double[] f, int n, double[] d, int[] v, double[] z)
    {
        int k = 0;
        v[0] = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;
        for (int q = 1; q < n; q++)
        {
            double s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
            while (s <= z[k])
            {
                k--;
                s = ((f[q] + (double)q * q) - (f[v[k]] + (double)v[k] * v[k])) / (2.0 * q - 2.0 * v[k]);
            }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q)
                k++;
            int p = v[k];
            d[q] = (double)(q - p) * (q - p) + f[p];
        }
    }

    // ---------------------------------------------------------------- 等值线

    /// <summary>marching squares：dist − level 的零等值线，连成闭合环，返回最长的一圈。</summary>
    static List<Vector2> LongestContour(Grid g)
    {
        int nx = g.nx, ny = g.ny;
        float V(int i, int j) => g.contour[j * nx + i];
        // 边编号：横边 (i,j)-(i+1,j) = 2*(j*nx+i)，竖边 (i,j)-(i,j+1) = 2*(j*nx+i)+1
        var point = new Dictionary<int, Vector2>();
        var links = new Dictionary<int, List<int>>();
        Vector2 EdgePoint(int e)
        {
            if (point.TryGetValue(e, out var p))
                return p;
            int c = e >> 1, i = c % nx, j = c / nx;
            bool horizontal = (e & 1) == 0;
            int i2 = horizontal ? i + 1 : i, j2 = horizontal ? j : j + 1;
            float a = V(i, j), b = V(i2, j2);
            float t = Mathf.Abs(a - b) > 1e-9f ? a / (a - b) : 0.5f;
            p = Vector2.Lerp(g.Center(i, j), g.Center(i2, j2), Mathf.Clamp01(t));
            point[e] = p;
            return p;
        }
        void Link(int a, int b)
        {
            if (!links.TryGetValue(a, out var la)) links[a] = la = new List<int>(2);
            if (!links.TryGetValue(b, out var lb)) links[b] = lb = new List<int>(2);
            la.Add(b);
            lb.Add(a);
        }
        for (int j = 0; j < ny - 1; j++)
        for (int i = 0; i < nx - 1; i++)
        {
            float v0 = V(i, j), v1 = V(i + 1, j), v2 = V(i + 1, j + 1), v3 = V(i, j + 1);
            int idx = (v0 > 0 ? 1 : 0) | (v1 > 0 ? 2 : 0) | (v2 > 0 ? 4 : 0) | (v3 > 0 ? 8 : 0);
            if (idx == 0 || idx == 15)
                continue;
            int bottom = 2 * (j * nx + i), top = 2 * ((j + 1) * nx + i);
            int left = 2 * (j * nx + i) + 1, right = 2 * (j * nx + i + 1) + 1;
            switch (idx)
            {
                case 1: case 14: Link(left, bottom); break;
                case 2: case 13: Link(bottom, right); break;
                case 3: case 12: Link(left, right); break;
                case 4: case 11: Link(right, top); break;
                case 6: case 9: Link(bottom, top); break;
                case 7: case 8: Link(left, top); break;
                case 5:
                case 10:
                {
                    bool centerPositive = (v0 + v1 + v2 + v3) > 0f;
                    // 5: 0、2 角为正；10: 1、3 角为正
                    if ((idx == 5) == centerPositive)
                    {
                        Link(left, top);
                        Link(bottom, right);
                    }
                    else
                    {
                        Link(left, bottom);
                        Link(right, top);
                    }
                    break;
                }
            }
        }

        var visited = new HashSet<int>();
        List<Vector2> best = null;
        float bestLen = 0f;
        foreach (int start in links.Keys)
        {
            if (visited.Contains(start))
                continue;
            var loop = new List<Vector2>();
            int prev = -1, cur = start;
            bool closed = false;
            while (true)
            {
                visited.Add(cur);
                loop.Add(EdgePoint(cur));
                var nb = links[cur];
                int next = -1;
                foreach (int x in nb)
                    if (x != prev && !(x == start && loop.Count < 3))
                    {
                        next = x;
                        break;
                    }
                if (next == -1)
                    break;
                if (next == start)
                {
                    closed = true;
                    break;
                }
                if (visited.Contains(next))
                    break;
                prev = cur;
                cur = next;
            }
            if (!closed)
                continue;
            float len = 0f;
            for (int k = 0; k < loop.Count; k++)
                len += Vector2.Distance(loop[k], loop[(k + 1) % loop.Count]);
            if (len > bestLen)
            {
                bestLen = len;
                best = loop;
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- 简化和圆角

    static List<Vector2> SimplifyClosed(List<Vector2> loop, float tol, System.Func<Vector2, Vector2, bool> segmentOk = null)
    {
        // 从离第 0 点最远的点切成两半，各做一遍 Douglas-Peucker
        int far = 0;
        float best = -1f;
        for (int i = 0; i < loop.Count; i++)
        {
            float d = (loop[i] - loop[0]).sqrMagnitude;
            if (d > best)
            {
                best = d;
                far = i;
            }
        }
        var a = loop.GetRange(0, far + 1);
        var b = loop.GetRange(far, loop.Count - far);
        b.Add(loop[0]);
        var ra = DouglasPeucker(a, tol, segmentOk);
        var rb = DouglasPeucker(b, tol, segmentOk);
        ra.RemoveAt(ra.Count - 1);
        rb.RemoveAt(rb.Count - 1);
        ra.AddRange(rb);
        return ra;
    }

    /// <summary>
    /// 橡皮筋平滑（Taubin λ/μ，整圈不会越缩越小）：先按 15 cm 重采样，每个点往相邻两点的中点拉；
    /// 移动后离墙、离家具的余量低于 minMargin、或者离障碍不到 minClear 时，这一步不动。
    /// </summary>
    static List<Vector2> SmoothLoop(List<Vector2> loop, Grid g, int iterations, float minMargin, float minClear)
    {
        if (iterations <= 0)
            return loop;
        // 按弧长重采样
        const float spacing = 0.15f;
        float total = 0f;
        for (int i = 0; i < loop.Count; i++)
            total += Vector2.Distance(loop[i], loop[(i + 1) % loop.Count]);
        int n = Mathf.Max(8, Mathf.RoundToInt(total / spacing));
        var pts = new Vector2[n];
        float step = total / n, acc = 0f;
        int seg = 0;
        float segStart = 0f;
        for (int k = 0; k < n; k++)
        {
            float target = k * step;
            while (true)
            {
                float len = Vector2.Distance(loop[seg], loop[(seg + 1) % loop.Count]);
                if (segStart + len >= target || seg == loop.Count - 1)
                {
                    float t = len > 1e-6f ? Mathf.Clamp01((target - segStart) / len) : 0f;
                    pts[k] = Vector2.Lerp(loop[seg], loop[(seg + 1) % loop.Count], t);
                    break;
                }
                segStart += len;
                seg++;
            }
        }
        _ = acc;
        var next = new Vector2[n];
        foreach (int it in System.Linq.Enumerable.Range(0, iterations * 2))
        {
            float k = it % 2 == 0 ? 0.5f : -0.53f;
            for (int i = 0; i < n; i++)
            {
                Vector2 avg = (pts[(i - 1 + n) % n] + pts[(i + 1) % n]) * 0.5f;
                Vector2 cand = pts[i] + (avg - pts[i]) * k;
                next[i] = g.Margin(cand) >= minMargin && g.Dist(cand) >= minClear ? cand : pts[i];
            }
            (pts, next) = (next, pts);
        }
        return new List<Vector2>(pts);
    }

    /// <summary>闭合环的 Catmull-Rom（centripetal 近似用均匀参数即可，点已经是等距的）按 step 采样。</summary>
    static List<Vector2> CatmullRomClosed(List<Vector2> ctrl, float step)
    {
        int n = ctrl.Count;
        var r = new List<Vector2>();
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = ctrl[(i - 1 + n) % n], p1 = ctrl[i], p2 = ctrl[(i + 1) % n], p3 = ctrl[(i + 2) % n];
            int m = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(p1, p2) / step));
            for (int k = 0; k < m; k++)
            {
                float t = k / (float)m, t2 = t * t, t3 = t2 * t;
                r.Add(0.5f * (2f * p1 + (-p0 + p2) * t + (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 + (-p0 + 3f * p1 - 3f * p2 + p3) * t3));
            }
        }
        return r;
    }

    /// <summary>转弯半径小于 minRadius 的弯道个数（按 0.3 m 窗口估算曲率，相邻的算一个）。</summary>
    static int CountTightBends(List<Vector2> pts, float minRadius)
    {
        int n = pts.Count, w = 6, count = 0;
        bool inBend = false;
        for (int i = 0; i < n; i++)
        {
            Vector2 a = pts[(i - w + n) % n], b = pts[i], c = pts[(i + w) % n];
            float ab = Vector2.Distance(a, b), bc = Vector2.Distance(b, c), ca = Vector2.Distance(c, a);
            float cross = Mathf.Abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x));
            float radius = cross > 1e-6f ? ab * bc * ca / (2f * cross) : float.MaxValue;
            bool tight = radius < minRadius;
            if (tight && !inBend)
                count++;
            inBend = tight;
        }
        return count;
    }

    /// <summary>Douglas-Peucker；segmentOk 不为空时，简化后的线段不满足它（比如离障碍太近）也要继续细分。</summary>
    static List<Vector2> DouglasPeucker(List<Vector2> pts, float tol, System.Func<Vector2, Vector2, bool> segmentOk = null)
    {
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (s, e) = stack.Pop();
            float maxD = 0f;
            int idx = -1;
            for (int i = s + 1; i < e; i++)
            {
                float d = DistToSegment(pts[i], pts[s], pts[e]);
                if (d > maxD)
                {
                    maxD = d;
                    idx = i;
                }
            }
            if (idx >= 0 && (maxD > tol || (segmentOk != null && !segmentOk(pts[s], pts[e]))))
            {
                keep[idx] = true;
                stack.Push((s, idx));
                stack.Push((idx, e));
            }
        }
        var r = new List<Vector2>();
        for (int i = 0; i < pts.Count; i++)
            if (keep[i])
                r.Add(pts[i]);
        return r;
    }

    /// <summary>
    /// 闭合折线每个拐角倒圆角，按 step 采样。radii[i] 是第 i 个拐角想要的半径，
    /// 切线长度不超过相邻两边各一半，放不下时自动缩小。cornerOf[k] 记录第 k 个采样点属于哪个拐角的圆弧（直线段为 -1）。
    /// </summary>
    static List<Vector2> FilletClosed(List<Vector2> poly, float[] radii, float step, List<int> cornerOf, float[] actualRadius)
    {
        int n = poly.Count;
        var tIn = new Vector2[n];
        var tOut = new Vector2[n];
        var centers = new Vector2[n];
        var arcAngle = new float[n];
        var startDir = new Vector2[n];
        var turnSign = new float[n];
        for (int i = 0; i < n; i++)
        {
            Vector2 p = poly[i], a = poly[(i - 1 + n) % n], b = poly[(i + 1) % n];
            Vector2 d0 = (p - a).normalized, d1 = (b - p).normalized;
            float cross = d0.x * d1.y - d0.y * d1.x;
            float theta = Mathf.Acos(Mathf.Clamp(Vector2.Dot(d0, d1), -1f, 1f)); // 转角
            if (theta < 1e-3f)
            {
                tIn[i] = tOut[i] = p;
                arcAngle[i] = 0f;
                actualRadius[i] = 0f;
                continue;
            }
            float tan = Mathf.Tan(theta * 0.5f);
            float tMax = Mathf.Min(Vector2.Distance(a, p), Vector2.Distance(p, b)) * 0.5f;
            float t = Mathf.Min(radii[i] * tan, tMax);
            float r = t / tan;
            actualRadius[i] = r;
            tIn[i] = p - d0 * t;
            tOut[i] = p + d1 * t;
            float sign = Mathf.Sign(cross); // +1 左转
            Vector2 normal = new Vector2(-d0.y, d0.x) * sign;
            centers[i] = tIn[i] + normal * r;
            arcAngle[i] = theta;
            startDir[i] = tIn[i] - centers[i];
            turnSign[i] = sign;
        }

        var outPts = new List<Vector2>();
        cornerOf.Clear();
        for (int i = 0; i < n; i++)
        {
            // 圆弧 i
            if (arcAngle[i] > 0f)
            {
                float r = actualRadius[i];
                int segs = Mathf.Max(1, Mathf.CeilToInt(arcAngle[i] * r / step));
                for (int k = 0; k < segs; k++)
                {
                    float ang = turnSign[i] * arcAngle[i] * k / segs;
                    float c = Mathf.Cos(ang), s = Mathf.Sin(ang);
                    Vector2 v = startDir[i];
                    outPts.Add(centers[i] + new Vector2(v.x * c - v.y * s, v.x * s + v.y * c));
                    cornerOf.Add(i);
                }
            }
            else
            {
                outPts.Add(poly[i]);
                cornerOf.Add(i);
            }
            // 直线段 i → i+1
            Vector2 from = arcAngle[i] > 0f ? tOut[i] : poly[i];
            int j = (i + 1) % n;
            Vector2 to = arcAngle[j] > 0f ? tIn[j] : poly[j];
            float len = Vector2.Distance(from, to);
            int m = Mathf.Max(1, Mathf.CeilToInt(len / step));
            for (int k = 0; k < m; k++)
            {
                outPts.Add(Vector2.Lerp(from, to, k / (float)m));
                cornerOf.Add(-1);
            }
        }
        return outPts;
    }

    // ---------------------------------------------------------------- 主流程

    public static Result Plan(RoomLayout room, Settings st, Vector2? startHint = null)
    {
        var res = new Result();
        for (int attempt = 0; attempt < 40; attempt++)
        {
            res.grid = Rasterize(room, st, res.demoted);
            if (!PlanOnce(room, st, startHint, res))
                return res;
            var tooLong = res.bridges.Where(b => b.endS - b.startS > st.maxBridgeLength).ToList();
            if (res.bridges.Count <= st.maxBridges && tooLong.Count == 0)
            {
                res.ok = true;
                break;
            }
            // 桥太长：最长那座下面的家具改成只能绕开；桥太多：最高那座。然后重来
            var worst = tooLong.Count > 0
                ? tooLong.OrderByDescending(b => b.endS - b.startS).First()
                : res.bridges.OrderByDescending(b => b.maxHeight).First();
            // 每次只改一组：这座桥下面最高的家具，连同和它叠在一起的（桌上的显示器、桌子本身）
            int pick = worst.boxes.Where(b => !res.demoted.Contains(b)).OrderByDescending(b => room.boxes[b].topY).DefaultIfEmpty(-1).First();
            if (pick < 0)
            {
                res.log.Add("桥下面没有能再改的家具，停止");
                break;
            }
            var group = new List<int> { pick };
            for (int b = 0; b < room.boxes.Count; b++)
                if (b != pick && room.boxes[b].kind == RoomLayout.BoxKind.Bridgeable && Overlaps(room.boxes[b], room.boxes[pick]))
                    group.Add(b);
            foreach (int bi in group)
                res.demoted.Add(bi);
            string why = tooLong.Count > 0 ? $"桥长 {worst.endS - worst.startS:F1} m > {st.maxBridgeLength} m" : $"桥 {res.bridges.Count} 座 > {st.maxBridges}，最高 {worst.maxHeight:F2} m";
            res.log.Add($"{why}：把 [{string.Join(",", group.Select(b => room.boxes[b].label + "#" + b))}] 改成绕开");
        }
        if (!res.ok)
            res.log.Add("重试次数用完，桥的数量仍然超过上限");
        BuildPiers(room, st, res);
        foreach (var b in res.bridges)
            res.log.Add($"  桥 s={b.startS:F1}–{b.endS:F1} m，长 {b.endS - b.startS:F1} m，最高 {b.maxHeight:F2} m，家具 [{string.Join(",", b.boxes.Select(x => room.boxes[x].label + "#" + x))}]");
        res.log.Add($"轨道长 {res.path.Length:F1} m，桥 {res.bridges.Count} 座，桥墩 {res.piers.Count} 根，半径不足的拐角 {res.tightCorners} 个");
        return res;
    }

    static bool PlanOnce(RoomLayout room, Settings st, Vector2? startHint, Result res)
    {
        var g = res.grid;
        res.loop = LongestContour(g);
        if (res.loop == null || res.loop.Count < 8)
        {
            res.log.Add($"找不到离墙 {st.wallClearance} m、离家具 {st.furnitureClearance} m 的闭合路线：房间太小或太乱");
            return false;
        }
        // 简化容差大一些，拉出更长的直线段（方便放站点）；但简化后的每一段都不能离障碍太近
        float minClear = st.halfWidth + 0.05f;
        bool SegmentClear(Vector2 a, Vector2 b)
        {
            float len = Vector2.Distance(a, b);
            int n = Mathf.Max(1, Mathf.CeilToInt(len / g.cell));
            for (int k = 0; k <= n; k++)
                if (g.Dist(Vector2.Lerp(a, b, k / (float)n)) < minClear)
                    return false;
            return true;
        }
        List<Vector2> pts;
        if (st.smoothIterations > 0)
        {
            // 橡皮筋平滑后的点已经是一条顺滑的环，直接用 Catmull-Rom 插值采样；转弯半径看平滑的结果
            var smooth = SmoothLoop(res.loop, g, st.smoothIterations, -st.smoothSlack, minClear);
            res.simplified = smooth;
            pts = CatmullRomClosed(smooth, st.sampleStep);
            res.tightCorners = CountTightBends(pts, st.minCornerRadius * 1.6f);
        }
        else
        {
            var poly = SimplifyClosed(res.loop, st.simplifyTolerance, SegmentClear);
            res.simplified = poly;
            // 圆角：切进障碍的拐角逐步缩小半径
            var radii = Enumerable.Repeat(st.cornerRadius, poly.Count).ToArray();
            var actual = new float[poly.Count];
            var cornerOf = new List<int>();
            pts = null;
            for (int iter = 0; iter < 8; iter++)
            {
                pts = FilletClosed(poly, radii, st.sampleStep, cornerOf, actual);
                var bad = new HashSet<int>();
                for (int k = 0; k < pts.Count; k++)
                    if (cornerOf[k] >= 0 && g.Dist(pts[k]) < st.halfWidth)
                        bad.Add(cornerOf[k]);
                bool changed = false;
                foreach (int c in bad)
                    if (radii[c] > st.minCornerRadius)
                    {
                        radii[c] = Mathf.Max(st.minCornerRadius, radii[c] * 0.7f);
                        changed = true;
                    }
                if (!changed)
                    break;
            }
            res.tightCorners = actual.Count(r => r > 0f && r < st.cornerRadius * 0.99f);
        }

        // 横向范围内最高的桥面支撑
        int n = pts.Count;
        var support = new float[n];
        var owners = new List<HashSet<int>>(n);
        for (int k = 0; k < n; k++)
        {
            Vector2 p = pts[k], q = pts[(k + 1) % n];
            Vector2 dir = (q - p).sqrMagnitude > 1e-10f ? (q - p).normalized : Vector2.right;
            Vector2 side = new(-dir.y, dir.x);
            var set = new HashSet<int>();
            for (float o = -st.halfWidth; o <= st.halfWidth + 1e-4f; o += g.cell)
            {
                Vector2 x = p + side * o;
                float s = g.Support(x);
                if (s > support[k])
                    support[k] = s;
                int ow = g.Owner(x);
                if (ow >= 0)
                    set.Add(ow);
            }
            owners.Add(set);
        }

        Vector2 hint = startHint ?? Centroid(room.floor);
        float slope = Mathf.Tan(st.maxSlopeDeg * Mathf.Deg2Rad);
        // 端点前后都要是地面：留出一段坡道的长度，再加 1.5 m 平地，列车起步和进终点都在平地上
        int reach = Mathf.CeilToInt((1.5f + 1.0f / slope) / st.sampleStep);
        var ground = new bool[n];
        for (int k = 0; k < n; k++)
        {
            ground[k] = true;
            for (int w = -reach; w <= reach && ground[k]; w++)
                if (support[(k + w + n) % n] > 0f)
                    ground[k] = false;
        }

        List<int> order; // 路线依次经过的环上采样点
        // 端点还要在直线段上（前后各 0.8 m 方向变化不超过 12°），不能停在弯道或回头弯里
        int straightN = Mathf.CeilToInt(0.8f / st.sampleStep);
        for (int k = 0; k < n; k++)
        {
            if (!ground[k])
                continue;
            Vector2 d0 = pts[(k + 1) % n] - pts[(k - straightN + n) % n];
            Vector2 d1 = pts[(k + straightN) % n] - pts[(k - 1 + n) % n];
            if (Vector2.Angle(d0, d1) > 12f)
                ground[k] = false;
        }
        if (st.endpoints == Endpoints.FarApart)
            order = FarApartArc(pts, ground, support, hint, res);
        else
            order = LoopWithGap(pts, ground, hint, st, res);
        int count = order.Count;
        var route = new List<Vector2>(count);
        var req = new float[count];
        var routeOwners = new List<HashSet<int>>(count);
        foreach (int idx in order)
        {
            route.Add(pts[idx]);
            req[route.Count - 1] = support[idx] > 0f ? support[idx] + st.deckClearance : 0f;
            routeOwners.Add(owners[idx]);
        }

        // 高度剖面
        float ds = st.sampleStep;
        int halfWin = Mathf.Max(1, Mathf.RoundToInt(st.smoothHalfWindow / ds));
        var h = Dilate(req, halfWin);
        LimitSlope(h, slope * ds);
        // 两座桥之间的短地面段填平
        int mergeN = Mathf.RoundToInt(st.mergeGap / ds);
        for (int k = 0; k < count; k++)
        {
            if (h[k] > 0f || k == 0 || h[k - 1] <= 0f)
                continue;
            int e = k;
            while (e < count && h[e] <= 0f)
                e++;
            if (e < count && e - k < mergeN)
            {
                float deck = Mathf.Min(h[k - 1], h[e]);
                for (int x = k; x < e; x++)
                    h[x] = deck;
            }
            k = e;
        }
        for (int k = 0; k < count; k++)
            h[k] = Mathf.Max(h[k], Dilate1(req, k, halfWin));
        LimitSlope(h, slope * ds);
        h = Smooth(h, halfWin);
        for (int k = 0; k < count; k++)
            if (h[k] < 0.002f)
                h[k] = 0f;

        // 桥
        res.bridges.Clear();
        for (int k = 0; k < count; k++)
        {
            if (h[k] <= 0f)
                continue;
            int e = k;
            var boxes = new HashSet<int>();
            float maxH = 0f;
            while (e < count && h[e] > 0f)
            {
                maxH = Mathf.Max(maxH, h[e]);
                boxes.UnionWith(routeOwners[e]);
                e++;
            }
            res.bridges.Add(new Bridge { startS = k * ds, endS = e * ds, maxHeight = maxH, boxes = boxes.ToList() });
            k = e;
        }

        var pts3 = new List<Vector3>(count);
        for (int k = 0; k < count; k++)
            pts3.Add(new Vector3(route[k].x, room.floorY + h[k], route[k].y));
        res.path = new TrackPath(pts3);
        res.heights = h.ToList();
        return true;
    }

    /// <summary>两个水平矩形是否重叠（任一个的角或中心落在另一个里面，对叠放的桌子和显示器够用）。</summary>
    static bool Overlaps(RoomLayout.Box a, RoomLayout.Box b)
    {
        foreach (var (x, y) in new[] { (a, b), (b, a) })
        {
            if (y.Contains(x.center))
                return true;
            Vector2 ay = new(-x.axisX.y, x.axisX.x);
            foreach (var sx in new[] { -1f, 1f })
            foreach (var sy in new[] { -1f, 1f })
                if (y.Contains(x.center + x.axisX * x.half.x * sx + ay * x.half.y * sy))
                    return true;
        }
        return false;
    }

    /// <summary>
    /// 选起点和终点：在环上所有合格的点（地面、直线段）里找一对，两点把环分成两段弧，保留分高的那段。
    /// 分数 = 弧长 − ElevatedPenalty × 架空长度 + 2 × 两点直线距离，并且两点至少相距 3 m（起点和终点在空间上分开）。
    /// 这样轨道尽量长、架空不太多，起点和终点又不会挨在一起。起点是离 hint 近的那一头。
    /// </summary>
    /// <summary>选弧时每米架空扣多少分（相对每米地面 +1 分）。装金币站只能放在地面上，所以架空扣得重一点。</summary>
    public static float ElevatedPenalty = 1.0f;

    static List<int> FarApartArc(List<Vector2> pts, bool[] ground, float[] support, Vector2 hint, Result res)
    {
        int n = pts.Count;
        // 架空的前缀和，O(1) 求任意一段弧上的架空采样数
        var elevPrefix = new int[n + 1];
        for (int k = 0; k < n; k++)
            elevPrefix[k + 1] = elevPrefix[k] + (support[k] > 0f ? 1 : 0);
        int Elev(int from, int len)
        {
            int end = from + len;
            return end <= n ? elevPrefix[end] - elevPrefix[from] : elevPrefix[n] - elevPrefix[from] + elevPrefix[end - n];
        }
        var candidates = new List<int>();
        for (int k = 0; k < n; k += 4)
            if (ground[k])
                candidates.Add(k);
        if (candidates.Count < 2)
        {
            res.log.Add("合格的端点太少，端点可能在坡上或弯道上");
            candidates.Clear();
            for (int k = 0; k < n; k += 4)
                candidates.Add(k);
        }
        const float minApart = 3f;
        float best = float.MinValue;
        int bestFrom = candidates[0], bestLen = n / 2;
        float bestDist = 0f;
        float step = 0f;
        for (int k = 0; k < n; k++)
            step += Vector2.Distance(pts[k], pts[(k + 1) % n]);
        step /= n;
        foreach (bool relax in new[] { false, true })
        {
            for (int x = 0; x < candidates.Count; x++)
            for (int y = x + 1; y < candidates.Count; y++)
            {
                int a = candidates[x], b = candidates[y];
                float d = Vector2.Distance(pts[a], pts[b]);
                if (!relax && d < minApart)
                    continue;
                int lenAB = b - a, lenBA = n - lenAB;
                float sAB = (lenAB - ElevatedPenalty * Elev(a, lenAB)) * step, sBA = (lenBA - ElevatedPenalty * Elev(b, lenBA)) * step;
                bool ab = sAB >= sBA;
                float score = Mathf.Max(sAB, sBA) + 2f * d;
                if (score > best)
                {
                    best = score;
                    bestFrom = ab ? a : b;
                    bestLen = ab ? lenAB : lenBA;
                    bestDist = d;
                }
            }
            if (best > float.MinValue)
                break;
        }
        var order = new List<int>(bestLen + 1);
        for (int k = 0; k <= bestLen; k++)
            order.Add((bestFrom + k) % n);
        if (Vector2.Distance(pts[order[^1]], hint) < Vector2.Distance(pts[order[0]], hint))
            order.Reverse();
        res.log.Add($"起点和终点直线相距 {bestDist:F1} m");
        return order;
    }

    /// <summary>绕一圈，在靠近 hint 的地面段切开 gapLength。</summary>
    static List<int> LoopWithGap(List<Vector2> pts, bool[] ground, Vector2 hint, Settings st, Result res)
    {
        int n = pts.Count, cut = -1;
        float bestD = float.MaxValue;
        for (int pass = 0; pass < 2 && cut < 0; pass++)
            for (int k = 0; k < n; k++)
            {
                if (pass == 0 && !ground[k])
                    continue;
                float d = Vector2.Distance(pts[k], hint);
                if (d < bestD)
                {
                    bestD = d;
                    cut = k;
                }
            }
        if (!ground[cut])
            res.log.Add("没有足够长的地面段放起终点，起点可能在坡上");
        int gapHalf = Mathf.CeilToInt(st.gapLength * 0.5f / st.sampleStep);
        var order = new List<int>();
        for (int k = 0; k < n - 2 * gapHalf; k++)
            order.Add((cut + gapHalf + k) % n);
        return order;
    }

    internal static float Dilate1(float[] a, int k, int w)
    {
        float m = 0f;
        for (int x = Mathf.Max(0, k - w); x <= Mathf.Min(a.Length - 1, k + w); x++)
            m = Mathf.Max(m, a[x]);
        return m;
    }

    internal static float[] Dilate(float[] a, int w)
    {
        var r = new float[a.Length];
        for (int k = 0; k < a.Length; k++)
            r[k] = Dilate1(a, k, w);
        return r;
    }

    /// <summary>前后各扫一遍，相邻两点高度差不超过 maxStep；只抬高。</summary>
    internal static void LimitSlope(float[] h, float maxStep)
    {
        for (int k = 1; k < h.Length; k++)
            h[k] = Mathf.Max(h[k], h[k - 1] - maxStep);
        for (int k = h.Length - 2; k >= 0; k--)
            h[k] = Mathf.Max(h[k], h[k + 1] - maxStep);
    }

    internal static float[] Smooth(float[] a, int w)
    {
        var r = new float[a.Length];
        for (int k = 0; k < a.Length; k++)
        {
            float sum = 0f;
            int c = 0;
            for (int x = k - w; x <= k + w; x++)
            {
                sum += a[Mathf.Clamp(x, 0, a.Length - 1)];
                c++;
            }
            r[k] = sum / c;
        }
        return r;
    }

    internal static Vector2 Centroid(List<Vector2> poly)
    {
        Vector2 c = Vector2.zero;
        foreach (var p in poly)
            c += p;
        return poly.Count > 0 ? c / poly.Count : Vector2.zero;
    }

    // ---------------------------------------------------------------- 桥墩

    static void BuildPiers(RoomLayout room, Settings st, Result res)
    {
        res.piers.Clear();
        if (res.path == null)
            return;
        var g = res.grid;
        var path = res.path;
        const float footprint = 0.04f; // 桥墩半宽
        foreach (var bridge in res.bridges)
        {
            float span = bridge.endS - bridge.startS;
            int count = Mathf.Max(1, Mathf.RoundToInt(span / st.pierSpacing));
            float spacing = span / count;
            for (int i = 0; i <= count; i++)
            {
                float s0 = bridge.startS + i * spacing;
                // 在 ±0.2 m 内找一个四角支撑高度一致的位置（不要半边在桌上、半边悬空）
                bool placed = false;
                foreach (float off in new[] { 0f, 0.05f, -0.05f, 0.1f, -0.1f, 0.15f, -0.15f, 0.2f, -0.2f })
                {
                    float s = Mathf.Clamp(s0 + off, 0f, path.Length);
                    var pose = path.PoseAt(s);
                    Vector2 c = RoomLayout.XZ(pose.position);
                    float sup = g.Support(c);
                    bool consistent = true;
                    foreach (var d in new[] { new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, -1) })
                        if (Mathf.Abs(g.Support(c + d * (footprint + 0.05f)) - sup) > 0.01f)
                            consistent = false;
                    float height = pose.position.y - (room.floorY + sup);
                    if (!consistent || height < st.pierMinHeight)
                        continue;
                    res.piers.Add(new Pier { top = pose.position, bottomY = room.floorY + sup, forward = pose.forward });
                    placed = true;
                    break;
                }
                _ = placed;
            }
        }
    }
}
