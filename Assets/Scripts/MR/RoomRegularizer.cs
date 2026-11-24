using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// 把 PICO 房间扫描整理成一个闭合、端正的柱体：墙首尾相接围成一圈，全部竖直、一样高，地板和天花板水平，
/// 天花板和地板用的是同一圈轮廓。长方形的房间得到长方体，L 形的房间得到 L 形柱体，别的形状也一样。
///
/// 为什么要整理（2026-11-12，同一个房间 11-06 和 11-12 两次扫描对比）：
///  - 扫描里有两种墙：VirtualWall（系统沿地板轮廓生成，首尾相接，端点间隙是 0，都是"地板到天花板"那么高）
///    和 Wall（系统识别出的真实墙面，位置和尺寸自成一套）。以前两者重复时留 Wall、丢 VirtualWall，
///    留下的那面 Wall 两端比邻居偏了 6 厘米（墙角漏出透视），高 3.16 米（别的墙 2.67 米，戳出天花板）。
///  - 头显每次启动把存好的房间放回当前空间时有误差：同一份房间数据 11-06 歪 0.07°，11-12 歪 1.42°，
///    地板两头差出 20 厘米。真实的地板是平的，所以这里把房间扶正。
///
/// 做法：
///  1. 轮廓：把 VirtualWall 首尾相接串成一圈；串不成（扫描不完整）就把 Wall 也加进来试；还不成就用地板多边形；
///     都没有就原样返回（<see cref="RoomWalls.Classify"/> 照旧处理）。
///  2. 地板高度：这一圈墙下沿中点的高度按墙长加权平均（房间歪的时候两头的误差均摊；不能取最低的，那会整体偏低）。
///  3. 墙高：这一圈墙高度的中位数（每次扫描各自的数据，不是固定值）。天花板 = 地板 + 墙高。
///  4. 重新生成墙（每条边一面，竖直）、地板和天花板（同一圈轮廓，水平）。原来的 Wall、VirtualWall、Floor、Ceiling 锚点都换掉，
///     不在这一圈上的墙（比如伸进房间里的一小段隔断）丢掉。家具等别的锚点不动。
/// </summary>
public static class RoomRegularizer
{
    /// <summary>两面墙的端点离得比这近就算接上了（米，水平距离）。</summary>
    public const float JoinTolerance = 0.15f;

    class Wall
    {
        public RoomWalls.AnchorData anchor;
        public Vector3 a, b;        // 墙面矩形在自己 x 轴负端、正端的中点（Room 根节点坐标）
        public float bottomY, height, length;
        public int nodeA, nodeB;
    }

