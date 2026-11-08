using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 程序化敞篷金币车厢。原点在轨顶高度、车厢中心；Z 是前进方向，X 是横向。
/// 车轮的横向位置和宽度直接取自 <see cref="RailSpec"/>：踏面中心在钢轨中心线上、宽度等于钢轨头宽，
/// 内侧有一圈轮缘贴着钢轨内侧面。所以换轨距时车轮自动跟着走。
///
/// <see cref="wallHeight"/> 是车壁高度（游戏里的升级项）：先按 <see cref="flare"/> 向外斜，
/// 超过 <see cref="flareMaxHeight"/> 之后竖直往上，避免墙越高车口越宽。运行时改完调用 <see cref="ProceduralMesh.Rebuild"/>。
/// </summary>
public class MineWagonGenerator : ProceduralMesh
{
    public RailSpec rail;

    [Header("车轮")]
    public float wheelRadius = 0.085f;
    [Range(6, 16)] public int wheelSides = 10;
    [Tooltip("轮缘比踏面半径大出的部分，也就是轮缘伸到轨顶以下的深度。")]
    public float flangeDepth = 0.012f;
    public float flangeWidth = 0.008f;
    [Tooltip("前后轮轴到车厢中心的距离。")]
    public float halfWheelbase = 0.17f;

    [Header("底盘")]
    public float chassisLength = 0.56f;
    public float chassisHeight = 0.06f;
    [Tooltip("车斗底面比轮心高出多少。")]
    public float binLift = 0.065f;

    [Header("车斗")]
    [Tooltip("车斗底面的半宽（X）和半长（Z）。")]
    public Vector2 binBottomHalf = new(0.15f, 0.23f);
    [Tooltip("车壁高度：升级项。")]
    [Range(0.06f, 0.5f)] public float wallHeight = 0.12f;
    [Tooltip("斜壁每升高 1 m，半宽（X）和半长（Z）各向外扩多少。")]
    public Vector2 flare = new(0.354f, 0.333f);
    [Tooltip("斜壁到这个高度为止，再往上是直壁。")]
    public float flareMaxHeight = 0.24f;
    public float wallThickness = 0.022f;
    public float rimSize = 0.035f;
    [Tooltip("车壁上横向加固条的间距（从底往上）。墙加高时会多出几条，方便看出升级。0 表示不加。")]
    public float bandSpacing = 0.1f;
    public float strapWidth = 0.03f;
    public float strapThickness = 0.012f;
    [Tooltip("长边斜撑离车斗两端的距离。")]
    public float strapInset = 0.05f;

    [Header("挂钩")]
    public bool frontCoupler = true;
    public bool rearCoupler = true;

    // ---------------------------------------------------------------- 给玩法用的尺寸

    float WheelCenterY => wheelRadius;
    float BinBottomY => WheelCenterY + binLift;
    /// <summary>车斗内底面高度（相对轨顶）。金币堆和乘客站在这上面。</summary>
    public float InnerFloorY => BinBottomY + wallThickness;
    /// <summary>车斗上沿高度（相对轨顶）。</summary>
    public float RimY => BinBottomY + wallHeight;

    /// <summary>车斗外壁在离车斗底面 h 处的半宽（x）和半长（y）。</summary>
    public Vector2 OuterHalfAt(float h) => binBottomHalf + flare * Mathf.Min(Mathf.Max(h, 0f), flareMaxHeight);

    /// <summary>车斗内部容积（立方米，近似）：内壁在每段高度上的截面积积分。用来按墙高换算金币容量。</summary>
    public float InnerVolume
    {
        get
        {
            const int steps = 16;
            float h0 = wallThickness, h1 = wallHeight, v = 0f;
            for (int i = 0; i < steps; i++)
            {
                float h = Mathf.Lerp(h0, h1, (i + 0.5f) / steps);
                Vector2 half = OuterHalfAt(h) - Vector2.one * wallThickness;
                v += 4f * half.x * half.y * (h1 - h0) / steps;
            }
            return v;
        }
    }

    // ---------------------------------------------------------------- 生成

    protected override void Build(MeshBuilder b)
    {
        if (rail == null)
            return;
        BuildWheels(b);
        BuildChassis(b);
        BuildBin(b);
        BuildCouplers(b);
    }

