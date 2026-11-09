using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 可以让列车沿着跑的轨道：按弧长 s（米，0 到 Length）取标架。标架在轨道物体的局部坐标里，
/// position 在枕木底面中心线上，forward 沿前进方向，up 垂直于轨面。车轮踩的轨顶在 position + up * Rail.RailTop。
/// </summary>
public interface ITrackPath
{
    RailSpec Rail { get; }
    float Length { get; }
    Pose PoseAt(float s);
}

/// <summary>
/// 一串密集采样点（2–5 cm 一个）组成的轨道中心线，按弧长线性插值。房间轨道生成器的输出就是它。
/// 采样足够密时，线性插值和真实曲线的差别在毫米级。
/// </summary>
public class TrackPath
{
    readonly List<Vector3> _points;
    readonly float[] _cumulative;

    public TrackPath(List<Vector3> points)
    {
        _points = points;
        _cumulative = new float[points.Count];
        for (int i = 1; i < points.Count; i++)
            _cumulative[i] = _cumulative[i - 1] + Vector3.Distance(points[i - 1], points[i]);
    }

    public IReadOnlyList<Vector3> Points => _points;
    public float Length => _cumulative.Length > 0 ? _cumulative[^1] : 0f;
    public float CumulativeAt(int i) => _cumulative[i];

    public Vector3 PositionAt(float s)
    {
        if (_points.Count == 0)
            return Vector3.zero;
        s = Mathf.Clamp(s, 0f, Length);
        int i = Segment(s);
        float len = _cumulative[i + 1] - _cumulative[i];
        float t = len > 1e-6f ? (s - _cumulative[i]) / len : 0f;
        return Vector3.Lerp(_points[i], _points[i + 1], t);
    }

    /// <summary>标架：forward 取前后各 3 cm 的连线（比单段方向平滑），up 是竖直方向去掉 forward 分量。</summary>
    public Pose PoseAt(float s)
    {
        const float h = 0.03f;
        Vector3 p = PositionAt(s);
        Vector3 f = PositionAt(s + h) - PositionAt(s - h);
        if (f.sqrMagnitude < 1e-10f)
            f = Vector3.forward;
        return new Pose(p, Quaternion.LookRotation(f.normalized, Vector3.up));
    }

    /// <summary>弧长 s 处所在线段起点的采样点序号。</summary>
    public int IndexAt(float s) => _points.Count < 2 ? 0 : Segment(Mathf.Clamp(s, 0f, Length));

    int Segment(float s)
    {
        int lo = 0, hi = _cumulative.Length - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (_cumulative[mid] <= s)
                lo = mid;
            else
                hi = mid;
        }
        return Mathf.Min(lo, _cumulative.Length - 2);
    }
}