    public static RoomWalls.RoomSnapshot Apply(RoomWalls.RoomSnapshot raw, out string report)
    {
        report = "没有可用的墙，房间保持原样";
        if (raw == null || raw.anchors == null)
            return raw;
        var virtualWalls = new List<Wall>();
        var realWalls = new List<Wall>();
        RoomWalls.AnchorData floor = null, ceiling = null;
        foreach (var an in raw.anchors)
        {
            if ((an.label == "Wall" || an.label == "VirtualWall") && an.hasBox2D && an.box2DExtent.x > 0.01f)
            {
                Vector3 c = an.position + an.rotation * new Vector3(an.box2DOffset.x, an.box2DOffset.y, 0f);
                Vector3 half = an.rotation * new Vector3(an.box2DExtent.x * 0.5f, 0f, 0f);
                Vector3 up = an.rotation * Vector3.up;
                var w = new Wall
                {
                    anchor = an, a = c - half, b = c + half,
                    bottomY = (c - up * (an.box2DExtent.y * 0.5f)).y,
                    height = an.box2DExtent.y, length = an.box2DExtent.x,
                };
                (an.label == "Wall" ? realWalls : virtualWalls).Add(w);
            }
            else if (an.label == "Floor" && an.polygon != null && an.polygon.Length >= 3 && floor == null)
                floor = an;
            else if (an.label == "Ceiling" && an.polygon != null && an.polygon.Length >= 3 && ceiling == null)
                ceiling = an;
        }

        // 1. 轮廓
        List<Vector2> outline = null;
        List<(Wall wall, bool forward)> edges = null;
        string source = null;
        if (TryLoop(virtualWalls, out outline, out edges))
            source = "虚拟墙";
        else if (TryLoop(virtualWalls.Concat(realWalls).ToList(), out outline, out edges))
            source = "虚拟墙和真实墙";
        float floorY, height;
        if (source != null)
        {
            float total = edges.Sum(e => e.wall.length);
            floorY = edges.Sum(e => e.wall.bottomY * e.wall.length) / total;
            var hs = edges.Select(e => e.wall.height).OrderBy(h => h).ToList();
            height = hs[hs.Count / 2];
        }
        else if (floor != null)
        {
            source = "地板多边形";
            outline = floor.polygon.Select(v => XZ(floor.position + floor.rotation * new Vector3(v.x, v.y, 0f))).ToList();
            floorY = floor.polygon.Average(v => (floor.position + floor.rotation * new Vector3(v.x, v.y, 0f)).y);
            var all = virtualWalls.Concat(realWalls).Select(w => w.height).OrderBy(h => h).ToList();
            height = ceiling != null ? ceiling.polygon.Average(v => (ceiling.position + ceiling.rotation * new Vector3(v.x, v.y, 0f)).y) - floorY
                   : all.Count > 0 ? all[all.Count / 2] : 2.6f;
        }
        else
        {
            report = $"墙串不成一圈（虚拟墙 {virtualWalls.Count} 面，真实墙 {realWalls.Count} 面），也没有地板多边形，房间保持原样";
            return raw;
        }
        if (outline.Count < 3 || height < 0.5f)
        {
            report = $"轮廓只有 {outline.Count} 个点、墙高 {height:F2} m，数据不对，房间保持原样";
            return raw;
        }

        // 2. 重新生成
        var result = new RoomWalls.RoomSnapshot { capturedAt = raw.capturedAt };
        foreach (var an in raw.anchors)
            if (an.label != "Wall" && an.label != "VirtualWall" && an.label != "Floor" && an.label != "Ceiling")
                result.anchors.Add(an);
        // 玩家手动改过的房间（RoomEditor）：轮廓换成改过的，家具改写、删除、新增
        RoomEdits.Apply(outline, result.anchors, floorY, ref height);
        int n = outline.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 p = outline[i], q = outline[(i + 1) % n];
            // 沿用原来那面墙自己的方向（x 轴从哪头到哪头）和标识（墙上的裂纹图案按标识定，每次启动一样）
            bool forward = edges == null || edges[i].forward;
            Vector2 from = forward ? p : q, to = forward ? q : p;
            Vector3 x = new Vector3(to.x - from.x, 0f, to.y - from.y);
            float len = x.magnitude;
            if (len < 0.02f)
                continue;
            x /= len;
            result.anchors.Add(new RoomWalls.AnchorData
            {
                label = "VirtualWall",
                handle = edges != null ? edges[i].wall.anchor.handle : "outline_" + i,
                position = new Vector3((p.x + q.x) * 0.5f, floorY + height * 0.5f, (p.y + q.y) * 0.5f),
                rotation = Quaternion.LookRotation(Vector3.Cross(x, Vector3.up), Vector3.up),   // 局部 x 沿墙、y 朝上、z 是法线
                hasBox2D = true, box2DOffset = Vector2.zero, box2DExtent = new Vector2(len, height),
            });
        }
        result.anchors.Add(Flat("Floor", floor, outline, floorY, Vector3.up));
        if (ceiling != null)
            result.anchors.Add(Flat("Ceiling", ceiling, outline, floorY + height, Vector3.down));

