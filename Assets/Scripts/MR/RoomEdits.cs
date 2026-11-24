using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// 玩家手动改过的房间（用户 2026-11-24：系统扫描个别墙、个别家具不准，要能自己调）。
///
/// 流程：系统扫描 → <see cref="RoomRegularizer"/> 整理成一圈墙 → **这里套上保存的修正** → 照常搭墙、铺铁轨。
/// 修正存在 persistentDataPath/room_edits.json，内容是改过之后的样子：房间轮廓的顶点、每件家具盒子的位置大小朝向和类型，
/// 还有新增、删除的盒子。
///
/// 两点约定：
///  - 坐标存成"相对房间自己"的：原点是扫描轮廓的中心，x 轴顺着最长的那面墙。头显每次启动把房间放回空间时会偏一点、转一点
///    （见 RoomRegularizer 的说明），存世界坐标的话修正会跟房间错开。
///  - 修正和一次扫描对应：轮廓的顶点数变了、或者顶点挪得太远（玩家重新扫描过），轮廓的修正不用；
///    家具按"类型一样、原来的位置最近"去对，对不上的修正丢掉。
/// 改的人是 <see cref="RoomEditor"/>：它拿 <see cref="Scan"/>（扫描的原样）和 <see cref="Current"/>（现在用的）来编辑，改完调 <see cref="Save"/>。
/// </summary>
public static class RoomEdits
{
    [Serializable]
    public class Box
    {
        public string label = "Storage";
        /// <summary>顶面中心在水平面上的位置、盒子自己 x 轴的方向（单位向量）、半边长、顶面离地板多高。</summary>
        public Vector2 center, axisX = Vector2.right, half = new Vector2(0.25f, 0.25f);
        public float top = 0.5f;
        /// <summary>扫描里它原来在哪（新增的盒子没有）。</summary>
        public Vector2 source;
        public string sourceLabel = "";
        public bool added, deleted;

        public Box Clone() => (Box)MemberwiseClone();
        public Vector2 AxisY => new Vector2(-axisX.y, axisX.x);
    }

    [Serializable]
    public class Room
    {
        public List<Vector2> outline = new();
        public List<Box> boxes = new();
        public float floorY, height;

        public Room Clone()
        {
            var r = new Room { floorY = floorY, height = height };
            r.outline.AddRange(outline);
            foreach (var b in boxes) r.boxes.Add(b.Clone());
            return r;
        }
    }

    [Serializable]
    class Saved
    {
        public int version = 1;
        public string savedAt;
        public List<Vector2> outline = new();
        /// <summary>保存时扫描的轮廓（用来认"还是不是同一次扫描"）。</summary>
        public List<Vector2> scanOutline = new();
        public List<Box> boxes = new();
        /// <summary>改过的墙高和保存时扫描的墙高（0 = 没存过，老文件）。</summary>
        public float height, scanHeight;
    }

    /// <summary>扫描的原样、现在用的（都在房间快照的坐标里）。整理过一次房间之后才有。</summary>
    public static Room Scan { get; private set; }
    public static Room Current { get; private set; }
    public static bool HasRoom => Scan != null && Scan.outline.Count >= 3;
    /// <summary>这次搭房间用上了多少处修正（测试、日志用）。</summary>
    public static int AppliedBoxes { get; private set; }
    public static bool AppliedOutline { get; private set; }
    public static bool AppliedHeight { get; private set; }

    public static string FilePath => Path.Combine(Application.persistentDataPath, "room_edits.json");
    public static bool HasSaved => File.Exists(FilePath);

    // ---------------------------------------------------------------- 相对房间自己的坐标

    struct Frame
    {
        public Vector2 origin, x;
        public Vector2 ToLocal(Vector2 p) { var d = p - origin; return new Vector2(Vector2.Dot(d, x), Vector2.Dot(d, new Vector2(-x.y, x.x))); }
        public Vector2 ToWorld(Vector2 l) => origin + x * l.x + new Vector2(-x.y, x.x) * l.y;
        public Vector2 DirToLocal(Vector2 d) => new Vector2(Vector2.Dot(d, x), Vector2.Dot(d, new Vector2(-x.y, x.x)));
        public Vector2 DirToWorld(Vector2 l) => x * l.x + new Vector2(-x.y, x.x) * l.y;
    }