    /// <summary>主网格里只放不转的轴箱；轮对在 <see cref="BuildParts"/> 里生成成子物体。</summary>
    void BuildWheels(MeshBuilder b)
    {
        float y = WheelCenterY;
        float tread = rail.railHeadWidth;
        foreach (float sz in new[] { -1f, 1f })
            foreach (float sx in new[] { -1f, 1f })
            {
                // 轴箱在车轮外侧
                float bx = sx * (rail.gauge * 0.5f + tread * 0.5f + 0.021f);
                b.AddBox(new Vector3(bx, y + 0.01f, sz * halfWheelbase), new Vector3(0.03f, 0.05f, 0.05f), TrainColor.Beige);
            }
    }

    protected override void BuildParts()
    {
        if (rail == null)
            return;
        var spin = GetComponent<WheelSpin>();
        if (spin == null)
            spin = gameObject.AddComponent<WheelSpin>();
        spin.wheelsets.Clear();
        spin.rods.Clear();
        float y = WheelCenterY;
        float tread = rail.railHeadWidth;
        var zs = new[] { halfWheelbase, -halfWheelbase };
        for (int i = 0; i < zs.Length; i++)
        {
            float z = zs[i];
            var axle = BuildPart($"Wheelset_{i}", new Vector3(0f, y, z), b =>
            {
                foreach (float sx in new[] { -1f, 1f })
                {
                    float x = sx * rail.gauge * 0.5f; // 踏面中心 = 钢轨中心线
                    b.AddCylinder(new Vector3(x, y, z), Vector3.right, wheelRadius, tread, wheelSides, TrainColor.Beige, 90f);
                    b.AddCylinder(new Vector3(x, y, z), Vector3.right, wheelRadius * 0.72f, tread + 0.004f, wheelSides, TrainColor.RedBrown, 90f);
                    b.AddCylinder(new Vector3(x, y, z), Vector3.right, 0.024f, tread + 0.012f, 8, TrainColor.Beige, 90f);
                    // 轮缘在钢轨内侧：外侧面贴着踏面内侧，正好碰到钢轨头的内侧面
                    float fx = sx * (rail.gauge * 0.5f - tread * 0.5f - flangeWidth * 0.5f);
                    b.AddCylinder(new Vector3(fx, y, z), Vector3.right, wheelRadius + flangeDepth, flangeWidth, wheelSides, TrainColor.RailGrey, 90f);
                }
                b.AddCylinder(new Vector3(0f, y, z), Vector3.right, 0.012f, rail.gauge, 6, TrainColor.RailGrey);
            });
            spin.wheelsets.Add(new WheelSpin.Wheelset { axle = axle, radius = wheelRadius });
        }
    }

    void BuildChassis(MeshBuilder b)
    {
        // 底盘夹在两侧轮缘之间，留 1 cm 间隙
        float width = 2f * (rail.gauge * 0.5f - rail.railHeadWidth * 0.5f - flangeWidth - 0.01f);
        b.AddBox(new Vector3(0f, WheelCenterY + 0.035f, 0f), new Vector3(width, chassisHeight, chassisLength), TrainColor.Slate);
    }

