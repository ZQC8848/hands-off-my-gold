using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人寻路用的图。图有三种节点：
///  - 地面格子：在地板多边形里、离墙不小于小人半径、不在任何家具的投影里、不在门架立柱脚下、不在很低的坡道正下方；
///  - 桌面格子：铁轨可以跨过的家具（桌子）的顶面，高度是桌面高度；
///  - 铁轨节点：沿铁轨每隔一格取一个点，高度是铁轨的高度。
/// 上桌子有两条路：在桌子边上跳上去（桌沿的桌面格子和旁边的地面格子之间有"跳跃边"，小人沿抛物线跳上跳下），
/// 或者顺着铁轨的坡道走上去（铁轨贴地的地方连着地面，铁轨经过桌面的地方连着桌面）。
/// 坐标是房间坐标的 XZ（和 <see cref="RoomLayout"/>、铁轨规划同一套），高度是离地板的高度，每格默认 10 cm。
/// 寻路是 A*（格子上 8 方向、不穿对角），出来的路径在同一层内用"能直线走到就跳过中间点"拉直。
/// </summary>
public class MinionNavGrid
{
    public Vector2 origin;   // 格子 (0,0) 的中心
    public float cell;
    public int nx, ny;
    /// <summary>地面格子能不能走。</summary>
    public bool[] walkable;
    /// <summary>桌面格子能不能走，以及桌面离地的高度。</summary>
    public bool[] tableWalkable;
    public float[] tableHeight;
    /// <summary>铁轨节点的位置（房间 XZ）和离地高度。</summary>
    public Vector2[] trackPos;
    public float[] trackHeight;
    /// <summary>每个节点所在的连通块（走不到的是 -1）。节点编号：地面 k、桌面 n+k、铁轨 2n+t。</summary>
    public int[] region;
    /// <summary>贴着墙的地面格子（小人从这里进场、从这里离开）。</summary>
    public readonly List<int> edgeCells = new();

    int _n;                 // nx * ny
    int[] _cellLink;        // 地面/桌面节点 → 相连的铁轨节点编号（没有为 -1）
    int[] _jumpLink;        // 地面/桌面节点 → 可以跳过去的另一层节点（地面 ↔ 桌面，没有为 -1）
    /// <summary>跳上跳下桌子的代价：基础值加上每米高度的值（单位是"格"）。比走路贵，所以能走就不跳。</summary>
    public const float JumpBaseCost = 4f, JumpCostPerMeter = 8f;
    int[] _trackLink;       // 铁轨节点 → 相连的地面或桌面节点编号（没有为 -1）

    // A* 的工作区，重复使用，不产生垃圾
    float[] _g, _f;
    int[] _parent, _stamp, _heap;
    int _gen, _heapCount;
    readonly List<int> _nodes = new();
    readonly List<Vector2> _run = new();

    public int CellCount => _n;
    public int NodeCount => 2 * _n + trackPos.Length;
    public bool IsTrack(int node) => node >= 2 * _n;
    public bool IsTable(int node) => node >= _n && node < 2 * _n;

    public Vector2 Center(int cellIndex) => origin + new Vector2(cellIndex % nx, cellIndex / nx) * cell;
    public Vector2 NodePos(int node) => node >= 2 * _n ? trackPos[node - 2 * _n] : Center(node % _n);
    public float NodeHeight(int node) => node >= 2 * _n ? trackHeight[node - 2 * _n] : node >= _n ? tableHeight[node - _n] : 0f;

    public int IndexOf(Vector2 p)
    {
        int i = Mathf.RoundToInt((p.x - origin.x) / cell), j = Mathf.RoundToInt((p.y - origin.y) / cell);
        return i < 0 || j < 0 || i >= nx || j >= ny ? -1 : j * nx + i;
    }

    /// <summary>地面上的这一点能不能走。</summary>
    public bool Walkable(Vector2 p)
    {
        int k = IndexOf(p);
        return k >= 0 && FloorOk(k);
    }