    static Frame FrameOf(List<Vector2> outline)
    {
        Vector2 c = Vector2.zero;
        foreach (var p in outline) c += p;
        c /= outline.Count;
        int best = 0;
        float bestLen = -1f;
        for (int i = 0; i < outline.Count; i++)
        {
            float len = (outline[(i + 1) % outline.Count] - outline[i]).sqrMagnitude;
            if (len > bestLen + 1e-4f) { bestLen = len; best = i; }
        }
        return new Frame { origin = c, x = (outline[(best + 1) % outline.Count] - outline[best]).normalized };
    }

    static Saved Load()
    {
        try
        {
            if (!HasSaved)
                return null;
            var s = JsonUtility.FromJson<Saved>(File.ReadAllText(FilePath));
            return s != null && s.version == 1 ? s : null;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[RoomEdits] 读房间修正出错，这次不用：" + e.Message);
            return null;
        }
    }

    // ---------------------------------------------------------------- 套用（RoomRegularizer 调）

    /// <summary>
    /// 整理出来的轮廓（会被改写成修正后的）和扫描里的家具锚点（改写、删除、新增）。
    /// floorY、height 是整理出来的地板高度和墙高。
    /// </summary>
    public static void Apply(List<Vector2> outline, List<RoomWalls.AnchorData> anchors, float floorY, ref float height)
    {
        var scan = new Room { floorY = floorY, height = height };
        scan.outline.AddRange(outline);
        foreach (var a in anchors)
            if (a.hasBox3D)
                scan.boxes.Add(FromAnchor(a, floorY));
        Scan = scan;
        Current = scan.Clone();
        AppliedBoxes = 0;
        AppliedOutline = false;
        AppliedHeight = false;

        var saved = Load();
        if (saved == null)
            return;
        // 墙高：保存时扫描的墙高和这次差不多才用
        if (saved.height > 0.5f && Mathf.Abs(saved.scanHeight - height) < 0.3f)
        {
            AppliedHeight = Mathf.Abs(saved.height - height) > 0.004f;
            height = saved.height;
            Current.height = height;
        }
        var frame = FrameOf(scan.outline);
        // 轮廓：保存时扫描的轮廓和这次的顶点数一样、每个顶点差不超过 0.3 米才用（不然是另一次扫描了）
        if (saved.outline.Count == outline.Count && saved.scanOutline.Count == outline.Count)
        {
            bool near = true;
            var world = new List<Vector2>();
            for (int i = 0; i < outline.Count; i++)
            {
                world.Add(frame.ToWorld(saved.outline[i]));
                near &= (frame.ToWorld(saved.scanOutline[i]) - outline[i]).magnitude < 0.3f;
            }
            if (near)
            {
                bool changed = false;
                for (int i = 0; i < outline.Count; i++)
                {
                    changed |= (world[i] - outline[i]).magnitude > 0.004f;
                    outline[i] = world[i];
                }
                AppliedOutline = changed;
                Current.outline.Clear();
                Current.outline.AddRange(outline);
            }
            else
                Debug.Log("[RoomEdits] 保存修正时的扫描和这次扫描对不上（顶点差了 0.3 米以上），墙的修正不用");
        }
        else if (saved.outline.Count > 0)
            Debug.Log($"[RoomEdits] 保存的轮廓有 {saved.outline.Count} 个顶点，这次扫描有 {outline.Count} 个，墙的修正不用");

        // 家具：类型一样、原来的位置最近的那个
        var used = new HashSet<Box>();
        Current.boxes.Clear();
        for (int i = anchors.Count - 1; i >= 0; i--)
        {
            var a = anchors[i];
            if (!a.hasBox3D)
                continue;
            var mine = FromAnchor(a, floorY);
            Vector2 local = frame.ToLocal(mine.center);
            Box match = null;
            float best = 0.35f;
            foreach (var s in saved.boxes)
            {
                if (s.added || used.Contains(s) || s.sourceLabel != mine.label)
                    continue;
                float d = (s.source - local).magnitude;
                if (d < best) { best = d; match = s; }
            }
            if (match == null)
            {
                Current.boxes.Insert(0, mine);
                continue;
            }
            used.Add(match);
            var edited = ToWorld(match, frame);
            if (match.deleted || edited.label != mine.label || (edited.center - mine.center).magnitude > 0.004f || (edited.half - mine.half).magnitude > 0.004f
                || Mathf.Abs(edited.top - mine.top) > 0.004f || Vector2.Angle(edited.axisX, mine.axisX) > 0.3f)
                AppliedBoxes++;
            edited.source = mine.center;
            edited.sourceLabel = mine.label;
            Current.boxes.Insert(0, edited);
            if (match.deleted)
                anchors.RemoveAt(i);
            else
            {
                // 改写的是一份复制品：原来的锚点对象留着扫描的原样（同一份快照可能被整理不止一次）
                var copy = JsonUtility.FromJson<RoomWalls.AnchorData>(JsonUtility.ToJson(a));
                WriteAnchor(copy, edited, floorY);
                anchors[i] = copy;
            }
        }
        foreach (var s in saved.boxes)
        {
            if (!s.added || s.deleted)
                continue;
            var b = ToWorld(s, frame);
            Current.boxes.Add(b);
            var a = new RoomWalls.AnchorData { handle = "edit_" + Current.boxes.Count };
            WriteAnchor(a, b, floorY);
            anchors.Add(a);
            AppliedBoxes++;
        }
        Debug.Log($"[RoomEdits] 套上了保存的房间修正：轮廓 {(AppliedOutline ? "改了" : "没变")}，墙高 {(AppliedHeight ? $"改成 {height:F2}" : "没变")}，家具 {AppliedBoxes} 处（文件里 {saved.boxes.Count} 条）");
    }

