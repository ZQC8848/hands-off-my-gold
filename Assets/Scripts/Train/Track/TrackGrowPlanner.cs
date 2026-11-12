using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>房间大小检查的结果：这个房间能不能玩，离墙距离取多少，铁轨目标多长。</summary>
public class RoomFit
{
    public enum Tier
    {
        /// <summary>正常。</summary>
        Ok,
        /// <summary>偏小：可以玩，铁轨较短，开局提示一次。</summary>
        Small,
        /// <summary>不能进入游戏。</summary>
        Rejected,
    }

    public enum Reason { None, TooSmall, TooNarrow, TooCluttered, NoRoute }

    public Tier tier;
    public Reason reason;
    /// <summary>地板面积（平方米）。</summary>
    public float floorArea;
    /// <summary>可用面积：离墙至少 wallClearance、不在挡路家具旁边的最大一块连通区域（平方米）。</summary>
    public float usableArea;
    /// <summary>不算家具时的可用面积（用来区分"房间小"和"家具多"）。</summary>
    public float emptyUsableArea;
    /// <summary>房间里离墙最远的点离墙多远（米）。两倍就是最宽处的宽度。</summary>
    public float maxWallDistance;
    /// <summary>选定的离墙距离（米）。</summary>
    public float wallClearance;
    /// <summary>铁轨目标长度（米）。</summary>
    public float targetLength;
    /// <summary>可用区域（和规划栅格一一对应）。</summary>
    public bool[] usable;

    public string Message => reason switch
    {
        Reason.TooSmall => "房间太小，请换一个更大的房间。",
        Reason.TooNarrow => "这个空间太窄，需要一处至少 2 米宽的地方。",
        Reason.TooCluttered => "家具太多，请挪开一些家具，或者重新扫描房间。",
        Reason.NoRoute => "这个房间里铺不出铁轨，请挪开一些家具，或者换一个房间。",
        _ => tier == Tier.Small ? "房间偏小，建议换大一点的空间。" : "",
    };
}

/// <summary>
/// 按房间规划铁轨的第二版：像拼玩具轨道一样，用直轨、弯轨、S 弯、绕环这些片段从起点一节一节往前接。
/// 和 <see cref="TrackPlanner"/>（沿房间内侧取一圈等值线）相比：
///  - 路线可以用上房间中间，可以打 S 弯，可以绕一圈从自己上面跨过去（高架）；
///  - 起点、终点、装金币站不要求在地面，整段站位在同一张桌面上就可以放在桌面上；
///  - 起点和终点不要求离得远；
///  - 仍然要求中心线离墙至少一个距离，这个距离按房间的可用面积浮动（<see cref="Evaluate"/>）。
///
/// 流程：
/// 1. 房间检查：栅格化、算离墙和离家具的距离场，在 [minWallClearance, maxWallClearance] 里取"可用面积够大"的最大离墙距离，
///    定下目标长度；面积不够或太窄就拒绝。
/// 2. 平面路线：随机顺序的深度优先搜索，走不通就回退；换不同的起点走很多轮，每轮走通一条就记下来，最后挑得分最高的。
///    每接一节，逐个采样点检查离墙、离家具、和自己已有的轨道（并排太近不行，接近垂直的交叉可以，交叉次数有上限）。
///    起点门架的直轨、两个装金币站的直轨、终点直轨按目标长度的比例强制插入。
/// 3. 高度：平面路线定了以后求"满足所有下限的最低剖面"。下限来自家具顶面（要从上面过）和交叉（后经过的那层要高出一节车）；
///    坡度不超过 maxSlopeDeg。站位窗口内必须是平的，最高点不能超过 maxDeckHeight，否则换下一个候选。
/// 4. 桥墩：架空段按间距放，避开桌子边缘，也不落在下层轨道上。
/// 结果和 <see cref="TrackPlanner"/> 用同一个 <see cref="TrackPlanner.Result"/>，网格生成、列车、站点都不用区分是哪个规划器出的。
/// </summary>
public static class TrackGrowPlanner
{
    [System.Serializable]
    public struct Settings
    {
        [Header("房间检查")]
        [Tooltip("栅格边长（米）。")]
        public float cell;
        [Tooltip("离墙距离的下限和上限（米）。实际值在这之间按可用面积取。")]
        public float minWallClearance, maxWallClearance;
        [Tooltip("可用面积达到这个值（平方米）就不再缩小离墙距离。")]
        public float comfortableArea;
        [Tooltip("离墙距离取下限时，可用面积仍小于这个值（平方米）就拒绝。")]
        public float minUsableArea;
        [Tooltip("可用面积小于这个值（平方米）时放不下 S 弯和绕环，直接沿可用区域的边绕一圈（TrackPlanner）。")]
        public float growMinArea;
        [Tooltip("房间里离墙最远的点离墙不到这个距离（米）就算太窄，拒绝。")]
        public float minOpenRadius;
        [Tooltip("离墙距离小于这个值（米）算偏小，提示一次。")]
        public float smallTierClearance;
        [Tooltip("中心线离只能绕开的家具的距离（米）。")]
        public float furnitureClearance;

        [Header("长度")]
        public float minLength;
        public float maxLength;
        [Tooltip("目标长度 = lengthBase + lengthPerArea × 可用面积，再夹到 [minLength, maxLength]。")]
        public float lengthBase, lengthPerArea;
        [Tooltip("铺出来的轨道短于这个长度（米）就算铺不出来（放不下起终点门架和两个装金币站）。")]
        public float minPlayableLength;

        [Header("轨道")]
        [Tooltip("车身和枕木的半宽加余量（米）。")]
        public float halfWidth;
        [Tooltip("两段并排的轨道中心线至少隔多远（米）。")]
        public float laneSeparation;
        [Tooltip("枕木底面最高离地多少（米）。轨顶再高 7.5 cm。")]
        public float maxDeckHeight;
        [Tooltip("枕木底面高出家具顶面多少（米）。")]
        public float deckClearance;
        [Tooltip("交叉处上层枕木底面比下层枕木底面高多少（米）：轨顶 + 火车头高度 + 纵梁 + 余量。")]
        public float crossGap;
        [Tooltip("上下两层中心线的水平距离小于这个值（米）就要拉开高度。")]
        public float crossPairDistance;
        public float maxSlopeDeg;
        [Tooltip("高度剖面滑动平均的半窗口（米）。")]
        public float smoothHalfWindow;
        [Tooltip("输出的采样间距（米）。")]
        public float sampleStep;

        [Header("站位")]
        [Tooltip("起点门架前面的轨道长度（米）：整列车停在这一段，可以有弯，但要在同一个面上。")]
        public float startLead;
        [Tooltip("起点门架所在的直轨长度（米）。")]
        public float gateStraight;
        [Tooltip("装金币站直轨长度（米）。")]
        public float stationStraight;
        [Tooltip("终点直轨长度（米）。")]
        public float endStraight;
        public float[] stationFractions;
        [Tooltip("装金币站可以偏离目标比例多少（占目标长度的比例）。")]
        public float stationTolerance;
        [Tooltip("起终点门架立柱离中线的横向距离。")]
        public float gatePostX;
        [Tooltip("装金币站立柱离中线的横向、纵向距离。")]
        public float stationPostX, stationPostY;

