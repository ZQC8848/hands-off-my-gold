using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把铁轨规划结果画成俯视图 PNG，调算法时不用进场景、不用戴头显。
/// 颜色：深灰 = 障碍（墙外、墙、只能绕开的家具），浅灰 = 地面，棕色深浅 = 可跨家具的顶面高度，
/// 紫色 = 被改成绕开的桌子，细蓝线 = 等值线骨架，路线颜色从绿（地面）到红（最高），白点 = 桥墩，
/// 起点绿方块，终点红方块。图片上方是 +Z。
/// </summary>
public static class TrackPlannerDebug
{
    public const string SnapshotPath = "Assets/Spikes/WallBreak/room_snapshot.json";

    [MenuItem("Tools/Train/Plan Track From Room Snapshot")]
    static void Menu()
    {
        var path = Path.Combine(Path.GetTempPath(), "track_plan.png");
        var log = Run(SnapshotPath, path, TrackPlanner.Settings.Default);
        Debug.Log("[TrackPlanner] " + log + "\n图片：" + path);
        EditorUtility.RevealInFinder(path);
    }

    /// <summary>读快照、规划、画图，返回日志。</summary>
    public static string Run(string snapshotPath, string pngPath, TrackPlanner.Settings settings)
    {
        var snap = JsonUtility.FromJson<RoomWalls.RoomSnapshot>(File.ReadAllText(snapshotPath));
        var room = RoomLayout.FromSnapshot(snap, RoomLayout.Classification.Default);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        var result = TrackPlanner.Plan(room, settings);
        double ms = t0.Elapsed.TotalMilliseconds;
        var tex = Draw(room, result);
        File.WriteAllBytes(pngPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        return $"用时 {ms:F0} ms，栅格 {result.grid.nx}x{result.grid.ny}\n" + string.Join("\n", result.log);
    }

    public static Texture2D Draw(RoomLayout room, TrackPlanner.Result r, int scale = 2)
    {
        var g = r.grid;
        int w = g.nx * scale, h = g.ny * scale;
        var px = new Color32[w * h];
        float maxSupport = 1.3f;
        for (int j = 0; j < g.ny; j++)
        for (int i = 0; i < g.nx; i++)
        {
            int k = j * g.nx + i;
            Color c;
            if (g.hard[k])
            {
                c = new Color(0.22f, 0.22f, 0.25f);
                Vector2 p = g.Center(i, j);
                for (int b = 0; b < room.boxes.Count; b++)
                    if (r.demoted.Contains(b) && room.boxes[b].Contains(p))
                        c = new Color(0.55f, 0.35f, 0.6f);
            }
            else if (g.support[k] > 0f)
                c = Color.Lerp(new Color(0.85f, 0.72f, 0.55f), new Color(0.45f, 0.3f, 0.18f), g.support[k] / maxSupport);
            else
                c = new Color(0.9f, 0.9f, 0.9f);
            for (int y = 0; y < scale; y++)
            for (int x = 0; x < scale; x++)
                px[(j * scale + y) * w + i * scale + x] = c;
        }
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        void Dot(Vector2 p, int rad, Color c)
        {
            int cx = Mathf.RoundToInt((p.x - g.origin.x) / g.cell * scale), cy = Mathf.RoundToInt((p.y - g.origin.y) / g.cell * scale);
            for (int y = -rad; y <= rad; y++)
            for (int x = -rad; x <= rad; x++)
            {
                int X = cx + x, Y = cy + y;
                if (X >= 0 && Y >= 0 && X < w && Y < h)
                    px[Y * w + X] = c;
            }
        }
        if (r.loop != null)
            foreach (var p in r.loop)
                Dot(p, 0, new Color(0.3f, 0.5f, 1f));
        if (r.path != null)
        {
            float maxH = 0.01f;
            foreach (var hh in r.heights)
                maxH = Mathf.Max(maxH, hh);
            var pts = r.path.Points;
            for (int i = 0; i < pts.Count; i++)
            {
                float t = r.heights[i] / maxH;
                var c = r.heights[i] <= 0f ? new Color(0.1f, 0.65f, 0.25f) : Color.Lerp(new Color(1f, 0.8f, 0.1f), new Color(0.85f, 0.1f, 0.1f), t);
                Dot(RoomLayout.XZ(pts[i]), 1, c);
            }
            foreach (var pier in r.piers)
                Dot(RoomLayout.XZ(pier.top), 2, Color.white);
            Dot(RoomLayout.XZ(pts[0]), 5, new Color(0f, 0.8f, 0f));
            Dot(RoomLayout.XZ(pts[^1]), 5, new Color(0.9f, 0f, 0f));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return tex;
    }
}
