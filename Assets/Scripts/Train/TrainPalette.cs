using UnityEngine;

/// <summary>
/// 火车、铁轨、桥墩共用一张 4×4 调色板贴图和一个材质。每个面的 UV 指向一个色块的中心，
/// 这样所有模块用同一个材质，可以合批。颜色取自概念图（米色、石板灰、轨道灰、红棕、金）。
/// 贴图由 Editor/TrainLabSetup 按这里的颜色生成，改颜色后重新运行一次即可。
/// </summary>
public enum TrainColor
{
    Beige, Slate, RailGrey, RedBrown,
    Gold, DarkGold, Wood, DarkWood,
    Iron, Brass, White, Black,
    DarkRed,
    // 夜市用（2026-11-12）：布篷和毯子的红、橄榄绿，灯笼和火焰的暖黄
    Cloth, Olive, Lantern,
}

public static class TrainPalette
{
    public const int Size = 4;

    public static readonly Color32[] Colors =
    {
        Hex(0xC9AF8D), Hex(0x5C5F69), Hex(0x4A4C55), Hex(0x8E3B33),
        Hex(0xF2C230), Hex(0xC9921E), Hex(0xA9825C), Hex(0x6E5038),
        Hex(0x7C8089), Hex(0xC79A4A), Hex(0xEDE6DA), Hex(0x2B2B30),
        Hex(0x5E2622), Hex(0xB4513E), Hex(0x7E8A52), Hex(0xFFC45A),
    };

    /// <summary>色块中心的 UV。</summary>
    public static Vector2 UV(TrainColor c)
    {
        int i = (int)c;
        return new Vector2((i % Size + 0.5f) / Size, (i / Size + 0.5f) / Size);
    }

    static Color32 Hex(int rgb) => new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255);
}