        [Header("花样")]
        public int maxSBends;
        [Tooltip("轨道和自己交叉（绕环）的次数上限。")]
        public int maxCrossings;
        public int minSBends, minCrossings;

        [Header("搜索")]
        [Tooltip("一共最多接多少次片段。")]
        public int searchBudget;
        [Tooltip("每一轮（一个起点）最多接多少次片段，用完换一个起点重来。")]
        public int restartBudget;
        [Tooltip("走通这么多条平面路线就停，从里面挑得分最高的。")]
        public int solutionsWanted;
        public int seed;

        [Header("桥墩")]
        public float pierSpacing;
        public float pierMinHeight;

        public static Settings Default => new()
        {
            cell = 0.05f,
            // 2026-11-10 用户定：离墙距离全场 0.45 m，不再随房间大小浮动（上下限相等；想恢复浮动把上限调大即可）
            minWallClearance = 0.45f,
            maxWallClearance = 0.45f,
            comfortableArea = 14f,
            minUsableArea = 4f,
            growMinArea = 9f,
            minOpenRadius = 1.0f,
            smallTierClearance = 0.45f,
            furnitureClearance = 0.45f,
            minLength = 8f,
            maxLength = 24f,
            lengthBase = 0f,
            lengthPerArea = 0.95f,
            minPlayableLength = 6.5f,
            halfWidth = 0.4f,
            laneSeparation = 0.9f,
            maxDeckHeight = 1.6f,    // 家具顶面最高 1.5 米也能架桥过去（用户 2026-11-12，原来 1.12 → 顶面 1.02 米）
            deckClearance = 0.1f,
            crossGap = 0.95f,
            crossPairDistance = 0.65f,
            maxSlopeDeg = 35f,
            smoothHalfWindow = 0.15f,
            sampleStep = 0.025f,
            startLead = 1.9f,
            gateStraight = 1.0f,
            stationStraight = 1.2f,
            endStraight = 1.2f,
            stationFractions = new[] { 0.35f, 0.67f },   // 和 TrackStations 的"路程三等分"对应（那边按发车点到终点门架的路程算）
            stationTolerance = 0.18f,
            gatePostX = 0.62f,
            stationPostX = 0.56f,
            stationPostY = 0.36f,
            maxSBends = 2,
            maxCrossings = 1,
            minSBends = 0,
            minCrossings = 0,
            searchBudget = 30000,
            restartBudget = 800,
            solutionsWanted = 4,
            seed = 1,
            pierSpacing = 0.6f,
            pierMinHeight = 0.05f,
        };
    }

    /// <summary>固定的起点（下一关从上一关的终点接着铺）。</summary>
    public struct StartPose
    {
        public Vector2 position;
        /// <summary>前进方向和 +X 的夹角（弧度，逆时针，XZ 平面里 Z 当作 Y）。</summary>
        public float heading;
    }

    // ---------------------------------------------------------------- 房间检查

    class Field
    {
        public TrackPlanner.Grid g;
        /// <summary>中心线可以经过的格子（离墙、离挡路家具、离太高的桌子都够远，且在最大的连通区域里）。</summary>
        public bool[] route;
        /// <summary>太高、不能从上面过的桌子。</summary>
        public bool[] tall;
        public float[] dTall;
    }

    public static RoomFit Evaluate(RoomLayout room, Settings st) => Evaluate(room, st, out _);

    static RoomFit Evaluate(RoomLayout room, Settings st, out Field field)
    {
        var baseSt = TrackPlanner.Settings.Default;
        baseSt.cell = st.cell;
        var g = TrackPlanner.Rasterize(room, baseSt, new HashSet<int>());
        int n = g.nx * g.ny;
        var fld = new Field { g = g, tall = new bool[n] };
        field = fld;
        for (int k = 0; k < n; k++)
            fld.tall[k] = g.support[k] > 0f && g.support[k] + st.deckClearance > st.maxDeckHeight;
        fld.dTall = TrackPlanner.DistanceTransform(fld.tall, g.nx, g.ny, g.cell);

        var fit = new RoomFit();
        float cellArea = g.cell * g.cell;
        int floorCells = 0;
        for (int k = 0; k < n; k++)
        {
            if (g.dWall[k] > 0f)
                floorCells++;
            fit.maxWallDistance = Mathf.Max(fit.maxWallDistance, g.dWall[k]);
        }
        fit.floorArea = floorCells * cellArea;

        bool[] Usable(float c, bool withFurniture, out float area)
        {
            var mask = new bool[n];
            for (int k = 0; k < n; k++)
                mask[k] = g.dWall[k] >= c && (!withFurniture || (g.dFurn[k] >= st.furnitureClearance && fld.dTall[k] >= st.halfWidth));
            return LargestComponent(mask, g.nx, g.ny, cellArea, out area);
        }

        // 取"可用面积够大"的最大离墙距离
        float chosen = st.minWallClearance;
        bool[] usable = null;
        float area = 0f;
        for (float c = st.maxWallClearance; c >= st.minWallClearance - 1e-4f; c -= 0.05f)
        {
            usable = Usable(c, true, out area);
            chosen = c;
            if (area >= st.comfortableArea)
                break;
        }
        Usable(st.minWallClearance, false, out fit.emptyUsableArea);
        fit.wallClearance = chosen;
        fit.usableArea = area;
        fit.usable = usable;
        fit.targetLength = Mathf.Clamp(st.lengthBase + st.lengthPerArea * area, st.minLength, st.maxLength);
        field.route = usable;

        if (fit.maxWallDistance < st.minOpenRadius)
        {
            fit.tier = RoomFit.Tier.Rejected;
            fit.reason = fit.emptyUsableArea < st.minUsableArea && fit.floorArea < 6f ? RoomFit.Reason.TooSmall : RoomFit.Reason.TooNarrow;
        }
        else if (area < st.minUsableArea)
        {
            fit.tier = RoomFit.Tier.Rejected;
            fit.reason = fit.emptyUsableArea >= st.minUsableArea * 1.5f ? RoomFit.Reason.TooCluttered : RoomFit.Reason.TooSmall;
        }
        else
            // 偏小：离墙距离被压到了下限以下的档，或者可用面积放不下 S 弯和绕环（只能沿边绕一圈）
            fit.tier = chosen >= st.smallTierClearance - 1e-4f && area >= st.growMinArea ? RoomFit.Tier.Ok : RoomFit.Tier.Small;
        return fit;
    }