        int dropped = virtualWalls.Count + realWalls.Count - (edges != null ? edges.Count : 0);
        float tilt = edges != null ? edges.Max(e => Vector3.Angle(e.wall.anchor.rotation * Vector3.up, Vector3.up)) : 0f;
        report = $"按{source}整理成 {n} 条边的柱体：地板高度 {floorY:F3}，墙高 {height:F3}，" +
                 $"丢掉不在这一圈上的墙 {dropped} 面，扶正前最歪的墙倾斜 {tilt:F2}°" +
                 (ceiling != null ? $"，扫描的天花板比算出来的{Delta(ceiling, floorY + height)}" : "，扫描里没有天花板");
        return result;
    }

    static string Delta(RoomWalls.AnchorData ceiling, float y)
    {
        float scanned = ceiling.polygon.Average(v => (ceiling.position + ceiling.rotation * new Vector3(v.x, v.y, 0f)).y);
        return $"{(scanned >= y ? "高" : "低")} {Mathf.Abs(scanned - y):F3} m";
    }

    static Vector2 XZ(Vector3 v) => new Vector2(v.x, v.z);

    /// <summary>
    /// 把墙首尾相接串成一圈。端点离得近的并成一个点；从第一面墙出发，每到一个点找另一面还没用过、也接在这个点上的墙，
    /// 回到起点就成了。成功时 outline 是这一圈的顶点，edges[i] 是从 outline[i] 到 outline[i+1] 的那面墙和它的方向。
    /// 串不回起点（有缺口）返回 false。没用上的墙（不在圈上）由调用方丢掉。
    /// </summary>
    static bool TryLoop(List<Wall> walls, out List<Vector2> outline, out List<(Wall wall, bool forward)> edges)
    {
        outline = null;
        edges = null;
        if (walls.Count < 3)
            return false;
        var nodes = new List<Vector2>();
        var counts = new List<int>();
        int Node(Vector3 p)
        {
            Vector2 q = XZ(p);
            for (int i = 0; i < nodes.Count; i++)
                if ((nodes[i] - q).sqrMagnitude < JoinTolerance * JoinTolerance)
                {
                    nodes[i] = (nodes[i] * counts[i] + q) / (counts[i] + 1);
                    counts[i]++;
                    return i;
                }
            nodes.Add(q);
            counts.Add(1);
            return nodes.Count - 1;
        }
        foreach (var w in walls) { w.nodeA = Node(w.a); w.nodeB = Node(w.b); }

        // 从最长的墙出发（它肯定在外圈上；伸进房间的短隔断不会被当成起点）
        var start = walls.OrderByDescending(w => w.length).First();
        var used = new HashSet<Wall> { start };
        var loop = new List<(Wall, bool)> { (start, true) };
        var order = new List<int> { start.nodeA };
        int at = start.nodeB;
        while (at != start.nodeA)
        {
            order.Add(at);
            // 这个点上接着好几面墙时（外墙上长出一段隔断），挑另一头不是死胡同的：另一头还接着别的墙的优先
            Wall next = null;
            int nextEnd = -1, bestDegree = -1;
            foreach (var w in walls)
            {
                if (used.Contains(w) || (w.nodeA != at && w.nodeB != at) || w.nodeA == w.nodeB)
                    continue;
                int other = w.nodeA == at ? w.nodeB : w.nodeA;
                int degree = walls.Count(v => v != w && !used.Contains(v) && (v.nodeA == other || v.nodeB == other)) + (other == start.nodeA ? 1 : 0);
                if (degree > bestDegree) { bestDegree = degree; next = w; nextEnd = other; }
            }
            if (next == null || loop.Count > walls.Count)
                return false;
            used.Add(next);
            loop.Add((next, next.nodeA == at));
            at = nextEnd;
        }
        if (loop.Count < 3)
            return false;
        outline = order.Select(i => nodes[i]).ToList();
        edges = loop;
        return true;
    }

    /// <summary>水平的一块（地板或天花板）：轮廓放在高度 y 的水平面上。朝向沿用原来那个锚点的（法线朝上还是朝下、x 轴朝哪），只是摆平。</summary>
    static RoomWalls.AnchorData Flat(string label, RoomWalls.AnchorData original, List<Vector2> outline, float y, Vector3 defaultNormal)
    {
        Vector3 z = defaultNormal, x = Vector3.right;
        if (original != null)
        {
            z = (original.rotation * Vector3.forward).y >= 0f ? Vector3.up : Vector3.down;
            Vector3 ox = Vector3.ProjectOnPlane(original.rotation * Vector3.right, Vector3.up);
            if (ox.sqrMagnitude > 1e-6f) x = ox.normalized;
        }
        var rotation = Quaternion.LookRotation(z, Vector3.Cross(z, x));
        Vector2 c = outline.Aggregate(Vector2.zero, (s, v) => s + v) / outline.Count;
        var position = new Vector3(c.x, y, c.y);
        var inverse = Quaternion.Inverse(rotation);
        return new RoomWalls.AnchorData
        {
            label = label,
            handle = original != null ? original.handle : label.ToLowerInvariant() + "_outline",
            position = position, rotation = rotation,
            polygon = outline.Select(v => { Vector3 l = inverse * (new Vector3(v.x, y, v.y) - position); return new Vector2(l.x, l.y); }).ToArray(),
        };
    }
}
