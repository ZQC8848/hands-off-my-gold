using UnityEngine;

/// <summary>
/// 金币的低多边形外形，按三视图（~/Assets/generated/CallMeMerlin/orthos/ortho-coin-v2.png）：
/// 10 边形，正面一圈外斜面倒角，中心是微微下凹的平面；侧面看边缘两侧都有倒角；厚度约为直径的 22%。
///
/// 两种精度：
///  - <see cref="Detail.Full"/>：两面都有下凹的中心和倒角（单独掉在地上、被手捏起来的金币）。约 116 个三角面（10 边）。
///  - <see cref="Detail.Pile"/>：只有正面有倒角，没有下凹，背面是平的（车里的金币堆，大多只看得到一面）。约 56 个三角面。
/// </summary>
public static class CoinShape
{
    public enum Detail { Pile, Full }

    // 比例取自三视图：下凹中心到 0.6R，倒角从 0.68R 开始，倒角下降 0.28T，下凹深 0.1T。
    const float RecessR = 0.6f, BevelR = 0.68f, BevelDrop = 0.28f, RecessDepth = 0.1f;

    static readonly TrainColor[] FullColors =
    {
        TrainColor.Gold,     // 顶面下凹中心
        TrainColor.DarkGold, // 下凹的内壁
        TrainColor.Gold,     // 外斜面
        TrainColor.DarkGold, // 边缘
        TrainColor.Gold,     // 底面外斜面
        TrainColor.DarkGold, // 底面下凹内壁
        TrainColor.Gold,     // 底面下凹中心
    };

    static readonly TrainColor[] PileColors =
    {
        TrainColor.Gold,     // 顶面
        TrainColor.Gold,     // 外斜面
        TrainColor.DarkGold, // 边缘
        TrainColor.DarkGold, // 底面
    };

    /// <summary>加一枚金币：center 是金币中心，axis 是正面朝向。</summary>
    public static void Add(MeshBuilder b, Vector3 center, Vector3 axis, float radius, float thickness, int sides, Detail detail, float phaseDeg = 0f)
    {
        float R = radius, h = thickness * 0.5f, drop = thickness * BevelDrop;
        if (detail == Detail.Full)
        {
            float hc = h - thickness * RecessDepth;
            var profile = new[]
            {
                new Vector2(0f, hc), new Vector2(R * RecessR, hc), new Vector2(R * BevelR, h),
                new Vector2(R, h - drop), new Vector2(R, -(h - drop)), new Vector2(R * BevelR, -h),
                new Vector2(R * RecessR, -hc), new Vector2(0f, -hc),
            };
            b.AddLathe(center, axis, profile, FullColors, sides, phaseDeg);
        }
        else
        {
            var profile = new[]
            {
                new Vector2(0f, h), new Vector2(R * BevelR, h), new Vector2(R, h - drop), new Vector2(R, -h), new Vector2(0f, -h),
            };
            b.AddLathe(center, axis, profile, PileColors, sides, phaseDeg);
        }
    }
}
