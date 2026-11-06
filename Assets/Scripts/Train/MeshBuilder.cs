using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 低多边形网格构建器：平面着色（每个面独立顶点、法线取面法线），颜色用 <see cref="TrainPalette"/> 的 UV 表示。
/// 每个加面的方法都带一个"朝外"的提示方向，绕序由它决定，调用方不用关心顶点顺序。
/// 车厢、铁轨、桥墩的生成器都用这一套。
/// </summary>
public class MeshBuilder
{
    readonly List<Vector3> _verts = new();
    readonly List<Vector3> _normals = new();
    readonly List<Vector2> _uvs = new();
    readonly List<int> _tris = new();

    /// <summary>之后加的所有几何体都先经过这个变换（局部坐标 → 网格坐标）。</summary>
    public Matrix4x4 Transform = Matrix4x4.identity;

    public int VertexCount => _verts.Count;
    public int TriangleCount => _tris.Count / 3;

    public void Clear()
    {
        _verts.Clear(); _normals.Clear(); _uvs.Clear(); _tris.Clear();
        Transform = Matrix4x4.identity;
    }

    // ---------------------------------------------------------------- 基本面

    /// <summary>加一个凸多边形面（扇形三角化）。outward 只用来定朝向，不必精确。</summary>
    public void AddFace(IReadOnlyList<Vector3> pts, Vector3 outward, TrainColor color)
    {
        int n = pts.Count;
        if (n < 3)
            return;
        var p = new Vector3[n];
        for (int i = 0; i < n; i++)
            p[i] = Transform.MultiplyPoint3x4(pts[i]);
        outward = Transform.MultiplyVector(outward);

        // Newell 法求面法线；Unity 里 Cross(b-a, c-a) 指向正面。
        Vector3 normal = Vector3.zero;
        for (int i = 1; i < n - 1; i++)
            normal += Vector3.Cross(p[i] - p[0], p[i + 1] - p[0]);
        if (normal.sqrMagnitude < 1e-14f)
            return;
        bool flip = Vector3.Dot(normal, outward) < 0f;
        normal = (flip ? -normal : normal).normalized;

        int start = _verts.Count;
        var uv = TrainPalette.UV(color);
        for (int i = 0; i < n; i++)
        {
            _verts.Add(p[flip ? n - 1 - i : i]);
            _normals.Add(normal);
            _uvs.Add(uv);
        }
        for (int i = 1; i < n - 1; i++)
        {
            _tris.Add(start); _tris.Add(start + i); _tris.Add(start + i + 1);
        }
    }

