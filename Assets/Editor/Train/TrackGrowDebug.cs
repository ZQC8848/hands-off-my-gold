using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 新规划器（<see cref="TrackGrowPlanner"/>）的出图工具：真实房间快照和一批合成房间（矩形、L 形、长条）各画一张俯视图，
/// 用来调参数、定房间大小的门槛。图例在 <see cref="TrackPlannerDebug"/> 的基础上加了：
/// 淡绿色 = 可用区域（中心线可以经过），蓝方块 = 装金币站，青色圆点 = 交叉。
/// </summary>
public static class TrackGrowDebug
{
    [MenuItem("Tools/Train/Grow Planner/Plan Room Snapshot")]
    static void Menu()
    {
        var dir = Path.Combine(Path.GetTempPath(), "track_grow");
        Debug.Log("[TrackGrow] " + RunSnapshot(dir, 1, 4) + "\n" + RunSynthetic(dir, 1));
        EditorUtility.RevealInFinder(dir);
    }

    public static string RunSnapshot(string dir, int seed, int count)
    {
        Directory.CreateDirectory(dir);
        var snap = JsonUtility.FromJson<RoomWalls.RoomSnapshot>(File.ReadAllText(TrackPlannerDebug.SnapshotPath));
        var room = RoomLayout.FromSnapshot(snap, RoomLayout.Classification.Default);
        var sb = new System.Text.StringBuilder();
        for (int k = 0; k < count; k++)
            sb.AppendLine(RunOne(room, $"snapshot_seed{seed + k}", dir, seed + k));
        return sb.ToString();
    }

    public static string RunSynthetic(string dir, int seed)
    {
        Directory.CreateDirectory(dir);
        var sb = new System.Text.StringBuilder();
        foreach (var (name, room) in SyntheticRooms())
            sb.AppendLine(RunOne(room, name, dir, seed));
        return sb.ToString();
    }

    public static string RunOne(RoomLayout room, string name, string dir, int seed, Tweak tweak = null)
    {
        var st = TrackGrowPlanner.Settings.Default;
        st.seed = seed;
        tweak?.Invoke(ref st);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        var r = TrackGrowPlanner.Plan(room, st);
        double ms = t0.Elapsed.TotalMilliseconds;
        var tex = Draw(room, r);
        File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        return $"== {name}: {(r.ok ? "OK" : "失败")}，{ms:F0} ms\n  " + string.Join("\n  ", r.log);
    }

    public delegate void Tweak(ref TrackGrowPlanner.Settings st);

