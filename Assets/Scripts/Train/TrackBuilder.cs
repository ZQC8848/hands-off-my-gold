using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 按 <see cref="RailSpec"/> 生成铁轨几何：两根工字形钢轨沿一串标架挤出，枕木按间距摆放。
/// 标架的 position 在铁轨底面（地面）中心线上，up 朝上，forward 沿前进方向。
/// 直轨段和以后的样条轨道（房间里自动生成的那条）都调用这里。
/// </summary>
public static class TrackBuilder
{
    // 钢轨截面拆成三个凸块（轨底、轨腰、轨头），坐标按 45 mm 高的标准截面给出，再按 railHeight 缩放。
    // x 是到钢轨中心线的横向偏移，y 是离枕木顶面的高度。
    static readonly Vector2[] FootProfile = { new(-0.025f, 0f), new(0.025f, 0f), new(0.025f, 0.006f), new(0.008f, 0.012f), new(-0.008f, 0.012f), new(-0.025f, 0.006f) };
    static readonly Vector2[] WebProfile = { new(-0.008f, 0.012f), new(0.008f, 0.012f), new(0.008f, 0.031f), new(-0.008f, 0.031f) };

    static Vector2[] HeadProfile(float headHalf) => new[]
    {
        new Vector2(-0.008f, 0.031f), new Vector2(0.008f, 0.031f), new Vector2(headHalf, 0.033f), new Vector2(headHalf, 0.042f),
        new Vector2(headHalf - 0.004f, 0.045f), new Vector2(-headHalf + 0.004f, 0.045f), new Vector2(-headHalf, 0.042f), new Vector2(-headHalf, 0.033f),
    };

    /// <summary>两根钢轨。</summary>
    public static void BuildRails(MeshBuilder b, RailSpec spec, IReadOnlyList<Pose> frames, bool capEnds = true)
    {
        float yScale = spec.railHeight / 0.045f;
        float footScale = spec.railFootWidth / 0.05f;
        var parts = new[]
        {
            Scale(FootProfile, footScale, yScale),
            Scale(WebProfile, 1f, yScale),
            Scale(HeadProfile(spec.railHeadWidth * 0.5f), 1f, yScale),
        };
        foreach (float side in new[] { -1f, 1f })
        {
            var offset = new Vector2(side * spec.gauge * 0.5f, spec.sleeperHeight);
            foreach (var part in parts)
            {
                var p = new Vector2[part.Length];
                for (int i = 0; i < p.Length; i++)
                    p[i] = part[i] + offset;
                b.ExtrudeConvexProfile(p, frames, TrainColor.RailGrey, capEnds, capEnds);
            }
        }
    }

    /// <summary>沿 frames 按弧长等距摆放枕木（第一根离起点半个间距）。</summary>
    public static void BuildSleepers(MeshBuilder b, RailSpec spec, IReadOnlyList<Pose> frames)
    {
        float total = 0f;
        var cumulative = new float[frames.Count];
        for (int i = 1; i < frames.Count; i++)
        {
            total += Vector3.Distance(frames[i - 1].position, frames[i].position);
            cumulative[i] = total;
        }
        var size = new Vector3(spec.SleeperLength, spec.sleeperHeight, spec.sleeperWidth);
        int seg = 1;
        for (float s = spec.sleeperSpacing * 0.5f; s < total; s += spec.sleeperSpacing)
        {
            while (seg < frames.Count - 1 && cumulative[seg] < s)
                seg++;
            float t = Mathf.InverseLerp(cumulative[seg - 1], cumulative[seg], s);
            Vector3 pos = Vector3.Lerp(frames[seg - 1].position, frames[seg].position, t);
            Quaternion rot = Quaternion.Slerp(frames[seg - 1].rotation, frames[seg].rotation, t);
            b.AddBox(pos + rot * Vector3.up * (spec.sleeperHeight * 0.5f), size, rot, TrainColor.Beige);
        }
    }

    static Vector2[] Scale(Vector2[] src, float sx, float sy)
    {
        var r = new Vector2[src.Length];
        for (int i = 0; i < src.Length; i++)
            r[i] = new Vector2(src[i].x * sx, src[i].y * sy);
        return r;
    }
}