    static bool[] LargestComponent(bool[] mask, int nx, int ny, float cellArea, out float area)
    {
        int n = nx * ny;
        var label = new int[n];
        int best = 0, bestCount = 0, next = 0;
        var queue = new Queue<int>();
        for (int k0 = 0; k0 < n; k0++)
        {
            if (!mask[k0] || label[k0] != 0)
                continue;
            next++;
            int count = 0;
            label[k0] = next;
            queue.Enqueue(k0);
            while (queue.Count > 0)
            {
                int k = queue.Dequeue();
                count++;
                int i = k % nx, j = k / nx;
                if (i > 0 && mask[k - 1] && label[k - 1] == 0) { label[k - 1] = next; queue.Enqueue(k - 1); }
                if (i < nx - 1 && mask[k + 1] && label[k + 1] == 0) { label[k + 1] = next; queue.Enqueue(k + 1); }
                if (j > 0 && mask[k - nx] && label[k - nx] == 0) { label[k - nx] = next; queue.Enqueue(k - nx); }
                if (j < ny - 1 && mask[k + nx] && label[k + nx] == 0) { label[k + nx] = next; queue.Enqueue(k + nx); }
            }
            if (count > bestCount)
            {
                bestCount = count;
                best = next;
            }
        }
        var r = new bool[n];
        for (int k = 0; k < n; k++)
            r[k] = best != 0 && label[k] == best;
        area = bestCount * cellArea;
        return r;
    }

    // ---------------------------------------------------------------- 片段

    enum PrimKind { Straight, Arc, SBend, Loop, Gate, Station, End }

    struct Seg
    {
        public float kappa, length;
    }

    class Prim
    {
        public PrimKind kind;
        public Seg[] segs;
        public float Length => segs.Sum(s => s.length);
    }

    static Prim Straight(float len, PrimKind kind = PrimKind.Straight) => new() { kind = kind, segs = new[] { new Seg { length = len } } };
    static Prim Arc(float r, float deg, float sign) => new() { kind = PrimKind.Arc, segs = new[] { new Seg { kappa = sign / r, length = r * deg * Mathf.Deg2Rad } } };
    static Prim SBend(float r, float deg, float sign) => new()
    {
        kind = PrimKind.SBend,
        segs = new[]
        {
            new Seg { kappa = sign / r, length = r * deg * Mathf.Deg2Rad },
            new Seg { kappa = -sign / r, length = r * deg * Mathf.Deg2Rad },
        },
    };
    /// <summary>绕环：直行一段，转 270°，再直行，正好从刚才那段直轨上面垂直跨过去。</summary>
    static Prim Loop(float r, float sign, float lead) => new()
    {
        kind = PrimKind.Loop,
        segs = new[]
        {
            new Seg { length = r + lead },
            new Seg { kappa = sign / r, length = r * 270f * Mathf.Deg2Rad },
            new Seg { length = r + lead },
        },
    };