    public static Texture2D Draw(RoomLayout room, TrackPlanner.Result r, int scale = 3)
    {
        var tex = TrackPlannerDebug.Draw(room, r, scale);
        var g = r.grid;
        int w = g.nx * scale;
        var px = tex.GetPixels32();
        if (r.fit?.usable != null)
            for (int j = 0; j < g.ny; j++)
            for (int i = 0; i < g.nx; i++)
            {
                if (!r.fit.usable[j * g.nx + i])
                    continue;
                for (int y = 0; y < scale; y++)
                for (int x = 0; x < scale; x++)
                {
                    int k = (j * scale + y) * w + i * scale + x;
                    var c = (Color)px[k];
                    // 只给底色（地面、桌面）上色，不盖住路线
                    if (Mathf.Abs(c.r - c.g) < 0.2f && c.r > 0.4f)
                        px[k] = Color.Lerp(c, new Color(0.55f, 0.9f, 0.6f), 0.35f);
                }
            }
        void Dot(Vector3 p3, int rad, Color col)
        {
            int cx = Mathf.RoundToInt((p3.x - g.origin.x) / g.cell * scale), cy = Mathf.RoundToInt((p3.z - g.origin.y) / g.cell * scale);
            for (int y = -rad; y <= rad; y++)
            for (int x = -rad; x <= rad; x++)
            {
                int X = cx + x, Y = cy + y;
                if (X >= 0 && Y >= 0 && X < w && Y < g.ny * scale)
                    px[Y * w + X] = col;
            }
        }
        if (r.path != null)
        {
            foreach (var slot in r.slots)
                Dot(r.path.PositionAt(slot.s), 6, slot.kind == TrackPlanner.SlotKind.CoinStation
                    ? (slot.support > 0f ? new Color(0.6f, 0.2f, 0.9f) : new Color(0.1f, 0.3f, 1f))
                    : new Color(1f, 1f, 1f));
            foreach (float s in r.crossings)
                Dot(r.path.PositionAt(s), 4, new Color(0f, 0.9f, 0.9f));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }

    // ---------------------------------------------------------------- 合成房间

    public static RoomLayout Polygon(params Vector2[] pts)
    {
        var room = new RoomLayout();
        room.floor.AddRange(pts);
        for (int i = 0; i < pts.Length; i++)
            room.walls.Add((pts[i], pts[(i + 1) % pts.Length]));
        return room;
    }

    public static RoomLayout Rect(float w, float d) => Polygon(new Vector2(0, 0), new Vector2(w, 0), new Vector2(w, d), new Vector2(0, d));

    /// <summary>L 形：外接 w × d，右上角挖掉 cutW × cutD。</summary>
    public static RoomLayout LShape(float w, float d, float cutW, float cutD) => Polygon(
        new Vector2(0, 0), new Vector2(w, 0), new Vector2(w, d - cutD), new Vector2(w - cutW, d - cutD), new Vector2(w - cutW, d), new Vector2(0, d));

    public static RoomLayout WithBox(RoomLayout room, string label, RoomLayout.BoxKind kind, Vector2 center, Vector2 size, float top)
    {
        room.boxes.Add(new RoomLayout.Box { label = label, kind = kind, center = center, half = size * 0.5f, axisX = Vector2.right, topY = top, bottomY = 0f });
        return room;
    }

    public static IEnumerable<(string, RoomLayout)> SyntheticRooms()
    {
        foreach (float a in new[] { 2.5f, 3f, 3.5f, 4f, 5f, 6f })
            yield return ($"rect_{a:F1}x{a:F1}", Rect(a, a));
        yield return ("rect_3.0x5.0", Rect(3f, 5f));
        yield return ("rect_2.5x6.0", Rect(2.5f, 6f));
        yield return ("rect_10x1.0", Rect(10f, 1f));
        yield return ("rect_10x1.6", Rect(10f, 1.6f));
        yield return ("rect_10x2.2", Rect(10f, 2.2f));
        yield return ("L_5x5_cut2.5", LShape(5f, 5f, 2.5f, 2.5f));
        yield return ("L_6x4_arm0.9", LShape(6f, 4f, 3f, 3.1f));
        yield return ("L_4x4_cut2", LShape(4f, 4f, 2f, 2f));
        yield return ("rect_4x4_desk", WithBox(Rect(4f, 4f), "Table", RoomLayout.BoxKind.Bridgeable, new Vector2(2f, 0.9f), new Vector2(1.6f, 0.7f), 0.74f));
        yield return ("rect_5x5_bigtable", WithBox(Rect(5f, 5f), "Table", RoomLayout.BoxKind.Bridgeable, new Vector2(2.5f, 2.5f), new Vector2(2.2f, 1.4f), 0.72f));
        var cluttered = Rect(3.5f, 3.5f);
        WithBox(cluttered, "Cabinet", RoomLayout.BoxKind.Blocking, new Vector2(1.75f, 1.75f), new Vector2(1.2f, 1.2f), 1.8f);
        WithBox(cluttered, "Sofa", RoomLayout.BoxKind.Blocking, new Vector2(0.6f, 2.8f), new Vector2(1.2f, 0.8f), 0.8f);
        yield return ("rect_3.5_cluttered", cluttered);
    }
}
