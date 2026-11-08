using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 编辑器里看铁轨生成效果用：把房间快照画成低多边形的地板、矮墙和家具盒子（真机上真实家具就在那里，不需要它）。
/// 颜色：可跨的桌子木色，桌上的显示器黑色，只能绕开的家具石板灰，挂在高处的东西不画。墙只画 0.25 m 高，免得挡镜头。
/// </summary>
public class RoomPreview : ProceduralMesh
{
    public TextAsset snapshot;
    public float wallHeight = 0.25f;

    protected override void Build(MeshBuilder b)
    {
        if (snapshot == null)
            return;
        var snap = JsonUtility.FromJson<RoomWalls.RoomSnapshot>(snapshot.text);
        var room = RoomLayout.FromSnapshot(snap, RoomLayout.Classification.Default);
        float y = room.floorY - 0.002f; // 比地板低一点，铁轨的枕木底面不会和它重合

        foreach (var tri in Triangulate(room.floor))
            b.AddFace(new[] { V(tri.a, y), V(tri.b, y), V(tri.c, y) }, Vector3.up, TrainColor.White);

        foreach (var (p, q) in room.walls)
        {
            Vector2 d = q - p;
            if (d.sqrMagnitude < 1e-6f)
                continue;
            var rot = Quaternion.LookRotation(new Vector3(d.x, 0f, d.y).normalized, Vector3.up);
            Vector2 m = (p + q) * 0.5f;
            b.AddBox(new Vector3(m.x, room.floorY + wallHeight * 0.5f, m.y), new Vector3(0.05f, wallHeight, d.magnitude), rot, TrainColor.Slate);
        }

        foreach (var box in room.boxes)
        {
            if (box.kind == RoomLayout.BoxKind.Ignored)
                continue;
            var color = box.label == "Screen" ? TrainColor.Black
                : box.kind == RoomLayout.BoxKind.Bridgeable ? TrainColor.Wood
                : TrainColor.Slate;
            float bottom = room.floorY, h = box.topY - bottom;
            var rot = Quaternion.LookRotation(new Vector3(-box.axisX.y, 0f, box.axisX.x), Vector3.up);
            // 桌上的显示器从桌面算起，不画到地板
            if (box.label == "Screen")
                foreach (var other in room.boxes)
                    if (other.label == "Table" && other.Contains(box.center) && other.topY < box.topY)
                        bottom = Mathf.Max(bottom, other.topY);
            h = box.topY - bottom;
            b.AddBox(new Vector3(box.center.x, bottom + h * 0.5f, box.center.y), new Vector3(box.half.x * 2f, h, box.half.y * 2f), rot, color);
        }
    }

    static Vector3 V(Vector2 p, float y) => new(p.x, y, p.y);

    /// <summary>简单多边形的耳切三角化（地板多边形可能是凹的）。</summary>
    static List<(Vector2 a, Vector2 b, Vector2 c)> Triangulate(List<Vector2> poly)
    {
        var result = new List<(Vector2, Vector2, Vector2)>();
        var idx = new List<int>();
        for (int i = 0; i < poly.Count; i++)
            idx.Add(i);
        float area = 0f;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 a = poly[i], c = poly[(i + 1) % poly.Count];
            area += a.x * c.y - c.x * a.y;
        }
        if (area < 0f)
            idx.Reverse();
        int guard = 0;
        while (idx.Count > 3 && guard++ < 10000)
        {
            bool clipped = false;
            for (int i = 0; i < idx.Count; i++)
            {
                Vector2 a = poly[idx[(i - 1 + idx.Count) % idx.Count]], p = poly[idx[i]], c = poly[idx[(i + 1) % idx.Count]];
                if (Cross(p - a, c - p) <= 0f)
                    continue; // 凹角
                bool inside = false;
                foreach (int k in idx)
                {
                    Vector2 q = poly[k];
                    if (q == a || q == p || q == c)
                        continue;
                    if (Cross(p - a, q - a) > 0f && Cross(c - p, q - p) > 0f && Cross(a - c, q - c) > 0f)
                    {
                        inside = true;
                        break;
                    }
                }
                if (inside)
                    continue;
                result.Add((a, p, c));
                idx.RemoveAt(i);
                clipped = true;
                break;
            }
            if (!clipped)
                break;
        }
        if (idx.Count == 3)
            result.Add((poly[idx[0]], poly[idx[1]], poly[idx[2]]));
        return result;
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
}
