using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 从 PICO 房间快照（<see cref="RoomWalls.RoomSnapshot"/>）里取出铁轨生成要用的东西：地板多边形、墙线段、家具盒子。
/// 全部投影到水平面（世界 XZ），高度单独记。坐标就是快照里的 tracking 空间，生成器挂在 tracking 原点下即可对齐。
///
/// 家具 Box3D 的约定（2026-11-08 用 room_snapshot.json 核对过）：
/// 锚点局部 Z 轴朝上，锚点位置在家具顶面中心，box3DCenter ≈ (0, 0, −h/2)，box3DExtent 是完整尺寸、z 分量是高度。
/// 扫描出的家具底面有 ±10 cm 的误差，所以只信顶面高度，底面一律当作贴着地板。
/// </summary>
public class RoomLayout
{
    public enum BoxKind
    {
        /// <summary>可以从上面架桥跨过去的家具（桌子、桌上的显示器）。</summary>
        Bridgeable,
        /// <summary>只能绕开（柜子、椅子、沙发、垂到地面的窗帘、太高的桌子、未知家具）。</summary>
        Blocking,
        /// <summary>离地很高、不挡铁轨的东西（挂在高处的窗帘）。</summary>
        Ignored,
    }

    public struct Box
    {
        public string label;
        public BoxKind kind;
        /// <summary>水平面上的中心（世界 XZ）。</summary>
        public Vector2 center;
        /// <summary>水平面上的半尺寸（沿 axisX、axisY）。</summary>
        public Vector2 half;
        /// <summary>水平面上盒子局部 x 轴的方向（单位向量），y 轴是它逆时针转 90°。</summary>
        public Vector2 axisX;
        public float topY, bottomY;

        public bool Contains(Vector2 p, float margin = 0f)
        {
            Vector2 d = p - center;
            float x = Vector2.Dot(d, axisX), y = Vector2.Dot(d, new Vector2(-axisX.y, axisX.x));
            return Mathf.Abs(x) <= half.x + margin && Mathf.Abs(y) <= half.y + margin;
        }
    }

    public float floorY;
    /// <summary>地板多边形（世界 XZ）。</summary>
    public readonly List<Vector2> floor = new();
    /// <summary>墙（含 VirtualWall）在水平面上的线段。</summary>
    public readonly List<(Vector2 a, Vector2 b)> walls = new();
    public readonly List<Box> boxes = new();

    [System.Serializable]
    public struct Classification
    {
        [Tooltip("顶面低于这个高度（离地）的桌子可以架桥跨过，更高的只能绕开。")]
        public float maxBridgeableHeight;
        [Tooltip("底面高于这个高度（离地）的东西（挂在高处的窗帘）不挡铁轨。")]
        public float ignoreAboveHeight;

        public static Classification Default => new() { maxBridgeableHeight = 1.5f, ignoreAboveHeight = 1.0f };
    }

    public static RoomLayout FromSnapshot(RoomWalls.RoomSnapshot snap, Classification rules)
    {
        var room = new RoomLayout();
        bool hasFloor = false;
        foreach (var a in snap.anchors)
        {
            if (a.label == "Floor" && a.polygon != null && a.polygon.Length >= 3)
            {
                hasFloor = true;
                room.floorY = a.position.y;
                foreach (var v in a.polygon)
                    room.floor.Add(XZ(a.position + a.rotation * new Vector3(v.x, v.y, 0f)));
            }
        }

        foreach (var a in snap.anchors)
        {
            if ((a.label == "Wall" || a.label == "VirtualWall") && a.hasBox2D)
            {
                Vector3 p0 = a.position + a.rotation * new Vector3(a.box2DOffset.x - a.box2DExtent.x * 0.5f, a.box2DOffset.y, 0f);
                Vector3 p1 = a.position + a.rotation * new Vector3(a.box2DOffset.x + a.box2DExtent.x * 0.5f, a.box2DOffset.y, 0f);
                room.walls.Add((XZ(p0), XZ(p1)));
                continue;
            }
            if (!a.hasBox3D)
                continue;

            Vector3 ax = a.rotation * Vector3.right;
            var axisX = XZ(ax);
            if (axisX.sqrMagnitude < 1e-6f)
                axisX = Vector2.right;
            axisX.Normalize();
            Vector3 c = a.position + a.rotation * a.box3DCenter;
            float top = a.position.y; // 顶面中心就是锚点
            float bottom = top - a.box3DExtent.z;
            var box = new Box
            {
                label = a.label,
                center = XZ(c),
                half = new Vector2(a.box3DExtent.x, a.box3DExtent.y) * 0.5f,
                axisX = axisX,
                topY = top,
                bottomY = Mathf.Max(bottom, room.floorY),
            };
            float topAboveFloor = top - room.floorY;
            // 屏幕（显示器）当作不存在（用户 2026-11-12）：它们立在桌子上，以前把桌子上方那一块抬高到一米多，
            // 铁轨要么绕开、要么得架很高的桥。现在规划时只看它下面的桌子。
            if (bottom - room.floorY > rules.ignoreAboveHeight || a.label == "Screen")
                box.kind = BoxKind.Ignored;
            else if (a.label == "Table" && topAboveFloor <= rules.maxBridgeableHeight)
                box.kind = BoxKind.Bridgeable;
            else
                box.kind = BoxKind.Blocking;
            room.boxes.Add(box);
        }

        if (!hasFloor)
        {
            // 没有地板多边形就用墙端点的外接矩形兜底
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var (p, q) in room.walls)
            {
                min = Vector2.Min(min, Vector2.Min(p, q));
                max = Vector2.Max(max, Vector2.Max(p, q));
            }
            room.floor.AddRange(new[] { min, new Vector2(max.x, min.y), max, new Vector2(min.x, max.y) });
        }
        return room;
    }

    public static Vector2 XZ(Vector3 v) => new(v.x, v.z);

    /// <summary>点是否在地板多边形里（奇偶规则）。</summary>
    public bool InsideFloor(Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = floor.Count - 1; i < floor.Count; j = i++)
        {
            Vector2 a = floor[i], b = floor[j];
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }
}