    /// <param name="track">铁轨（可以为 null）。</param>
    /// <param name="posts">门架和装金币站立柱的脚（房间 XZ），小人要绕开。</param>
    public static MinionNavGrid Build(RoomLayout room, ITrackPath track, IReadOnlyList<Vector2> posts,
        float cell = 0.1f, float agentRadius = 0.09f, float edgeBand = 0.3f, float postHalf = 0.13f)
    {
        var g = new MinionNavGrid { cell = cell };
        var min = new Vector2(float.MaxValue, float.MaxValue);
        var max = new Vector2(float.MinValue, float.MinValue);
        foreach (var p in room.floor)
        {
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        g.origin = min;
        g.nx = Mathf.CeilToInt((max.x - min.x) / cell) + 1;
        g.ny = Mathf.CeilToInt((max.y - min.y) / cell) + 1;
        int n = g._n = g.nx * g.ny;
        g.walkable = new bool[n];
        g.tableWalkable = new bool[n];
        g.tableHeight = new float[n];
        var wallDist = new float[n];

        // 墙：地板多边形的边，加上扫描出来的墙线段
        var segs = new List<(Vector2 a, Vector2 b)>(room.walls);
        for (int i = 0; i < room.floor.Count; i++)
            segs.Add((room.floor[i], room.floor[(i + 1) % room.floor.Count]));

        for (int k = 0; k < n; k++)
        {
            Vector2 p = g.Center(k);
            if (!room.InsideFloor(p))
                continue;
            float d = float.MaxValue;
            foreach (var s in segs)
                d = Mathf.Min(d, DistToSegment(p, s.a, s.b));
            wallDist[k] = d;
            if (d < agentRadius)
                continue;
            bool blocked = false;
            foreach (var b in room.boxes)
            {
                if (b.kind == RoomLayout.BoxKind.Ignored)
                    continue;
                if (b.Contains(p, agentRadius))
                    blocked = true;
                // 桌面：往里缩一个半径，免得站在桌沿外面；两张桌子叠在一起时取高的
                if (b.kind == RoomLayout.BoxKind.Bridgeable && b.Contains(p, -agentRadius))
                {
                    float h = b.topY - room.floorY;
                    if (!g.tableWalkable[k] || h > g.tableHeight[k])
                    {
                        g.tableWalkable[k] = true;
                        g.tableHeight[k] = h;
                    }
                }
            }
            g.walkable[k] = !blocked;
        }
        // 桌面上如果压着更高的东西（显示器、柜子），那一格不能站
        for (int k = 0; k < n; k++)
        {
            if (!g.tableWalkable[k])
                continue;
            Vector2 p = g.Center(k);
            foreach (var b in room.boxes)
                if (b.kind != RoomLayout.BoxKind.Ignored && b.topY - room.floorY > g.tableHeight[k] + 0.05f && b.Contains(p, agentRadius))
                {
                    g.tableWalkable[k] = false;
                    break;
                }
        }

        // 立柱脚下不能走
        if (posts != null)
        {
            int r = Mathf.CeilToInt((postHalf + agentRadius) / cell);
            foreach (var post in posts)
            {
                int ci = Mathf.RoundToInt((post.x - g.origin.x) / cell), cj = Mathf.RoundToInt((post.y - g.origin.y) / cell);
                for (int j = cj - r; j <= cj + r; j++)
                    for (int i = ci - r; i <= ci + r; i++)
                    {
                        if (i < 0 || j < 0 || i >= g.nx || j >= g.ny)
                            continue;
                        Vector2 d = g.Center(j * g.nx + i) - post;
                        if (Mathf.Abs(d.x) <= postHalf + agentRadius && Mathf.Abs(d.y) <= postHalf + agentRadius)
                            g.walkable[j * g.nx + i] = false;
                    }
            }
        }

        // 铁轨节点
        const float groundEps = 0.06f;    // 铁轨低于这个高度算贴地，可以从地面走上去
        const float lowClear = 0.45f;     // 坡道离地不到这么高时，小人不能从它下面钻过去
        const float trackHalf = 0.2f;     // 铁轨（枕木）的半宽
        int m = track != null && track.Length > 0f ? Mathf.FloorToInt(track.Length / cell) + 1 : 0;
        g.trackPos = new Vector2[m];
        g.trackHeight = new float[m];
        g._cellLink = new int[2 * n];
        g._trackLink = new int[m];
        for (int k = 0; k < 2 * n; k++)
            g._cellLink[k] = -1;
        for (int t = 0; t < m; t++)
        {
            Vector3 p = track.PoseAt(Mathf.Min(t * cell, track.Length)).position;
            g.trackPos[t] = new Vector2(p.x, p.z);
            g.trackHeight[t] = Mathf.Max(0f, p.y - room.floorY);
        }
        // 低坡道正下方的地面不能走
        int tr = Mathf.CeilToInt((trackHalf + agentRadius) / cell);
        for (int t = 0; t < m; t++)
        {
            float h = g.trackHeight[t];
            if (h < groundEps || h >= lowClear)
                continue;
            int ci = Mathf.RoundToInt((g.trackPos[t].x - g.origin.x) / cell), cj = Mathf.RoundToInt((g.trackPos[t].y - g.origin.y) / cell);
            for (int j = cj - tr; j <= cj + tr; j++)
                for (int i = ci - tr; i <= ci + tr; i++)
                    if (i >= 0 && j >= 0 && i < g.nx && j < g.ny && (g.Center(j * g.nx + i) - g.trackPos[t]).magnitude <= trackHalf + agentRadius)
                        g.walkable[j * g.nx + i] = false;
        }
        // 铁轨和地面、桌面的连接
        for (int t = 0; t < m; t++)
        {
            g._trackLink[t] = -1;
            int k = g.IndexOf(g.trackPos[t]);
            if (k < 0)
                continue;
            float h = g.trackHeight[t];
            int node = -1;
            if (h < groundEps && g.walkable[k])
                node = k;
            else if (g.tableWalkable[k] && Mathf.Abs(h - g.tableHeight[k]) < 0.2f)
                node = n + k;
            if (node < 0)
                continue;
            g._trackLink[t] = node;
            g._cellLink[node] = 2 * n + t;
        }

        // 跳跃边：桌沿的桌面格子 ↔ 旁边最近的地面格子（水平距离不超过 jumpReach）
        const float jumpReach = 0.45f;
        g._jumpLink = new int[2 * n];
        for (int k = 0; k < 2 * n; k++)
            g._jumpLink[k] = -1;
        int jr = Mathf.CeilToInt(jumpReach / cell);
        for (int k = 0; k < n; k++)
        {
            if (!g.tableWalkable[k])
                continue;
            int ci = k % g.nx, cj = k / g.nx;
            // 只看桌沿上的格子（上下左右有一格不是同一个桌面）
            bool rim = false;
            for (int e = 0; e < 4 && !rim; e++)
            {
                int i = ci + (e == 0 ? 1 : e == 1 ? -1 : 0), j = cj + (e == 2 ? 1 : e == 3 ? -1 : 0);
                rim = i < 0 || j < 0 || i >= g.nx || j >= g.ny || !g.tableWalkable[j * g.nx + i] ||
                      Mathf.Abs(g.tableHeight[j * g.nx + i] - g.tableHeight[k]) > 0.08f;
            }
            if (!rim)
                continue;
            int best = -1;
            float bestD = jumpReach * jumpReach;
            for (int j = cj - jr; j <= cj + jr; j++)
                for (int i = ci - jr; i <= ci + jr; i++)
                {
                    if (i < 0 || j < 0 || i >= g.nx || j >= g.ny)
                        continue;
                    int m2 = j * g.nx + i;
                    if (!g.walkable[m2])
                        continue;
                    float d = (g.Center(m2) - g.Center(k)).sqrMagnitude;
                    if (d < bestD)
                    {
                        bestD = d;
                        best = m2;
                    }
                }
            if (best < 0)
                continue;
            g._jumpLink[n + k] = best;
            if (g._jumpLink[best] < 0)
                g._jumpLink[best] = n + k;
        }

        // 连通块（整张图）
        int total = 2 * n + m;
        g.region = new int[total];
        for (int k = 0; k < total; k++)
            g.region[k] = -1;
        var stack = new Stack<int>();
        var nb = new List<(int node, float cost)>();
        int regions = 0;
        for (int k = 0; k < total; k++)
        {
            if (g.region[k] >= 0 || !g.NodeWalkable(k))
                continue;
            g.region[k] = regions;
            stack.Push(k);
            while (stack.Count > 0)
            {
                g.Neighbors(stack.Pop(), nb);
                foreach (var (node, _) in nb)
                    if (g.region[node] < 0)
                    {
                        g.region[node] = regions;
                        stack.Push(node);
                    }
            }
            regions++;
        }
        for (int k = 0; k < n; k++)
            if (g.walkable[k] && wallDist[k] < edgeBand)
                g.edgeCells.Add(k);

        g._g = new float[total];
        g._f = new float[total];
        g._parent = new int[total];
        g._stamp = new int[total];
        g._heap = new int[Mathf.Max(64, total)];
        return g;
    }

    // ---------------------------------------------------------------- 会动的障碍（火车）

    /// <summary>地面上的一个有朝向的长方形（房间 XZ）。</summary>
    public struct Rect2
    {
        public Vector2 center, forward;
        public float halfLength, halfWidth;

        public bool Contains(Vector2 p, float margin = 0f)
        {
            Vector2 d = p - center;
            return Mathf.Abs(Vector2.Dot(d, forward)) <= halfLength + margin &&
                   Mathf.Abs(Vector2.Dot(d, new Vector2(-forward.y, forward.x))) <= halfWidth + margin;
        }
    }

    bool[] _dyn;                           // 被会动的障碍占着的地面格子
    readonly List<int> _dynCells = new();
    readonly List<Rect2> _dynRects = new();
    float _dynMargin;

    /// <summary>
    /// 设置会动的障碍（贴地的火车车厢）。它们叠在静态图上面，不改连通块：
    /// 如果火车把路临时堵死了，寻路会失败，小人等一会儿再试。
    /// </summary>
    public void SetDynamicObstacles(IReadOnlyList<Rect2> rects, float margin)
    {
        _dyn ??= new bool[_n];
        foreach (int k in _dynCells)
            _dyn[k] = false;
        _dynCells.Clear();
        _dynRects.Clear();
        _dynMargin = margin;
        foreach (var r in rects)
        {
            _dynRects.Add(r);
            float reach = Mathf.Sqrt(r.halfLength * r.halfLength + r.halfWidth * r.halfWidth) + margin;
            int ci = Mathf.RoundToInt((r.center.x - origin.x) / cell), cj = Mathf.RoundToInt((r.center.y - origin.y) / cell);
            int rad = Mathf.CeilToInt(reach / cell);
            for (int j = cj - rad; j <= cj + rad; j++)
                for (int i = ci - rad; i <= ci + rad; i++)
                {
                    if (i < 0 || j < 0 || i >= nx || j >= ny)
                        continue;
                    int k = j * nx + i;
                    if (!_dyn[k] && r.Contains(Center(k), margin))
                    {
                        _dyn[k] = true;
                        _dynCells.Add(k);
                    }
                }
        }
    }

    /// <summary>地面上的这一点现在是不是被会动的障碍（火车）占着。</summary>
    public bool DynamicBlocked(Vector2 p)
    {
        int k = IndexOf(p);
        return k >= 0 && _dyn != null && _dyn[k];
    }

    bool FloorOk(int k) => walkable[k] && (_dyn == null || !_dyn[k]);

    bool TrackBlocked(int t)
    {
        if (trackHeight[t] > 0.3f)
            return false;
        foreach (var r in _dynRects)
            if (r.Contains(trackPos[t], _dynMargin))
                return true;
        return false;
    }

    bool NodeWalkable(int node) => node >= 2 * _n || (node >= _n ? tableWalkable[node - _n] : walkable[node]);

    /// <summary>一个节点能直接走到的节点和代价（代价的单位是"格"）。</summary>
    void Neighbors(int node, List<(int node, float cost)> result)
    {
        result.Clear();
        int n = _n;
        if (node >= 2 * n)
        {
            int t = node - 2 * n;
            // 被火车占着的那段铁轨不能走
            if (t > 0 && !TrackBlocked(t - 1))
                result.Add((node - 1, Vector2.Distance(trackPos[t], trackPos[t - 1]) / cell));
            if (t < trackPos.Length - 1 && !TrackBlocked(t + 1))
                result.Add((node + 1, Vector2.Distance(trackPos[t], trackPos[t + 1]) / cell));
            if (_trackLink[t] >= 0 && (_trackLink[t] >= _n || FloorOk(_trackLink[t])))
                result.Add((_trackLink[t], 0.5f));
            return;
        }
        bool table = node >= n;
        int k = table ? node - n : node, ci = k % nx, cj = k / nx;
        for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                if (di == 0 && dj == 0)
                    continue;
                int i = ci + di, j = cj + dj;
                if (i < 0 || j < 0 || i >= nx || j >= ny)
                    continue;
                int mIdx = j * nx + i;
                if (!(table ? tableWalkable[mIdx] : FloorOk(mIdx)))
                    continue;
                // 桌面上只在同一个高度的桌面之间走
                if (table && Mathf.Abs(tableHeight[mIdx] - tableHeight[k]) > 0.08f)
                    continue;
                // 斜着走时两边都要能走，不穿角
                int c1 = cj * nx + i, c2 = j * nx + ci;
                if (di != 0 && dj != 0 && (!(table ? tableWalkable[c1] : FloorOk(c1)) || !(table ? tableWalkable[c2] : FloorOk(c2))))
                    continue;
                result.Add((table ? n + mIdx : mIdx, di != 0 && dj != 0 ? 1.41421356f : 1f));
            }
        if (_cellLink[node] >= 0)
            result.Add((_cellLink[node], 0.5f));
        int jump = _jumpLink[node];
        if (jump >= 0 && (jump >= n || FloorOk(jump)))
            result.Add((jump, JumpBaseCost + JumpCostPerMeter * Mathf.Abs(NodeHeight(jump) - NodeHeight(node))));
    }