    void BuildBin(MeshBuilder b)
    {
        float y0 = BinBottomY;
        var heights = new List<float> { 0f };
        if (wallHeight > flareMaxHeight + 1e-4f)
            heights.Add(flareMaxHeight);
        heights.Add(wallHeight);

        var rings = new List<Vector3>();
        foreach (float h in heights)
        {
            Vector2 half = OuterHalfAt(h);
            rings.Add(new Vector3(y0 + h, half.x, half.y));
        }
        b.AddOpenBin(rings, wallThickness, TrainColor.Slate, TrainColor.Slate, TrainColor.Beige);

        // 上沿框
        Vector2 top = OuterHalfAt(wallHeight);
        float ry = y0 + wallHeight + rimSize * 0.5f - 0.004f;
        float inset = 0.008f;
        b.AddBox(new Vector3(top.x + rimSize * 0.5f - inset, ry, 0f), new Vector3(rimSize, rimSize, 2f * (top.y + rimSize)), TrainColor.Beige);
        b.AddBox(new Vector3(-(top.x + rimSize * 0.5f - inset), ry, 0f), new Vector3(rimSize, rimSize, 2f * (top.y + rimSize)), TrainColor.Beige);
        b.AddBox(new Vector3(0f, ry, top.y + rimSize * 0.5f - inset), new Vector3(2f * top.x, rimSize, rimSize), TrainColor.Beige);
        b.AddBox(new Vector3(0f, ry, -(top.y + rimSize * 0.5f - inset)), new Vector3(2f * top.x, rimSize, rimSize), TrainColor.Beige);

        // 横向加固条：每 bandSpacing 一条（不含上沿那一条）
        if (bandSpacing > 0.01f)
        {
            for (float h = bandSpacing; h < wallHeight - rimSize; h += bandSpacing)
            {
                Vector2 half = OuterHalfAt(h);
                float t = strapThickness, w = strapWidth * 0.7f;
                b.AddBox(new Vector3(half.x + t * 0.5f, y0 + h, 0f), new Vector3(t, w, 2f * half.y + 2f * t), TrainColor.Beige);
                b.AddBox(new Vector3(-(half.x + t * 0.5f), y0 + h, 0f), new Vector3(t, w, 2f * half.y + 2f * t), TrainColor.Beige);
                b.AddBox(new Vector3(0f, y0 + h, half.y + t * 0.5f), new Vector3(2f * half.x, w, t), TrainColor.Beige);
                b.AddBox(new Vector3(0f, y0 + h, -(half.y + t * 0.5f)), new Vector3(2f * half.x, w, t), TrainColor.Beige);
            }
        }

        // 长边（±X 两侧）的斜撑：沿每一段壁面从下到上
        float zStrap = binBottomHalf.y - strapInset;
        for (int k = 0; k < heights.Count - 1; k++)
        {
            float ha = heights[k], hb = heights[k + 1];
            Vector2 a = OuterHalfAt(ha), c = OuterHalfAt(hb);
            foreach (float sx in new[] { -1f, 1f })
            {
                // 壁面在 XY 平面里的外法线
                var n = new Vector3(sx * (hb - ha), -(c.x - a.x), 0f).normalized;
                foreach (float sz in new[] { -1f, 1f })
                {
                    var p0 = new Vector3(sx * a.x, y0 + ha, sz * zStrap) + n * (strapThickness * 0.5f);
                    var p1 = new Vector3(sx * c.x, y0 + hb, sz * zStrap) + n * (strapThickness * 0.5f);
                    b.AddBeam(p0, p1, strapWidth, strapThickness, n, TrainColor.Beige);
                }
            }
        }
    }

    void BuildCouplers(MeshBuilder b)
    {
        float y = WheelCenterY + 0.035f;
        float end = chassisLength * 0.5f;
        void Coupler(float sz)
        {
            b.AddBox(new Vector3(0f, y, sz * (end + 0.02f)), new Vector3(0.03f, 0.025f, 0.05f), TrainColor.Beige);
            b.AddTorus(new Vector3(0f, y, sz * (end + 0.065f)), Vector3.right, 0.025f, 0.008f, 8, 4, TrainColor.Beige);
        }
        if (frontCoupler)
            Coupler(1f);
        if (rearCoupler)
            Coupler(-1f);
    }

    // ---------------------------------------------------------------- 挂点

    [Header("挂点（自动生成）")]
    [Tooltip("乘客位的数量，沿车长均匀分布在车斗内底面上。")]
    [Range(1, 4)] public int seatCount = 3;

    protected override void OnRebuilt()
    {
        if (rail == null)
            return;
        Anchor("CoinPile").localPosition = new Vector3(0f, InnerFloorY, 0f);
        float span = 2f * (binBottomHalf.y - wallThickness) * 0.75f;
        for (int i = 0; i < 4; i++)
        {
            var seat = transform.Find($"Seat_{i}");
            if (i >= seatCount)
            {
                if (seat != null)
                    seat.gameObject.SetActive(false);
                continue;
            }
            seat = Anchor($"Seat_{i}");
            seat.gameObject.SetActive(true);
            float z = seatCount == 1 ? 0f : Mathf.Lerp(-span * 0.5f, span * 0.5f, i / (float)(seatCount - 1));
            seat.localPosition = new Vector3(0f, InnerFloorY, z);
        }

        // 墙高变了，金币堆的形状和容量也跟着变
        var pile = GetComponentInChildren<CoinPileGenerator>(true);
        if (pile != null && pile.wagon == this)
            pile.Rebuild();
    }

    Transform Anchor(string name)
    {
        var t = transform.Find(name);
        if (t == null)
        {
            t = new GameObject(name).transform;
            t.SetParent(transform, false);
        }
        return t;
    }
}