    /// <summary>从 (pos, heading) 沿片段走，按 ds 采样，把采样点和朝向追加到列表里。</summary>
    static void Walk(Prim prim, ref Vector2 pos, ref float heading, float ds, List<Vector2> pts, List<float> hdg)
    {
        foreach (var seg in prim.segs)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(seg.length / ds));
            float step = seg.length / n;
            for (int k = 0; k < n; k++)
            {
                float mid = heading + seg.kappa * step * 0.5f;
                pos += new Vector2(Mathf.Cos(mid), Mathf.Sin(mid)) * step;
                heading += seg.kappa * step;
                pts.Add(pos);
                hdg.Add(heading);
            }
        }
    }

    // ---------------------------------------------------------------- 搜索

    const float SearchStep = 0.05f;
    const float CoarseCell = 0.45f;

    struct SlotRange
    {
        public TrackPlanner.SlotKind kind;
        /// <summary>搜索采样点的序号范围 [a, b]。</summary>
        public int a, b;
        /// <summary>站位的枕木底面高度下限（地面是 0，桌面是桌面高度 + deckClearance）。</summary>
        public float height;
    }

    /// <summary>搜索中的一条路线。原地修改，回退时用 <see cref="Mark"/> 恢复。</summary>
    class State
    {
        public Vector2 start;
        public float startHeading;
        public List<Prim> prims = new();
        public List<Vector2> pts = new();
        public List<float> hdg = new();
        /// <summary>每个采样点的高度下限（按中心线下面的家具和交叉估的，用来提前排除站位旁边放不下坡道的情况）。</summary>
        public List<float> lb = new();
        /// <summary>粗栅格里每格最早的采样点序号（没有是 int.MaxValue）。</summary>
        public int[] oldest;
        public List<int> touched = new();
        public List<SlotRange> slots = new();
        public HashSet<int> tableIds = new();
        public List<int> tableLog = new();
        public float length, elevated;
        public int covered, sBends, crossings, stationsPlaced;
        public bool gatePlaced, terminal;
        /// <summary>最后一个弯的方向（0 表示还没有），和它之后走了多长的直线。</summary>
        public float lastTurn, straightSince;

        public Vector2 Pos => pts.Count > 0 ? pts[^1] : start;
        public float Heading => hdg.Count > 0 ? hdg[^1] : startHeading;
    }

    struct Mark
    {
        public int nPts, nPrims, nSlots, nTouched, nTables, covered, sBends, crossings, stationsPlaced;
        public float length, elevated, lastTurn, straightSince;
        public bool gatePlaced, terminal;
    }

    static Mark Save(State s) => new()
    {
        nPts = s.pts.Count, nPrims = s.prims.Count, nSlots = s.slots.Count, nTouched = s.touched.Count, nTables = s.tableLog.Count,
        covered = s.covered, sBends = s.sBends, crossings = s.crossings, stationsPlaced = s.stationsPlaced,
        length = s.length, elevated = s.elevated, lastTurn = s.lastTurn, straightSince = s.straightSince,
        gatePlaced = s.gatePlaced, terminal = s.terminal,
    };

    static void Restore(State s, Mark m)
    {
        s.pts.RemoveRange(m.nPts, s.pts.Count - m.nPts);
        s.hdg.RemoveRange(m.nPts, s.hdg.Count - m.nPts);
        if (s.lb.Count > m.nPts)
            s.lb.RemoveRange(m.nPts, s.lb.Count - m.nPts);
        for (int k = m.nTouched; k < s.touched.Count; k++)
            s.oldest[s.touched[k]] = int.MaxValue;
        s.touched.RemoveRange(m.nTouched, s.touched.Count - m.nTouched);
        for (int k = m.nTables; k < s.tableLog.Count; k++)
            s.tableIds.Remove(s.tableLog[k]);
        s.tableLog.RemoveRange(m.nTables, s.tableLog.Count - m.nTables);
        s.prims.RemoveRange(m.nPrims, s.prims.Count - m.nPrims);
        s.slots.RemoveRange(m.nSlots, s.slots.Count - m.nSlots);
        s.covered = m.covered;
        s.sBends = m.sBends;
        s.crossings = m.crossings;
        s.stationsPlaced = m.stationsPlaced;
        s.length = m.length;
        s.elevated = m.elevated;
        s.lastTurn = m.lastTurn;
        s.straightSince = m.straightSince;
        s.gatePlaced = m.gatePlaced;
        s.terminal = m.terminal;
    }

    /// <summary>一条走到终点的平面路线。</summary>
    class Solution
    {
        public Vector2 start;
        public float startHeading;
        public List<Prim> prims;
        public float length, score;
        public int sBends, crossings, tables;
    }

    class Context
    {
        public Settings st;
        public Field f;
        public TrackPlanner.Grid g;
        public float target, slope;
        public int cnx, cny;
        public Vector2 corigin;
        public System.Random rng;
        public Prim gatePrim, stationPrim, endPrim;
        public List<(Prim prim, float weight)> general = new(), sBends = new(), loops = new();
        public int extensions;
        public int[] failures = new int[4];
    }

    static float Score(Context c, State s)
    {
        // 上不上桌子不加分也不扣分（2026-11-10 用户定）：只看铺开的范围、花样和长度
        return s.covered
               + 2.5f * Mathf.Min(s.sBends, c.st.maxSBends)
               + 5f * s.crossings
               - 1.5f * Mathf.Abs(s.length - c.target);
    }

    static bool RouteOk(Context c, Vector2 p)
    {
        return c.g.Cell(p, out int i, out int j) && c.f.route[j * c.g.nx + i];
    }

    static int CoarseIndex(Context c, Vector2 p, out int ci, out int cj)
    {
        ci = Mathf.FloorToInt((p.x - c.corigin.x) / CoarseCell);
        cj = Mathf.FloorToInt((p.y - c.corigin.y) / CoarseCell);
        if (ci < 0 || cj < 0 || ci >= c.cnx || cj >= c.cny)
            return -1;
        return cj * c.cnx + ci;
    }

    /// <summary>站位窗口 [a, b] 里，轨道宽度范围内的支撑面是不是同一个高度（全是地板，或者全在同一张桌面上）。</summary>
    static bool UniformSupport(Context c, State s, int a, int b, out float support)
    {
        var g = c.g;
        support = g.Support(s.pts[a]);
        for (int k = a; k <= b; k++)
        {
            Vector2 dir = new(Mathf.Cos(s.hdg[k]), Mathf.Sin(s.hdg[k]));
            Vector2 side = new(-dir.y, dir.x);
            for (float o = -c.st.halfWidth; o <= c.st.halfWidth + 1e-4f; o += g.cell)
                if (Mathf.Abs(g.Support(s.pts[k] + side * o) - support) > 0.01f)
                    return false;
        }
        return true;
    }

    /// <summary>
    /// 门架或装金币站的立柱脚下：不是障碍，脚下是同一个高度，而且不高于站位本身的支撑面
    /// （立柱可以往下接长到地板，不能埋进更高的家具里）。
    /// </summary>
    static bool FeetOk(Context c, Vector2 center, float heading, float postX, float postY, float slotSupport)
    {
        var g = c.g;
        Vector2 f = new(Mathf.Cos(heading), Mathf.Sin(heading));
        Vector2 right = new(f.y, -f.x);
        const float foot = 0.13f;
        foreach (float sx in new[] { -1f, 1f })
        foreach (float sy in postY > 0f ? new[] { -1f, 1f } : new[] { 0f })
        {
            Vector2 p = center + right * (sx * postX) + f * (sy * postY);
            float sup = g.Support(p);
            if (sup > slotSupport + 0.01f)
                return false;
            foreach (var o in new[] { new Vector2(0, 0), new Vector2(foot, foot), new Vector2(-foot, foot), new Vector2(foot, -foot), new Vector2(-foot, -foot) })
            {
                Vector2 q = p + o;
                if (g.Hard(q) || !g.Cell(q, out int i, out int j) || c.f.tall[j * g.nx + i] || Mathf.Abs(g.Support(q) - sup) > 0.01f)
                    return false;
            }
        }
        return true;
    }

    /// <summary>把一个片段接到 s 后面。不合格（出界、撞家具、和已有轨道并排太近、站位放不下）时恢复原状并返回 false。</summary>
    static bool Extend(Context c, State t, Prim prim)
    {
        c.extensions++;
        var mark = Save(t);
        if (ExtendInner(c, t, prim))
            return true;
        Restore(t, mark);
        return false;
    }

    /// <summary>调试用：每种片段（PrimKind）在第几个检查点被否决了多少次，下标是 kind * 16 + 检查点序号。</summary>
    public static readonly int[] DebugRejects = new int[7 * 16];

    static bool Fail(Prim prim, int code)
    {
        DebugRejects[(int)prim.kind * 16 + code]++;
        return false;
    }

    static bool ExtendInner(Context c, State t, Prim prim)
    {
        var st = c.st;
        Vector2 pos = t.Pos;
        float heading = t.Heading;
        int first = t.pts.Count;
        Walk(prim, ref pos, ref heading, SearchStep, t.pts, t.hdg);
        bool isSlot = prim.kind is PrimKind.Gate or PrimKind.Station or PrimKind.End;
        int excl = Mathf.CeilToInt(1.6f / SearchStep);
        // 交叉的两层沿轨道至少隔这么远，上层才来得及爬上去，又不把下层带高
        int crossMinGap = Mathf.CeilToInt((st.crossGap / c.slope + 0.8f) / SearchStep);
        bool inContact = false;
        float sinMin = Mathf.Sin(50f * Mathf.Deg2Rad);
        float lane2 = st.laneSeparation * st.laneSeparation;
        float cross2 = (st.crossPairDistance + 0.1f) * (st.crossPairDistance + 0.1f);

        for (int i = first; i < t.pts.Count; i++)
        {
            Vector2 p = t.pts[i];
            if (!RouteOk(c, p))
                return Fail(prim, 1);
            // 轨道宽度范围内最高的家具顶面（中线和两侧各取一点）
            Vector2 side = new Vector2(-Mathf.Sin(t.hdg[i]), Mathf.Cos(t.hdg[i])) * st.halfWidth;
            float sup = Mathf.Max(c.g.Support(p), Mathf.Max(c.g.Support(p + side), c.g.Support(p - side)));
            float lb = sup > 0f ? sup + st.deckClearance : 0f;

            // 和更早的轨道
            int ck = CoarseIndex(c, p, out int ci, out int cj);
            if (ck < 0)
                return Fail(prim, 2);
            bool near = false;
            for (int dj = -2; dj <= 2 && !near; dj++)
            for (int di = -2; di <= 2; di++)
            {
                int x = ci + di, y = cj + dj;
                if (x < 0 || y < 0 || x >= c.cnx || y >= c.cny)
                    continue;
                if (t.oldest[y * c.cnx + x] <= i - excl)
                {
                    near = true;
                    break;
                }
            }
            bool contact = false;
            if (near)
            {
                for (int j = 0; j <= i - excl; j++)
                {
                    float d2 = (t.pts[j] - p).sqrMagnitude;
                    if (d2 >= lane2)
                        continue;
                    // 并排太近不行；接近垂直的交叉可以
                    if (Mathf.Abs(Mathf.Sin(t.hdg[i] - t.hdg[j])) < sinMin)
                        return Fail(prim, 3);
                    // 还没近到上下重叠：只是从旁边斜着经过，不用拉开高度
                    if (d2 >= cross2)
                        continue;
                    if (isSlot || sup > 0f || t.lb[j] > 0f || i - j < crossMinGap)
                        return Fail(prim, 4);
                    foreach (var sl in t.slots)
                        if (j >= sl.a - 6 && j <= sl.b + 6)
                            return Fail(prim, 5);
                    // 下层在交叉处必须贴着地面：前后的坡道（上桌子的、别的交叉的）不能伸到这里
                    if (!contact)
                        for (int k = Mathf.Max(0, j - 60); k <= j + 60 && k < t.lb.Count; k++)
                            if (t.lb[k] > 0f && Mathf.Abs(k - j) * SearchStep < t.lb[k] / c.slope + 0.6f)
                                return Fail(prim, 13);
                    contact = true;
                }
            }
            if (contact)
            {
                lb = st.crossGap;
                if (!inContact)
                {
                    t.crossings++;
                    if (t.crossings > st.maxCrossings)
                        return Fail(prim, 6);
                }
            }
            inContact = contact;

            // 已有的站位后面要留得下坡道
            if (!isSlot)
                foreach (var sl in t.slots)
                {
                    float need = Mathf.Abs(lb - sl.height);
                    if (need > 0.01f && (i - sl.b) * SearchStep < need / c.slope + 0.8f)
                        return Fail(prim, 7);
                }
            t.lb.Add(lb);

            if (t.oldest[ck] == int.MaxValue)
            {
                t.oldest[ck] = i;
                t.touched.Add(ck);
                t.covered++;
            }
            if (sup > 0f)
            {
                t.elevated += SearchStep;
                int owner = c.g.Owner(p);
                if (owner >= 0 && t.tableIds.Add(owner))
                    t.tableLog.Add(owner);
            }
        }

        int last = t.pts.Count - 1;
        if (isSlot)
        {
            // 起点门架：从轨道起点到门架这一整段都要在同一个面上（整列车停在这里）
            int from = prim.kind == PrimKind.Gate ? 0 : first;
            if (!UniformSupport(c, t, from, last, out float support))
                return Fail(prim, 8);
            float height = support > 0f ? support + st.deckClearance : 0f;
            // 站位前面也要留得下坡道
            for (int k = from - 1; k >= 0 && (from - k) * SearchStep < 3.5f; k--)
            {
                float need = Mathf.Abs(t.lb[k] - height);
                if (need > 0.01f && (from - k) * SearchStep < need / c.slope + 0.8f)
                    return Fail(prim, 9);
            }
            int mid = (first + last) / 2;
            if (prim.kind == PrimKind.Station)
            {
                if (!FeetOk(c, t.pts[mid], t.hdg[mid], st.stationPostX, st.stationPostY, support))
                    return Fail(prim, 10);
                t.stationsPlaced++;
            }
            else
            {
                if (!FeetOk(c, t.pts[mid], t.hdg[mid], st.gatePostX, 0f, support))
                    return Fail(prim, 11);
                if (prim.kind == PrimKind.Gate)
                    t.gatePlaced = true;
            }
            t.slots.Add(new SlotRange
            {
                kind = prim.kind == PrimKind.Gate ? TrackPlanner.SlotKind.StartGate : prim.kind == PrimKind.Station ? TrackPlanner.SlotKind.CoinStation : TrackPlanner.SlotKind.FinishGate,
                a = from,
                b = last,
                height = height,
            });
        }

        // 连续反向的弯也算 S 弯
        if (prim.kind == PrimKind.Arc || prim.kind == PrimKind.SBend || prim.kind == PrimKind.Loop)
        {
            float firstSign = 0f, lastSign = 0f;
            foreach (var seg in prim.segs)
                if (seg.kappa != 0f)
                {
                    if (firstSign == 0f)
                        firstSign = Mathf.Sign(seg.kappa);
                    lastSign = Mathf.Sign(seg.kappa);
                }
            bool reversal = t.lastTurn != 0f && firstSign != t.lastTurn && t.straightSince < 0.9f;
            if (prim.kind == PrimKind.SBend || reversal)
            {
                t.sBends++;
                if (t.sBends > st.maxSBends)
                    return Fail(prim, 12);
            }
            t.lastTurn = lastSign;
            t.straightSince = 0f;
        }
        else
            t.straightSince += prim.Length;

        t.prims.Add(prim);
        t.length += prim.Length;
        t.terminal = prim.kind == PrimKind.End;
        return true;
    }

    /// <summary>
    /// 从当前位置朝 heading + angle 方向看，前面有多长的空地（米，最多 1.8）：出了可用区域，或者离自己更早的轨道不到一个车道，就算到头。
    /// 搜索时用它给片段排优先级：往空的方向走，少把自己围死。
    /// </summary>
    static float Probe(Context c, State s, float angle)
    {
        float a = s.Heading + angle;
        Vector2 dir = new(Mathf.Cos(a), Mathf.Sin(a));
        Vector2 pos = s.Pos;
        int limit = s.pts.Count - Mathf.CeilToInt(1.6f / SearchStep);
        float lane2 = c.st.laneSeparation * c.st.laneSeparation;
        float free = 0f;
        for (float d = 0.45f; d <= 1.81f; d += 0.45f)
        {
            Vector2 p = pos + dir * d;
            if (!RouteOk(c, p))
                break;
            int ck = CoarseIndex(c, p, out int ci, out int cj);
            if (ck < 0)
                break;
            bool blocked = false;
            for (int dj = -2; dj <= 2 && !blocked; dj++)
            for (int di = -2; di <= 2 && !blocked; di++)
            {
                int x = ci + di, y = cj + dj;
                if (x < 0 || y < 0 || x >= c.cnx || y >= c.cny || s.oldest[y * c.cnx + x] > limit)
                    continue;
                for (int j = 0; j <= limit; j += 2)
                    if ((s.pts[j] - p).sqrMagnitude < lane2)
                    {
                        blocked = true;
                        break;
                    }
            }
            if (blocked)
                break;
            free = d;
        }
        return free;
    }

    static float TurnSign(Prim prim)
    {
        foreach (var seg in prim.segs)
            if (seg.kappa != 0f)
                return Mathf.Sign(seg.kappa);
        return 0f;
    }

    enum DfsResult { DeadEnd, Found, OutOfBudget }

    /// <summary>随机顺序的深度优先搜索：走不通就回退。找到一条走到终点的路线就停（这一轮），记进 solutions。</summary>
    static DfsResult Dfs(Context c, State s, ref int budget, List<Solution> solutions)
    {
        var st = c.st;
        float L = c.target;
        int nStations = st.stationFractions.Length;
        var options = new List<(Prim prim, float key)>();
        float Key(float weight) => -Mathf.Log(Mathf.Max(1e-6f, (float)c.rng.NextDouble())) / weight;
        // 前方、左前、右前各有多少空地；往空的方向走的片段优先
        float ahead = Probe(c, s, 0f), left = Probe(c, s, 1.05f), right = Probe(c, s, -1.05f);
        float Bias(Prim prim)
        {
            float sign = prim.kind == PrimKind.SBend ? 0f : TurnSign(prim);
            float free = sign > 0f ? left : sign < 0f ? right : ahead;
            return 0.2f + 2.5f * free / 1.8f;
        }
        bool wantLoop = s.crossings < st.minCrossings;

        if (!s.gatePlaced)
        {
            // 起点：先随便走一小段（整列车停在这里），够长了就放起点门架的直轨
            if (s.length >= st.startLead - 1e-3f)
                options.Add((c.gatePrim, 0f));
            else
                foreach (var (prim, w) in c.general)
                    if (s.length + prim.Length <= st.startLead + 0.6f)
                        options.Add((prim, Key(w)));
        }
        else
        {
            if (s.stationsPlaced >= nStations)
            {
                float total = s.length + st.endStraight;
                if (total > L * 1.15f)
                    return DfsResult.DeadEnd;
                if (total >= L * 0.9f)
                    options.Add((c.endPrim, total >= L ? -1f : Key(1f + 6f * (total - 0.9f * L) / (0.1f * L))));
            }
            else
            {
                float center = s.length + st.stationStraight * 0.5f;
                float want = st.stationFractions[s.stationsPlaced] * L;
                if (center > want + st.stationTolerance * L)
                    return DfsResult.DeadEnd;
                if (center >= want - st.stationTolerance * L)
                    // 还欠着绕环时，装金币站越早放越好，给绕环和它后面的下坡留出长度
                    options.Add((c.stationPrim, wantLoop || center + 0.5f > want + st.stationTolerance * L ? -1f : Key(4f)));
            }
            foreach (var (prim, w) in c.general)
                options.Add((prim, Key(w * Bias(prim))));
            if (s.sBends < st.maxSBends)
                foreach (var (prim, w) in c.sBends)
                    options.Add((prim, Key(w * Bias(prim))));
            if (s.crossings < st.maxCrossings && s.length + 9f < L)
                foreach (var (prim, w) in c.loops)
                    options.Add((prim, wantLoop && s.stationsPlaced >= 1 ? -0.5f + 0.1f * (float)c.rng.NextDouble() : Key(w * Bias(prim))));
        }
        options.Sort((a, b) => a.key.CompareTo(b.key));

        foreach (var (prim, _) in options)
        {
            if (budget <= 0)
                return DfsResult.OutOfBudget;
            budget--;
            var mark = Save(s);
            if (!Extend(c, s, prim))
                continue;
            if (s.terminal)
            {
                bool ok = s.sBends >= st.minSBends && s.crossings >= st.minCrossings;
                if (ok)
                    solutions.Add(new Solution
                    {
                        start = s.start,
                        startHeading = s.startHeading,
                        prims = new List<Prim>(s.prims),
                        length = s.length,
                        score = Score(c, s) + (float)c.rng.NextDouble(),
                        sBends = s.sBends,
                        crossings = s.crossings,
                        tables = s.tableIds.Count,
                    });
                Restore(s, mark);
                if (ok)
                    return DfsResult.Found;
                continue;
            }
            var r = Dfs(c, s, ref budget, solutions);
            Restore(s, mark);
            if (r != DfsResult.DeadEnd)
                return r;
        }
        return DfsResult.DeadEnd;
    }

    // ---------------------------------------------------------------- 入口

    public static TrackPlanner.Result Plan(RoomLayout room, Settings st, Vector2? startHint = null, StartPose? fixedStart = null)
    {
        var res = new TrackPlanner.Result();
        var fit = Evaluate(room, st, out var field);
        res.fit = fit;
        res.grid = field.g;
        res.log.Add($"房间：地板 {fit.floorArea:F1} m²，可用 {fit.usableArea:F1} m²（不算家具 {fit.emptyUsableArea:F1} m²），最宽处 {fit.maxWallDistance * 2f:F1} m，" +
                    $"离墙 {fit.wallClearance:F2} m，目标长度 {fit.targetLength:F1} m，{fit.tier}{(fit.reason != RoomFit.Reason.None ? " / " + fit.reason : "")}");
        if (fit.tier == RoomFit.Tier.Rejected)
            return res;

        // 够大的房间：片段搜索。找不到就先去掉"至少几个 S 弯、几个绕环"的要求，再把目标长度放低
        if (fit.usableArea >= st.growMinArea)
        {
            bool hasMinimums = st.minCrossings > 0 || st.minSBends > 0;
            var relaxed = st;
            relaxed.minCrossings = 0;
            relaxed.minSBends = 0;
            var tries = new List<(Settings st, float scale)> { (st, 1f) };
            if (hasMinimums)
                tries.Add((relaxed, 1f));
            tries.Add((relaxed, 0.85f));
            tries.Add((relaxed, 0.7f));
            // 再短两档：偶尔前面三档都走不通（实测约十二分之一），退到沿边绕圈的走法就摆不出装金币站
            tries.Add((relaxed, 0.55f));
            tries.Add((relaxed, 0.42f));
            for (int attempt = 0; attempt < tries.Count; attempt++)
            {
                float target = Mathf.Max(st.minLength, fit.targetLength * tries[attempt].scale);
                if (TryPlan(room, tries[attempt].st, field, target, st.seed + attempt * 7919, startHint, fixedStart, res))
                {
                    res.ok = true;
                    BuildPiers(room, st, res);
                    res.log.Add($"轨道长 {res.path.Length:F1} m（目标 {target:F1} m），交叉 {res.crossings.Count} 处，桥 {res.bridges.Count} 座，桥墩 {res.piers.Count} 根，" +
                                $"站位 [{string.Join(", ", res.slots.Select(s => $"{s.kind}@{s.s:F1}{(s.support > 0f ? "(桌面)" : "")}"))}]");
                    return res;
                }
            }
        }

        // 小房间（或者片段搜索没找到）：沿可用区域的边绕一圈，起点和终点挨着。这是小空间里最长的走法
        if (!fixedStart.HasValue)
        {
            var old = TrackPlanner.Settings.Default;
            old.cell = st.cell;
            old.wallClearance = fit.wallClearance;
            old.furnitureClearance = Mathf.Max(st.furnitureClearance, 0.6f);
            old.endpoints = TrackPlanner.Endpoints.Loop;
            old.maxSlopeDeg = st.maxSlopeDeg;
            old.sampleStep = st.sampleStep;
            var ring = TrackPlanner.Plan(room, old, startHint);
            if (ring.path != null && ring.path.Length >= st.minPlayableLength)
            {
                ring.fit = fit;
                ring.log.InsertRange(0, res.log);
                ring.log.Add("用的是沿边绕一圈的走法");
                return ring;
            }
            res.log.AddRange(ring.log);
            res.log.Add(ring.path != null ? $"沿边绕一圈只有 {ring.path.Length:F1} m，不到 {st.minPlayableLength} m" : "沿边绕一圈也铺不出来");
        }
        fit.tier = RoomFit.Tier.Rejected;
        fit.reason = RoomFit.Reason.NoRoute;
        return res;
    }

    static bool TryPlan(RoomLayout room, Settings st, Field field, float target, int seed, Vector2? startHint, StartPose? fixedStart, TrackPlanner.Result res)
    {
        var g = field.g;
        var c = new Context
        {
            st = st,
            f = field,
            g = g,
            target = target,
            slope = Mathf.Tan(st.maxSlopeDeg * Mathf.Deg2Rad),
            rng = new System.Random(seed),
            corigin = g.origin - Vector2.one * g.cell,
            gatePrim = Straight(st.gateStraight, PrimKind.Gate),
            stationPrim = Straight(st.stationStraight, PrimKind.Station),
            endPrim = Straight(st.endStraight, PrimKind.End),
        };
        c.cnx = Mathf.CeilToInt(g.nx * g.cell / CoarseCell) + 2;
        c.cny = Mathf.CeilToInt(g.ny * g.cell / CoarseCell) + 2;
        c.general.Add((Straight(0.5f), 1f));
        c.general.Add((Straight(1.0f), 1.2f));
        foreach (float r in new[] { 0.5f, 0.8f })
        foreach (float sign in new[] { -1f, 1f })
        {
            c.general.Add((Arc(r, 45f, sign), 1f));
            c.general.Add((Arc(r, 90f, sign), 1.2f));
        }
        foreach (float sign in new[] { -1f, 1f })
        {
            c.sBends.Add((SBend(0.6f, 40f, sign), 1.2f));
            // 半径 0.65 m：转完 270° 才进入下层的上方，前面有 3 m 多的路爬到 crossGap
            c.loops.Add((Loop(0.65f, sign, 0.7f), 0.8f));
        }

        // 起点候选：所有可用格子
        var starts = new List<Vector2>();
        if (!fixedStart.HasValue)
        {
            Vector2 hint = startHint ?? TrackPlanner.Centroid(room.floor);
            int stride = Mathf.Max(1, Mathf.RoundToInt(0.3f / g.cell));
            for (int j = 0; j < g.ny; j += stride)
            for (int i = 0; i < g.nx; i += stride)
                if (field.route[j * g.nx + i])
                    starts.Add(g.Center(i, j));
            starts.Sort((a, b) => (a - hint).sqrMagnitude.CompareTo((b - hint).sqrMagnitude));
            if (starts.Count == 0)
                return false;
        }

        float wallAngle = 0f, longest = 0f;
        foreach (var (wa, wb) in room.walls)
            if ((wb - wa).sqrMagnitude > longest)
            {
                longest = (wb - wa).sqrMagnitude;
                wallAngle = Mathf.Atan2(wb.y - wa.y, wb.x - wa.x);
            }
        var empty = new int[c.cnx * c.cny];
        for (int k = 0; k < empty.Length; k++)
            empty[k] = int.MaxValue;
        var solutions = new List<Solution>();
        int totalBudget = st.searchBudget;
        int restarts = 0;
        while (totalBudget > 0 && solutions.Count < st.solutionsWanted && restarts < 400)
        {
            restarts++;
            var s = new State { oldest = (int[])empty.Clone() };
            if (fixedStart.HasValue)
            {
                s.start = fixedStart.Value.position;
                s.startHeading = fixedStart.Value.heading;
            }
            else
            {
                // 起点在整个可用区域里随机挑，不偏向玩家附近（否则路线总挤在玩家周围）
                s.start = starts[c.rng.Next(starts.Count)];
                // 朝向取最长那面墙的方向，每 45° 一个：贴着墙走的路线才排得紧
                s.startHeading = wallAngle + c.rng.Next(8) * Mathf.PI / 4f;
            }
            int budget = Mathf.Min(totalBudget, st.restartBudget);
            int before = budget;
            Dfs(c, s, ref budget, solutions);
            totalBudget -= before - budget;
        }
        res.log.Add($"目标 {target:F1} m：{restarts} 轮，接片段 {c.extensions} 次，走通 {solutions.Count} 条");
        if (solutions.Count == 0)
            return false;

        // 候选按得分从高到低逐个求高度，第一个通过的就是结果
        int tried = 0;
        foreach (var s in solutions.OrderByDescending(s => s.score))
        {
            tried++;
            if (Finalize(room, c, s, res))
            {
                res.log.Add($"第 {tried} 条通过；S 弯 {s.sBends}，交叉 {s.crossings}，经过桌子 {s.tables} 张");
                return true;
            }
        }
        res.log.Add($"{solutions.Count} 条都没通过高度检查：解不出 {c.failures[0]}，太高 {c.failures[1]}，站位不平 {c.failures[2]}");
        return false;
    }

    // ---------------------------------------------------------------- 高度

    static bool Finalize(RoomLayout room, Context c, Solution s, TrackPlanner.Result res)
    {
        var st = c.st;
        var g = c.g;
        float ds = st.sampleStep;

        // 按输出间距重新采样；记下每个站位的弧长范围
        var pts = new List<Vector2> { s.start };
        var hdg = new List<float> { s.startHeading };
        var slotS = new List<(TrackPlanner.SlotKind kind, float a, float b)>();
        {
            Vector2 pos = s.start;
            float heading = s.startHeading, len = 0f;
            foreach (var prim in s.prims)
            {
                Walk(prim, ref pos, ref heading, ds, pts, hdg);
                float l = prim.Length;
                if (prim.kind == PrimKind.Gate)
                    slotS.Add((TrackPlanner.SlotKind.StartGate, 0f, len + l));
                else if (prim.kind == PrimKind.Station)
                    slotS.Add((TrackPlanner.SlotKind.CoinStation, len, len + l));
                else if (prim.kind == PrimKind.End)
                    slotS.Add((TrackPlanner.SlotKind.FinishGate, len, len + l));
                len += l;
            }
        }
        int n = pts.Count;
        var cum = new float[n];
        for (int k = 1; k < n; k++)
            cum[k] = cum[k - 1] + Vector2.Distance(pts[k - 1], pts[k]);

        // 轨道宽度范围内最高的家具顶面
        var req = new float[n];
        var owners = new List<HashSet<int>>(n);
        for (int k = 0; k < n; k++)
        {
            Vector2 dir = new(Mathf.Cos(hdg[k]), Mathf.Sin(hdg[k]));
            Vector2 side = new(-dir.y, dir.x);
            float sup = 0f;
            var set = new HashSet<int>();
            for (float o = -st.halfWidth; o <= st.halfWidth + 1e-4f; o += g.cell)
            {
                Vector2 x = pts[k] + side * o;
                sup = Mathf.Max(sup, g.Support(x));
                int ow = g.Owner(x);
                if (ow >= 0)
                    set.Add(ow);
            }
            req[k] = sup > 0f ? sup + st.deckClearance : 0f;
            owners.Add(set);
        }

        // 上下两层：水平距离小于 crossPairDistance、沿轨道相隔 1.6 m 以上的点对
        var pairs = new List<(int hi, int lo)>();
        int exclN = Mathf.CeilToInt(1.6f / ds);
        float pair2 = st.crossPairDistance * st.crossPairDistance;
        for (int i = exclN; i < n; i++)
        for (int j = 0; j <= i - exclN; j++)
            if ((pts[i] - pts[j]).sqrMagnitude < pair2)
                pairs.Add((i, j));

        int halfWin = Mathf.Max(1, Mathf.RoundToInt(st.smoothHalfWindow / ds));
        var lb = (float[])req.Clone();
        float[] h = null;
        bool solved = false;
        for (int iter = 0; iter < 10; iter++)
        {
            h = TrackPlanner.Dilate(lb, halfWin);
            TrackPlanner.LimitSlope(h, c.slope * ds);
            h = TrackPlanner.Smooth(h, halfWin);
            bool violated = false;
            foreach (var (hi, lo) in pairs)
            {
                float need = h[lo] + st.crossGap;
                if (h[hi] < need - 0.004f)
                {
                    lb[hi] = Mathf.Max(lb[hi], need);
                    violated = true;
                }
            }
            if (!violated)
            {
                solved = true;
                break;
            }
        }
        if (!solved)
        {
            c.failures[0]++;
            return false;
        }
        for (int k = 0; k < n; k++)
        {
            if (h[k] < 0.002f)
                h[k] = 0f;
            if (h[k] > st.maxDeckHeight + 0.005f)
            {
                c.failures[1]++;
                return false;
            }
        }

        // 站位窗口内必须是平的
        var slots = new List<TrackPlanner.Slot>();
        foreach (var (kind, a, b) in slotS)
        {
            float wa, wb, center;
            if (kind == TrackPlanner.SlotKind.CoinStation)
            {
                center = (a + b) * 0.5f;
                wa = center - 0.6f;
                wb = center + 0.6f;
            }
            else if (kind == TrackPlanner.SlotKind.StartGate)
            {
                center = b - st.gateStraight * 0.5f;
                wa = a;
                wb = b - 0.05f;
            }
            else
            {
                center = (a + b) * 0.5f;
                wa = a + 0.1f;
                wb = b;
            }
            float lo = float.MaxValue, hi = float.MinValue;
            for (int k = 0; k < n; k++)
                if (cum[k] >= wa && cum[k] <= wb)
                {
                    lo = Mathf.Min(lo, h[k]);
                    hi = Mathf.Max(hi, h[k]);
                }
            if (hi - lo > 0.01f)
            {
                c.failures[2]++;
                return false;
            }
            slots.Add(new TrackPlanner.Slot { kind = kind, s = center, support = lo > 0f ? lo - st.deckClearance : 0f });
        }

        // 结果
        res.slots = slots;
        res.crossings.Clear();
        int prevHi = -100;
        foreach (var (hi, _) in pairs.OrderBy(p => p.hi))
        {
            if (hi - prevHi > exclN)
                res.crossings.Add(cum[hi]);
            prevHi = hi;
        }
        res.bridges.Clear();
        for (int k = 0; k < n; k++)
        {
            if (h[k] <= 0f)
                continue;
            int e = k;
            var boxes = new HashSet<int>();
            float maxH = 0f;
            while (e < n && h[e] > 0f)
            {
                maxH = Mathf.Max(maxH, h[e]);
                boxes.UnionWith(owners[e]);
                e++;
            }
            res.bridges.Add(new TrackPlanner.Bridge { startS = cum[k], endS = cum[Mathf.Min(e, n - 1)], maxHeight = maxH, boxes = boxes.ToList() });
            k = e;
        }
        var pts3 = new List<Vector3>(n);
        for (int k = 0; k < n; k++)
            pts3.Add(new Vector3(pts[k].x, room.floorY + h[k], pts[k].y));
        res.path = new TrackPath(pts3);
        res.heights = h.ToList();
        return true;
    }

    // ---------------------------------------------------------------- 桥墩

    static void BuildPiers(RoomLayout room, Settings st, TrackPlanner.Result res)
    {
        res.piers.Clear();
        var g = res.grid;
        var path = res.path;
        var pts = path.Points;
        const float footprint = 0.04f;
        float clear2 = (st.halfWidth + 0.2f) * (st.halfWidth + 0.2f);
        foreach (var bridge in res.bridges)
        {
            float span = bridge.endS - bridge.startS;
            int count = Mathf.Max(1, Mathf.RoundToInt(span / st.pierSpacing));
            float spacing = span / count;
            for (int i = 0; i <= count; i++)
            {
                float s0 = bridge.startS + i * spacing;
                foreach (float off in new[] { 0f, 0.05f, -0.05f, 0.1f, -0.1f, 0.15f, -0.15f, 0.2f, -0.2f })
                {
                    float s = Mathf.Clamp(s0 + off, 0f, path.Length);
                    var pose = path.PoseAt(s);
                    Vector2 c2 = RoomLayout.XZ(pose.position);
                    float sup = g.Support(c2);
                    bool consistent = true;
                    foreach (var d in new[] { new Vector2(1, 1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(-1, -1) })
                        if (Mathf.Abs(g.Support(c2 + d * (footprint + 0.05f)) - sup) > 0.01f)
                            consistent = false;
                    float height = pose.position.y - (room.floorY + sup);
                    if (!consistent || height < st.pierMinHeight)
                        continue;
                    // 不落在下层轨道上：附近有沿轨道相隔很远、又比这里低的轨道，就不放
                    bool onLowerTrack = false;
                    for (int k = 0; k < pts.Count; k += 2)
                    {
                        if (Mathf.Abs(path.CumulativeAt(k) - s) < 1.6f)
                            continue;
                        if ((RoomLayout.XZ(pts[k]) - c2).sqrMagnitude < clear2 && pts[k].y < pose.position.y - 0.2f)
                        {
                            onLowerTrack = true;
                            break;
                        }
                    }
                    if (onLowerTrack)
                        break; // 这一根不放，交叉处由纵梁跨过去
                    res.piers.Add(new TrackPlanner.Pier { top = pose.position, bottomY = room.floorY + sup, forward = pose.forward });
                    break;
                }
            }
        }
    }
}
