using UnityEngine;

/// <summary>七段数码的数字（商品锁上的价格、金币面板上的数目共用）。字在 xy 平面里，以原点为中心，正面朝 -z 看过去是正的。</summary>
public static class ShopDigits
{
    // 每一位哪几段亮。段的顺序：上、右上、右下、下、左下、左上、中
    static readonly int[] k_Segments = { 0b0111111, 0b0000110, 0b1011011, 0b1001111, 0b1100110, 0b1101101, 0b1111101, 0b0000111, 0b1111111, 0b1101111 };

    public const float DigitWidth = 0.017f, DigitHeight = 0.032f;

    /// <summary>
    /// 往 b 里加一行：前面一枚金币（coin）或者一个减号（minus），后面是数字。整行最宽 maxWidth，超了就整体缩小。返回实际的宽度。
    /// </summary>
    public static float Number(MeshBuilder b, int number, bool coin, bool minus, TrainColor color, float maxWidth)
    {
        string text = Mathf.Max(0, number).ToString();
        const float w = DigitWidth, h = DigitHeight, t = 0.0052f, gap = 0.007f, depth = 0.004f;
        float lead = coin ? 0.036f + gap : minus ? w + gap : 0f;
        float total = lead + text.Length * w + (text.Length - 1) * gap;
        float scale = Mathf.Min(1f, maxWidth / total);
        float x = -total * 0.5f;
        if (minus)
            b.AddBox(new Vector3(x + w * 0.5f, 0f, 0f) * scale, new Vector3(w, t, depth) * scale, color);
        else if (coin)
        {
            b.AddCylinder(new Vector3(x + 0.018f, 0f, 0f) * scale, Vector3.forward, 0.018f * scale, depth, 10, TrainColor.Gold);
            b.AddCylinder(new Vector3(x + 0.018f, 0f, 0.001f) * scale, Vector3.forward, 0.011f * scale, depth, 10, TrainColor.DarkGold);
        }
        x += lead;
        foreach (char c in text)
        {
            int bits = k_Segments[c - '0'];
            float cx = x + w * 0.5f, up = h * 0.25f;
            void Seg(int i, Vector3 center, Vector3 size)
            {
                if ((bits & (1 << i)) != 0)
                    b.AddBox(center * scale, size * scale, color);
            }
            Seg(0, new Vector3(cx, h * 0.5f, 0f), new Vector3(w, t, depth));
            Seg(1, new Vector3(x + w, up, 0f), new Vector3(t, h * 0.5f, depth));
            Seg(2, new Vector3(x + w, -up, 0f), new Vector3(t, h * 0.5f, depth));
            Seg(3, new Vector3(cx, -h * 0.5f, 0f), new Vector3(w, t, depth));
            Seg(4, new Vector3(x, -up, 0f), new Vector3(t, h * 0.5f, depth));
            Seg(5, new Vector3(x, up, 0f), new Vector3(t, h * 0.5f, depth));
            Seg(6, new Vector3(cx, 0f, 0f), new Vector3(w, t, depth));
            x += w + gap;
        }
        return total * scale;
    }
}
