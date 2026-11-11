using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 墙外小镇上小人的刷新点：窗户、屋顶、街口。由 DesertTownBuilder 搭建时自动提取，坐标是这个物体的局部坐标。
/// 小人在 inside 出现（窗户后面、屋檐后面，被墙挡着），越过 sill 跳到 ground，再跑向墙洞。街口的点三个位置相同，直接跑。
/// </summary>
public class TownSpawns : MonoBehaviour
{
    public enum Kind { Window, Roof, Street }

    [System.Serializable]
    public struct Point
    {
        public Kind kind;
        public Vector3 inside, sill, ground;
    }

    public List<Point> points = new List<Point>();

    [Tooltip("只用和洞在同一侧的刷新点：从洞口往外看，偏离正前方不超过这么多度。再大的话小人跑向洞口的直线会穿过房间。")]
    public float maxAngle = 60f;
    [Tooltip("同一个点在这么多秒内又被用到：后来的排队，晚一点再出来。")]
    public float reuseSeconds = 2.5f;

    Transform _ground;
    /// <summary>镇上地面的高度（世界坐标）：搭建脚本放的那块叫 Ground 的地面；找不到就用这个物体自己的高度。</summary>
    public float GroundWorldY
    {
        get
        {
            if (_ground == null) _ground = transform.Find("Ground");
            return _ground != null ? _ground.position.y : transform.position.y;
        }
    }

    float[] _usedAt;
    int[] _usedCount;

    /// <summary>
    /// 给从 foot（世界坐标，洞外的起跳点）进场的小人挑一个刷新点。outward 是洞口朝外的水平方向。
    /// 优先要 kind 这一种，这一侧没有就用别的种类；一个都没有返回 false。返回的点是世界坐标。
    /// queue：这个点刚被用过几次，调用方按它错开出场时间。
    /// </summary>
    public bool Pick(Kind kind, Vector3 foot, Vector3 outward, out Point world, out int queue)
    {
        world = default;
        queue = 0;
        if (_usedAt == null || _usedAt.Length != points.Count)
        {
            _usedAt = new float[points.Count];
            _usedCount = new int[points.Count];
            for (int i = 0; i < _usedAt.Length; i++) _usedAt[i] = -100f;
        }
        outward.y = 0f;
        outward.Normalize();
        int best = -1;
        float bestScore = float.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 to = transform.TransformPoint(points[i].ground) - foot;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < 0.5f || Vector3.Angle(to, outward) > maxAngle)
                continue;
            // 近的优先，加一点随机；种类不对的、楼上的窗户、刚用过的往后排
            float score = dist + Random.Range(0f, 4f);
            if (points[i].kind != kind) score += 100f;
            if (points[i].kind == Kind.Window) score += Mathf.Max(0f, points[i].sill.y - 2.2f) * 2.5f;
            if (Time.time - _usedAt[i] < reuseSeconds) score += 3f;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        if (best < 0)
            return false;
        if (Time.time - _usedAt[best] < reuseSeconds) queue = ++_usedCount[best];
        else _usedCount[best] = 0;
        _usedAt[best] = Time.time;
        var p = points[best];
        world = new Point
        {
            kind = p.kind,
            inside = transform.TransformPoint(p.inside),
            sill = transform.TransformPoint(p.sill),
            ground = transform.TransformPoint(p.ground),
        };
        return true;
    }

    readonly List<int> _exits = new List<int>();

    /// <summary>
    /// 给从 foot（世界坐标，洞外的落脚点）离场的小人随机挑一个去处：这一侧的窗户和屋顶里随机一个，
    /// 这一侧没有窗户和屋顶就用街口，一个都没有返回 false。返回的点是世界坐标。
    /// </summary>
    public bool PickExit(Vector3 foot, Vector3 outward, out Point world)
    {
        world = default;
        outward.y = 0f;
        outward.Normalize();
        _exits.Clear();
        int street = -1;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 to = transform.TransformPoint(points[i].ground) - foot;
            to.y = 0f;
            if (to.magnitude < 0.5f || Vector3.Angle(to, outward) > maxAngle)
                continue;
            if (points[i].kind == Kind.Street) street = i;
            else _exits.Add(i);
        }
        int pick = _exits.Count > 0 ? _exits[Random.Range(0, _exits.Count)] : street;
        if (pick < 0)
            return false;
        var p = points[pick];
        world = new Point
        {
            kind = p.kind,
            inside = transform.TransformPoint(p.inside),
            sill = transform.TransformPoint(p.sill),
            ground = transform.TransformPoint(p.ground),
        };
        return true;
    }

    /// <summary>从 foot（世界坐标）这个洞口算，这一侧最近的刷新点落地后要跑多远。这一侧没有刷新点返回 -1。</summary>
    public float NearestRun(Vector3 foot, Vector3 outward)
    {
        outward.y = 0f;
        outward.Normalize();
        float best = -1f;
        foreach (var p in points)
        {
            Vector3 to = transform.TransformPoint(p.ground) - foot;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < 0.5f || Vector3.Angle(to, outward) > maxAngle)
                continue;
            if (best < 0f || dist < best) best = dist;
        }
        return best;
    }

    /// <summary>跳出来那一下的最高点（经过它的二次曲线）：起点和落点的中点，抬到窗台或屋檐上面。搭建脚本检查障碍物时用同一个算法。</summary>
    public static Vector3 DropApex(Vector3 inside, Vector3 sill, Vector3 ground)
    {
        Vector3 mid = (inside + ground) * 0.5f;
        mid.y = Mathf.Max(sill.y, ground.y + 1.3f) + 0.6f;
        return mid;
    }

    void OnDrawGizmosSelected()
    {
        foreach (var p in points)
        {
            Gizmos.color = p.kind == Kind.Window ? Color.cyan : p.kind == Kind.Roof ? Color.red : Color.yellow;
            Vector3 a = transform.TransformPoint(p.inside), b = transform.TransformPoint(p.sill), c = transform.TransformPoint(p.ground);
            Gizmos.DrawSphere(a, 0.15f);
            Gizmos.DrawLine(a, b);
            Gizmos.DrawLine(b, c);
            Gizmos.DrawWireSphere(c, 0.2f);
        }
    }
}