    static Box ToWorld(Box saved, Frame frame)
    {
        var b = saved.Clone();
        b.center = frame.ToWorld(saved.center);
        b.axisX = frame.DirToWorld(saved.axisX).normalized;
        b.source = frame.ToWorld(saved.source);
        return b;
    }

    /// <summary>家具锚点的约定（见 RoomLayout）：局部 z 朝上，位置在顶面中心，box3DExtent 是完整尺寸、z 分量是高度。</summary>
    static Box FromAnchor(RoomWalls.AnchorData a, float floorY)
    {
        Vector3 ax = a.rotation * Vector3.right;
        var axis = new Vector2(ax.x, ax.z);
        axis = axis.sqrMagnitude > 1e-6f ? axis.normalized : Vector2.right;
        Vector3 c = a.position + a.rotation * a.box3DCenter;
        var center = new Vector2(c.x, c.z);
        return new Box
        {
            label = a.label, sourceLabel = a.label, center = center, source = center, axisX = axis,
            half = new Vector2(Mathf.Abs(a.box3DExtent.x), Mathf.Abs(a.box3DExtent.y)) * 0.5f,
            top = Mathf.Max(0.02f, a.position.y - floorY),
        };
    }

    static void WriteAnchor(RoomWalls.AnchorData a, Box b, float floorY)
    {
        Vector3 x = new Vector3(b.axisX.x, 0f, b.axisX.y), z = Vector3.up, y = Vector3.Cross(z, x);
        a.label = b.label;
        a.position = new Vector3(b.center.x, floorY + b.top, b.center.y);
        a.rotation = Quaternion.LookRotation(z, y);
        a.hasBox3D = true;
        a.box3DExtent = new Vector3(b.half.x * 2f, b.half.y * 2f, b.top);
        a.box3DCenter = new Vector3(0f, 0f, -b.top * 0.5f);
        a.hasBox2D = false;
        a.polygon = null;
    }

    // ---------------------------------------------------------------- 保存（RoomEditor 调）

    /// <summary>把编辑器里改完的房间（快照坐标）存下来。和扫描一模一样时删掉文件。</summary>
    public static void Save(Room edited)
    {
        if (!HasRoom)
            return;
        var frame = FrameOf(Scan.outline);
        var s = new Saved { savedAt = DateTime.Now.ToString("s"), height = edited.height, scanHeight = Scan.height };
        foreach (var p in edited.outline)
            s.outline.Add(frame.ToLocal(p));
        foreach (var p in Scan.outline)
            s.scanOutline.Add(frame.ToLocal(p));
        foreach (var b in edited.boxes)
        {
            if (b.added && b.deleted)
                continue;
            var l = b.Clone();
            l.center = frame.ToLocal(b.center);
            l.axisX = frame.DirToLocal(b.axisX);
            l.source = frame.ToLocal(b.source);
            s.boxes.Add(l);
        }
        File.WriteAllText(FilePath, JsonUtility.ToJson(s, true));
        Debug.Log($"[RoomEdits] 房间修正已保存：{FilePath}（轮廓 {s.outline.Count} 个顶点，家具 {s.boxes.Count} 条）");
    }

    public static void Clear()
    {
        if (HasSaved)
            File.Delete(FilePath);
        Debug.Log("[RoomEdits] 房间修正已清掉，下次按扫描的原样搭房间");
    }
}