    static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>
    /// 离 p 最近的节点。height 是这个点离地板的高度：贴地的找地面格子（和贴地的铁轨），
    /// 高处的找高度相近的桌面格子和铁轨节点。没有返回 -1。
    /// </summary>
    public int NearestNode(Vector2 p, float height = 0f, float maxRadius = 0.6f)
    {
        bool high = height > 0.2f;
        int ci = Mathf.RoundToInt((p.x - origin.x) / cell), cj = Mathf.RoundToInt((p.y - origin.y) / cell);
        int r = Mathf.CeilToInt(maxRadius / cell), best = -1;
        float bestD = maxRadius * maxRadius;
        for (int j = cj - r; j <= cj + r; j++)
            for (int i = ci - r; i <= ci + r; i++)
            {
                if (i < 0 || j < 0 || i >= nx || j >= ny)
                    continue;
                int k = j * nx + i;
                if (high ? !(tableWalkable[k] && Mathf.Abs(tableHeight[k] - height) < 0.25f) : !FloorOk(k))
                    continue;
                float d = (Center(k) - p).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = high ? _n + k : k;
                }
            }
        // 铁轨节点（在坡道或桥上的小人、落在铁轨上的东西）
        if (high || best < 0)
            for (int t = 0; t < trackPos.Length; t++)
            {
                if (Mathf.Abs(trackHeight[t] - height) > 0.25f)
                    continue;
                float d = (trackPos[t] - p).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = 2 * _n + t;
                }
            }
        return best;
    }

    /// <summary>
    /// 同一层（地面或某个桌面）里两点之间直线能不能走。
    /// 判得偏严：每隔四分之一格取一个点，点的左右前后各偏一点也要能走，这样擦着格子角过去的直线算不通。
    /// （以前每半格只取一个点，擦着火车占的格子的角的直线会被当成能走；小人走到那个角上时
    /// <see cref="Minion"/> 的逐步检查又说被火车挡住，重新规划出来还是同一条路，火车不动它就一直卡着。）
    /// </summary>
    bool LineClear(Vector2 a, Vector2 b, bool table, float h)
    {
        float len = Vector2.Distance(a, b);
        int steps = Mathf.Max(1, Mathf.CeilToInt(len / (cell * 0.25f)));
        float pad = cell * 0.2f;
        for (int s = 0; s <= steps; s++)
        {
            Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
            for (int o = 0; o < 5; o++)
            {
                Vector2 q = o == 0 ? p : o == 1 ? p + new Vector2(pad, 0f) : o == 2 ? p - new Vector2(pad, 0f) : o == 3 ? p + new Vector2(0f, pad) : p - new Vector2(0f, pad);
                int k = IndexOf(q);
                if (k < 0 || (table ? !(tableWalkable[k] && Mathf.Abs(tableHeight[k] - h) < 0.08f) : !FloorOk(k)))
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// 从 from 到 to 的路径：一串房间坐标里的点（x、离地高度、z），含终点、不含起点。走不到返回 false。
    /// fromHeight / toHeight 是两端离地板的高度。
    /// </summary>
    public bool FindPath(Vector2 from, float fromHeight, Vector2 to, float toHeight, List<Vector3> path)
    {
        path.Clear();
        int start = NearestNode(from, fromHeight), goal = NearestNode(to, toHeight);
        if (start < 0 || goal < 0 || region[start] != region[goal])
            return false;
        if (start == goal)
        {
            path.Add(new Vector3(to.x, NodeHeight(goal), to.y));
            return true;
        }
        _gen++;
        _heapCount = 0;
        _g[start] = 0f;
        _parent[start] = -1;
        _stamp[start] = _gen;
        Push(start, Heuristic(start, goal));
        bool found = false;
        var nb = _neighbors;
        while (_heapCount > 0)
        {
            int c = Pop();
            if (c == goal)
            {
                found = true;
                break;
            }
            Neighbors(c, nb);
            foreach (var (node, cost) in nb)
            {
                float ng = _g[c] + cost;
                if (_stamp[node] == _gen && ng >= _g[node])
                    continue;
                _stamp[node] = _gen;
                _g[node] = ng;
                _parent[node] = c;
                Push(node, ng + Heuristic(node, goal));
            }
        }
        if (!found)
            return false;

        _nodes.Clear();
        for (int c = goal; c >= 0; c = _parent[c])
            _nodes.Add(c);
        _nodes.Reverse();

        // 同一层连续的格子拉直；铁轨节点原样保留（隔一个取一个就够平滑）
        int at = 0;
        while (at < _nodes.Count)
        {
            int node = _nodes[at];
            if (IsTrack(node))
            {
                if (at > 0 && (at % 2 == 0 || at == _nodes.Count - 1 || !IsTrack(_nodes[at + 1])))
                    path.Add(Point(node));
                at++;
                continue;
            }
            bool table = IsTable(node);
            float h = NodeHeight(node);
            int end = at;
            while (end + 1 < _nodes.Count && !IsTrack(_nodes[end + 1]) && IsTable(_nodes[end + 1]) == table)
                end++;
            _run.Clear();
            for (int i = at; i <= end; i++)
                _run.Add(NodePos(_nodes[i]));
            if (end == _nodes.Count - 1 && IndexOf(to) == IndexOf(_run[^1]))
                _run[^1] = to;
            int a = 0;
            if (at > 0)
                path.Add(new Vector3(_run[0].x, h, _run[0].y));
            else if (!table && fromHeight < 0.03f && _run.Count > 1)
            {
                // 第一段是从小人实际站的位置出发的，不是从格子中心：按实际位置去拉直。
                // 实际位置直接走不到下一个路点（中间擦到不能走的格子）时，先走到自己那一格的中心。
                Vector2 center = _run[0];
                int fk = IndexOf(from);
                if (fk >= 0 && FloorOk(fk))
                {
                    _run[0] = from;
                    if (!LineClear(from, _run[1], false, h))
                    {
                        _run[0] = center;
                        if ((center - from).sqrMagnitude > 1e-6f)
                            path.Add(new Vector3(center.x, h, center.y));
                    }
                }
            }
            while (a < _run.Count - 1)
            {
                int next = a + 1;
                for (int k = _run.Count - 1; k > a + 1; k--)
                    if (LineClear(_run[a], _run[k], table, h))
                    {
                        next = k;
                        break;
                    }
                path.Add(new Vector3(_run[next].x, h, _run[next].y));
                a = next;
            }
            at = end + 1;
        }
        if (path.Count == 0)
            path.Add(Point(goal));
        return true;
    }

    readonly List<(int node, float cost)> _neighbors = new();

    Vector3 Point(int node)
    {
        Vector2 p = NodePos(node);
        return new Vector3(p.x, NodeHeight(node), p.y);
    }

    float Heuristic(int a, int b)
    {
        Vector2 d = (NodePos(a) - NodePos(b)) / cell;
        float dx = Mathf.Abs(d.x), dy = Mathf.Abs(d.y);
        return Mathf.Max(dx, dy) + 0.41421356f * Mathf.Min(dx, dy);
    }

    // 二叉堆（同一个节点可能进堆多次；后进的 f 更小，先出堆，旧的那次出堆时不会再改进任何邻居）
    void Push(int node, float f)
    {
        if (_heapCount >= _heap.Length)
            System.Array.Resize(ref _heap, _heap.Length * 2);
        _f[node] = f;
        int i = _heapCount++;
        _heap[i] = node;
        while (i > 0)
        {
            int p = (i - 1) / 2;
            if (_f[_heap[p]] <= _f[_heap[i]])
                break;
            (_heap[p], _heap[i]) = (_heap[i], _heap[p]);
            i = p;
        }
    }

    int Pop()
    {
        int top = _heap[0];
        _heap[0] = _heap[--_heapCount];
        int i = 0;
        while (true)
        {
            int l = i * 2 + 1, r = l + 1, s = i;
            if (l < _heapCount && _f[_heap[l]] < _f[_heap[s]]) s = l;
            if (r < _heapCount && _f[_heap[r]] < _f[_heap[s]]) s = r;
            if (s == i)
                break;
            (_heap[s], _heap[i]) = (_heap[i], _heap[s]);
            i = s;
        }
        return top;
    }
}