    public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, TrainColor color) =>
        AddFace(new[] { a, b, c, d }, outward, color);

    // ---------------------------------------------------------------- 形体

    /// <summary>长方体。size 是三个方向的全长；rotation 作用在长方体自身。</summary>
    public void AddBox(Vector3 center, Vector3 size, Quaternion rotation, TrainColor color)
    {
        Vector3 h = size * 0.5f;
        Vector3 X = rotation * Vector3.right, Y = rotation * Vector3.up, Z = rotation * Vector3.forward;
        Vector3 P(float sx, float sy, float sz) => center + X * (sx * h.x) + Y * (sy * h.y) + Z * (sz * h.z);
        AddQuad(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), X, color);
        AddQuad(P(-1, -1, -1), P(-1, 1, -1), P(-1, 1, 1), P(-1, -1, 1), -X, color);
        AddQuad(P(-1, 1, -1), P(1, 1, -1), P(1, 1, 1), P(-1, 1, 1), Y, color);
        AddQuad(P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), P(-1, -1, 1), -Y, color);
        AddQuad(P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), Z, color);
        AddQuad(P(-1, -1, -1), P(1, -1, -1), P(1, 1, -1), P(-1, 1, -1), -Z, color);
    }

    public void AddBox(Vector3 center, Vector3 size, TrainColor color) => AddBox(center, size, Quaternion.identity, color);

    /// <summary>两点之间的一根方梁。faceNormal 决定梁的"正面"朝向（例如贴在斜壁上时取壁的法线）。</summary>
    public void AddBeam(Vector3 from, Vector3 to, float width, float thickness, Vector3 faceNormal, TrainColor color)
    {
        Vector3 dir = to - from;
        float len = dir.magnitude;
        if (len < 1e-5f)
            return;
        var rot = Quaternion.LookRotation(faceNormal, dir); // Z = 法线，Y = 梁的方向
        AddBox((from + to) * 0.5f, new Vector3(width, len, thickness), rot, color);
    }

    /// <summary>低多边形圆柱（棱柱），沿 axis 方向，带两个端面。</summary>
    public void AddCylinder(Vector3 center, Vector3 axis, float radius, float length, int sides, TrainColor color, float phaseDeg = 0f)
    {
        axis.Normalize();
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(axis, u);
        Vector3 a = center - axis * (length * 0.5f), b = center + axis * (length * 0.5f);
        var ringA = new Vector3[sides];
        var ringB = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float t = (phaseDeg * Mathf.Deg2Rad) + i * Mathf.PI * 2f / sides;
            Vector3 r = (u * Mathf.Cos(t) + v * Mathf.Sin(t)) * radius;
            ringA[i] = a + r;
            ringB[i] = b + r;
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            Vector3 mid = (ringA[i] + ringA[j]) * 0.5f - a;
            AddQuad(ringA[i], ringA[j], ringB[j], ringB[i], mid, color);
        }
        AddFace(ringA, -axis, color);
        AddFace(ringB, axis, color);
    }

    /// <summary>低多边形圆环，环面法线为 axis。</summary>
    public void AddTorus(Vector3 center, Vector3 axis, float majorRadius, float minorRadius, int majorSegments, int minorSegments, TrainColor color)
    {
        axis.Normalize();
        Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
        Vector3 v = Vector3.Cross(axis, u);
        Vector3 P(int i, int j)
        {
            float a = i * Mathf.PI * 2f / majorSegments, b = j * Mathf.PI * 2f / minorSegments;
            Vector3 radial = u * Mathf.Cos(a) + v * Mathf.Sin(a);
            return center + radial * (majorRadius + minorRadius * Mathf.Cos(b)) + axis * (minorRadius * Mathf.Sin(b));
        }
        for (int i = 0; i < majorSegments; i++)
        for (int j = 0; j < minorSegments; j++)
        {
            Vector3 p0 = P(i, j), p1 = P(i + 1, j), p2 = P(i + 1, j + 1), p3 = P(i, j + 1);
            float a = (i + 0.5f) * Mathf.PI * 2f / majorSegments;
            Vector3 ringCenter = center + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * majorRadius;
            AddQuad(p0, p1, p2, p3, (p0 + p2) * 0.5f - ringCenter, color);
        }
    }

    /// <summary>
    /// 有壁厚、上方开口的"斗"。rings 从下到上，每个元素的 x = 高度，y = 横向（X）半宽，z = 纵向（Z）半长；
    /// 相邻两环之间是一段斜壁或直壁。
    /// 内壁按 thickness 向内缩，底板厚度也是 thickness。
    /// </summary>
    public void AddOpenBin(IReadOnlyList<Vector3> rings, float thickness, TrainColor outer, TrainColor inner, TrainColor rim)
    {
        Vector3[] Ring(Vector3 r, float shrink, float lift) => new[]
        {
            new Vector3(-(r.y - shrink), r.x + lift, -(r.z - shrink)),
            new Vector3(r.y - shrink, r.x + lift, -(r.z - shrink)),
            new Vector3(r.y - shrink, r.x + lift, r.z - shrink),
            new Vector3(-(r.y - shrink), r.x + lift, r.z - shrink),
        };
        int n = rings.Count;
        var outerRings = new Vector3[n][];
        var innerRings = new Vector3[n][];
        for (int k = 0; k < n; k++)
        {
            outerRings[k] = Ring(rings[k], 0f, 0f);
            innerRings[k] = Ring(rings[k], thickness, k == 0 ? thickness : 0f);
        }
        Vector3 axisCenter(int k) => new Vector3(0f, rings[k].x, 0f);

        AddFace(outerRings[0], Vector3.down, outer);
        AddFace(innerRings[0], Vector3.up, inner);
        for (int k = 0; k < n - 1; k++)
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            Vector3 o0 = outerRings[k][i], o1 = outerRings[k][j], o2 = outerRings[k + 1][j], o3 = outerRings[k + 1][i];
            Vector3 outwardDir = (o0 + o1) * 0.5f - axisCenter(k);
            outwardDir.y = 0f;
            AddQuad(o0, o1, o2, o3, outwardDir, outer);
            Vector3 i0 = innerRings[k][i], i1 = innerRings[k][j], i2 = innerRings[k + 1][j], i3 = innerRings[k + 1][i];
            AddQuad(i0, i1, i2, i3, -outwardDir, inner);
        }
        // 顶部壁厚的那一圈
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            AddQuad(outerRings[n - 1][i], outerRings[n - 1][j], innerRings[n - 1][j], innerRings[n - 1][i], Vector3.up, rim);
        }
    }

    /// <summary>
    /// 把一个凸截面沿一串标架挤出（截面坐标 x = 标架 right，y = 标架 up）。
    /// 直轨、弯轨、样条轨都用它；非凸截面请拆成几个凸块分别挤出。
    /// </summary>
    public void ExtrudeConvexProfile(IReadOnlyList<Vector2> profile, IReadOnlyList<Pose> frames, TrainColor color, bool capStart = true, bool capEnd = true)
    {
        int m = profile.Count, f = frames.Count;
        if (m < 3 || f < 2)
            return;
        Vector2 c = Vector2.zero;
        foreach (var p in profile)
            c += p;
        c /= m;

        Vector3 At(Pose fr, Vector2 p) => fr.position + fr.right * p.x + fr.up * p.y;
        for (int s = 0; s < f - 1; s++)
        for (int i = 0; i < m; i++)
        {
            int j = (i + 1) % m;
            Vector2 mid = (profile[i] + profile[j]) * 0.5f - c;
            Vector3 outward = frames[s].right * mid.x + frames[s].up * mid.y;
            AddQuad(At(frames[s], profile[i]), At(frames[s], profile[j]), At(frames[s + 1], profile[j]), At(frames[s + 1], profile[i]), outward, color);
        }
        if (capStart)
        {
            var pts = new Vector3[m];
            for (int i = 0; i < m; i++)
                pts[i] = At(frames[0], profile[i]);
            AddFace(pts, -frames[0].forward, color);
        }
        if (capEnd)
        {
            var pts = new Vector3[m];
            for (int i = 0; i < m; i++)
                pts[i] = At(frames[f - 1], profile[i]);
            AddFace(pts, frames[f - 1].forward, color);
        }
    }

    // ---------------------------------------------------------------- 输出

    public void WriteTo(Mesh mesh)
    {
        mesh.Clear();
        mesh.indexFormat = _verts.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(_verts);
        mesh.SetNormals(_normals);
        mesh.SetUVs(0, _uvs);
        mesh.SetTriangles(_tris, 0);
        mesh.RecalculateBounds();
    }
}
