using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 夜市里的道具，全部按尺寸程序化生成（用户 2026-11-12：替换家具的模型都要能按实际尺寸调整，商人的桌子除外）。
/// 每个函数往 MeshBuilder 里加一件东西：原点在占地中心、地面高度，x 是宽、z 是深、y 朝上。
/// 替身（摊位、货箱、毯子货堆、木桶、木箱）保证把 w × d × h 的盒子整个盖住，随机只在这个前提下做；
/// 随机数由调用方给（用家具自己的标识做种子，同一件家具每次生成的样子一样）。
/// 造型参考 Docs/art-pipeline/shop-furniture-standins.png 和 shop-fence-lights-portal.png。
/// </summary>
public static class ShopProps
{
    const TrainColor Wood = TrainColor.Wood, Dark = TrainColor.DarkWood;

    // ---------------------------------------------------------------- 一个木箱

    /// <summary>一个木箱：箱体，四条竖边和上下边框颜色深一点，正面和背面各一根斜撑。center 是箱子中心。</summary>
    public static void Crate(MeshBuilder b, Vector3 center, Vector3 size, float yawDeg)
    {
        var rot = Quaternion.Euler(0f, yawDeg, 0f);
        b.AddBox(center, size, rot, Wood);
        float t = Mathf.Clamp(Mathf.Min(size.x, Mathf.Min(size.y, size.z)) * 0.12f, 0.02f, 0.05f), o = 0.006f;
        Vector3 h = size * 0.5f;
        Vector3 L(float x, float y, float z) => center + rot * new Vector3(x, y, z);
        foreach (float sz in new[] { -1f, 1f })
        {
            float z = sz * (h.z + o * 0.5f);
            Vector3 n = rot * new Vector3(0f, 0f, sz);
            // 边框
            b.AddBeam(L(-h.x + t * 0.5f, -h.y, z), L(-h.x + t * 0.5f, h.y, z), t, o, n, Dark);
            b.AddBeam(L(h.x - t * 0.5f, -h.y, z), L(h.x - t * 0.5f, h.y, z), t, o, n, Dark);
            b.AddBeam(L(-h.x, h.y - t * 0.5f, z), L(h.x, h.y - t * 0.5f, z), t, o, n, Dark);
            b.AddBeam(L(-h.x, -h.y + t * 0.5f, z), L(h.x, -h.y + t * 0.5f, z), t, o, n, Dark);
            // 斜撑
            b.AddBeam(L(-h.x + t, -h.y + t, z), L(h.x - t, h.y - t, z), t, o, n, Dark);
        }
    }

    // ---------------------------------------------------------------- 替身

    /// <summary>
    /// 一堆木箱，盖住 w × h × d。单个木箱边长不超过 maxEdge：大件按占地分成几列，每列从地面摞到 h 以上；
    /// 大小、位置、朝向都带一点随机，不摆整齐，总体允许比盒子大出 slack。
    /// neat = true（柜子）时摞得整齐一些：不转角度，顶面齐平。
    /// </summary>
    public static void Crates(MeshBuilder b, float w, float h, float d, System.Random rng, bool neat, float maxEdge = 0.6f, float slack = 0.1f)
    {
        float R(float a, float c) => a + (float)rng.NextDouble() * (c - a);
        int nx = Mathf.Max(1, Mathf.CeilToInt(w / maxEdge)), nz = Mathf.Max(1, Mathf.CeilToInt(d / maxEdge));
        float cw = w / nx, cd = d / nz;
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            float cx = -w * 0.5f + (i + 0.5f) * cw, cz = -d * 0.5f + (j + 0.5f) * cd;
            // 这一列要摞到多高：正好到 h（整齐），或者高出一点（随意）
            float colH = neat ? h : h + R(0f, slack);
            int layers = Mathf.Max(1, Mathf.CeilToInt(colH / maxEdge));
            float y = 0f;
            for (int k = 0; k < layers; k++)
            {
                float lh = colH / layers * (k == layers - 1 || neat ? 1f : R(0.9f, 1.1f));
                if (k == layers - 1) lh = colH - y;
                // 每个箱子至少盖住自己那一格；随意摆的时候再大一点、转一点
                float grow = neat ? 0f : R(0f, slack * 0.6f);
                float yaw = neat ? 0f : R(-9f, 9f) * (k == 0 ? 0.4f : 1f);
                var size = new Vector3(cw + grow, lh, cd + grow);
                // 转了角度的箱子要放大一点才盖得住原来那一格
                if (yaw != 0f)
                {
                    float c = Mathf.Abs(Mathf.Cos(yaw * Mathf.Deg2Rad)), s = Mathf.Abs(Mathf.Sin(yaw * Mathf.Deg2Rad));
                    size.x = (cw * c + cd * s) / Mathf.Max(0.01f, c * c - s * s) * c + grow;
                    size.z = (cd * c + cw * s) / Mathf.Max(0.01f, c * c - s * s) * c + grow;
                    size.x = Mathf.Min(size.x, cw + slack); size.z = Mathf.Min(size.z, cd + slack);
                    if (size.x < cw * (c + s) || size.z < cd * (c + s)) yaw = 0f;   // 放大到上限还盖不住就不转了
                    if (yaw == 0f) { size.x = cw + grow; size.z = cd + grow; }
                }
                Crate(b, new Vector3(cx, y + lh * 0.5f, cz), size, yaw);
                y += lh;
            }
        }
    }

    /// <summary>
    /// 摊位：一个盖住 w × h × d 的木板箱体当柜台，台面略出檐；后半边有布篷（两根后柱、两根中柱，篷顶高 awningTop，前低后高）。
    /// 木板条的数量随宽度增减。h 已经比篷顶高的话不搭篷。返回挂灯笼的位置（篷的前沿正中下面）。
    /// </summary>
    public static Vector3 Stall(MeshBuilder b, float w, float h, float d, System.Random rng, float awningTop = 2.05f)
    {
        b.AddBox(new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), Wood);
        // 四周的竖板缝：每块板宽约 0.2 米
        const float o = 0.005f;
        int nw = Mathf.Max(1, Mathf.RoundToInt(w / 0.2f)), nd = Mathf.Max(1, Mathf.RoundToInt(d / 0.2f));
        for (int i = 0; i <= nw; i++)
        {
            float x = -w * 0.5f + w * i / nw;
            foreach (float sz in new[] { -1f, 1f })
                b.AddBox(new Vector3(Mathf.Clamp(x, -w * 0.5f + 0.01f, w * 0.5f - 0.01f), h * 0.5f, sz * (d * 0.5f + o * 0.5f)), new Vector3(0.02f, h, o), Dark);
        }
        for (int j = 0; j <= nd; j++)
        {
            float z = -d * 0.5f + d * j / nd;
            foreach (float sx in new[] { -1f, 1f })
                b.AddBox(new Vector3(sx * (w * 0.5f + o * 0.5f), h * 0.5f, Mathf.Clamp(z, -d * 0.5f + 0.01f, d * 0.5f - 0.01f)), new Vector3(o, h, 0.02f), Dark);
        }
        // 台面
        b.AddBox(new Vector3(0f, h + 0.015f, 0f), new Vector3(w + 0.04f, 0.03f, d + 0.04f), Dark);
        Vector3 lantern = new Vector3(0f, h + 0.55f, 0f);
        if (h > awningTop - 0.7f)
            return lantern;
        // 布篷：只盖后半边（z 负的一侧是后面），前沿低一点
        float post = 0.05f, back = -d * 0.5f + post * 0.5f, front = 0f, yBack = awningTop, yFront = awningTop - 0.22f;
        foreach (float sx in new[] { -1f, 1f })
        {
            float x = sx * (w * 0.5f - post * 0.5f);
            b.AddBox(new Vector3(x, (h + yBack) * 0.5f, back), new Vector3(post, yBack - h, post), Dark);
            b.AddBox(new Vector3(x, (h + yFront) * 0.5f, front), new Vector3(post, yFront - h, post), Dark);
        }
        // 篷布：沿宽度分成几条，红白相间；前沿垂下一小截
        int stripes = Mathf.Max(3, Mathf.RoundToInt(w / 0.28f) | 1);
        float sw = (w + 0.12f) / stripes;
        for (int i = 0; i < stripes; i++)
        {
            float x0 = -w * 0.5f - 0.06f + i * sw, x1 = x0 + sw;
            var col = i % 2 == 0 ? TrainColor.Cloth : TrainColor.Beige;
            Vector3 a = new(x0, yBack + 0.03f, back - 0.06f), c = new(x1, yBack + 0.03f, back - 0.06f);
            Vector3 e = new(x0, yFront + 0.03f, front + 0.1f), f = new(x1, yFront + 0.03f, front + 0.1f);
            b.AddQuad(a, c, f, e, Vector3.up, col);
            b.AddQuad(a, c, f, e, Vector3.down, col);
            float drop = 0.08f + (i % 2) * 0.03f;
            Vector3 g = e + Vector3.down * drop, k = f + Vector3.down * drop;
            b.AddQuad(e, f, k, g, Vector3.forward, col);
            b.AddQuad(e, f, k, g, Vector3.back, col);
        }
        return new Vector3(0f, yFront - 0.22f, front + 0.06f);
    }

    /// <summary>
    /// 铺着毯子的货堆，盖住 w × h × d：顶面是高低不平的一片（不低于 h），四边垂到地面，垂下来的部分略往外撇。
    /// 毯子按格子分成几种颜色的大块。
    /// </summary>
    public static void BlanketPile(MeshBuilder b, float w, float h, float d, System.Random rng)
    {
        float R(float a, float c) => a + (float)rng.NextDouble() * (c - a);
        int nx = Mathf.Clamp(Mathf.RoundToInt(w / 0.35f), 2, 6), nz = Mathf.Clamp(Mathf.RoundToInt(d / 0.35f), 2, 6);
        var top = new Vector3[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++)
        for (int j = 0; j <= nz; j++)
        {
            bool edge = i == 0 || j == 0 || i == nx || j == nz;
            top[i, j] = new Vector3(-w * 0.5f + w * i / nx, edge ? h + 0.01f : h + R(0.02f, 0.14f), -d * 0.5f + d * j / nz);
        }
        var cols = new[] { TrainColor.Cloth, TrainColor.Beige, TrainColor.Olive, TrainColor.RedBrown, TrainColor.Gold };
        TrainColor Col(int i, int j) => cols[(i * 2 + j * 3 + (i + j) / 2) % cols.Length];
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            // 每格两个三角形（四个点不共面）
            var col = Col(i, j);
            b.AddFace(new[] { top[i, j], top[i + 1, j], top[i + 1, j + 1] }, Vector3.up, col);
            b.AddFace(new[] { top[i, j], top[i + 1, j + 1], top[i, j + 1] }, Vector3.up, col);
        }
        // 四边垂下来的裙摆
        const float flare = 0.05f, hem = 0.02f;
        void Skirt(Vector3 a, Vector3 c, Vector3 outward, TrainColor col)
        {
            Vector3 a2 = new Vector3(a.x, hem, a.z) + outward * flare, c2 = new Vector3(c.x, hem, c.z) + outward * flare;
            b.AddQuad(a, c, c2, a2, outward, col);
        }
        for (int i = 0; i < nx; i++)
        {
            Skirt(top[i, 0], top[i + 1, 0], Vector3.back, Col(i, 0));
            Skirt(top[i, nz], top[i + 1, nz], Vector3.forward, Col(i, nz - 1));
        }
        for (int j = 0; j < nz; j++)
        {
            Skirt(top[0, j], top[0, j + 1], Vector3.left, Col(0, j));
            Skirt(top[nx, j], top[nx, j + 1], Vector3.right, Col(nx - 1, j));
        }
        // 四个角补上（裙摆往外撇之后角上会开口）
        foreach (var (i, j, o1, o2) in new[] { (0, 0, Vector3.left, Vector3.back), (nx, 0, Vector3.right, Vector3.back), (0, nz, Vector3.left, Vector3.forward), (nx, nz, Vector3.right, Vector3.forward) })
        {
            Vector3 t = top[i, j], p1 = new Vector3(t.x, hem, t.z) + o1 * flare, p2 = new Vector3(t.x, hem, t.z) + o2 * flare;
            b.AddFace(new[] { t, p1, p2 }, (o1 + o2).normalized, Col(Mathf.Min(i, nx - 1), Mathf.Min(j, nz - 1)));
        }
    }

    /// <summary>一个木桶：中间鼓、两头收，上下各一道铁箍。center 是底面中心。</summary>
    public static void Barrel(MeshBuilder b, Vector3 center, float radius, float height)
    {
        float r0 = radius * 0.82f, r1 = radius, hb = height * 0.14f;
        var profile = new List<Vector2>
        {
            new(0f, height), new(r0, height), new(r0 * 1.04f, height - hb), new(r1, height * 0.5f), new(r0 * 1.04f, hb), new(r0, 0f), new(0f, 0f),
        };
        var colors = new[] { Dark, TrainColor.Iron, Wood, Wood, TrainColor.Iron, Dark };
        b.AddLathe(center, Vector3.up, profile, colors, 10);
    }

    /// <summary>
    /// 木桶，盖住 w × h × d（椅子）。桶是圆的，所以直径取这一段占地的对角线，比椅子略大。
    /// 长的（长凳）沿长边排成一排，个数按长度算，高矮略有不同，最高的不低于 h。
    /// </summary>
    public static void Barrels(MeshBuilder b, float w, float h, float d, System.Random rng)
    {
        float R(float a, float c) => a + (float)rng.NextDouble() * (c - a);
        bool alongX = w >= d;
        float longSide = alongX ? w : d, shortSide = alongX ? d : w;
        int n = Mathf.Max(1, Mathf.RoundToInt(longSide / Mathf.Max(0.3f, shortSide * 1.15f)));
        float seg = longSide / n, radius = 0.5f * Mathf.Sqrt(seg * seg + shortSide * shortSide);
        for (int i = 0; i < n; i++)
        {
            float along = -longSide * 0.5f + (i + 0.5f) * seg;
            float height = h + R(0f, 0.08f);
            Barrel(b, alongX ? new Vector3(along, 0f, 0f) : new Vector3(0f, 0f, along), radius, height);
        }
    }

    // ---------------------------------------------------------------- 栅栏、灯笼、火把

    /// <summary>
    /// 一段栅栏，从 a 到 c（地面上的两点）：矮柱隔 postSpacing 一根、两道横栏；两头是高柱（挂灯笼绳用，高 tallHeight）。
    /// 返回两头高柱顶上挂绳子的点。
    /// </summary>
    public static (Vector3 from, Vector3 to) Fence(MeshBuilder b, Vector3 a, Vector3 c, float height = 0.95f, float tallHeight = 2.15f, float postSpacing = 1.1f)
    {
        Vector3 dir = c - a;
        float len = dir.magnitude;
        if (len < 0.05f)
            return (a, c);
        dir /= len;
        Vector3 n = Vector3.Cross(Vector3.up, dir);
        var rot = Quaternion.LookRotation(dir, Vector3.up);
        int posts = Mathf.Max(1, Mathf.RoundToInt(len / postSpacing));
        for (int i = 1; i < posts; i++)
            b.AddBox(a + dir * (len * i / posts) + Vector3.up * (height * 0.5f), new Vector3(0.07f, height, 0.07f), rot, Wood);
        foreach (float y in new[] { height * 0.42f, height * 0.82f })
            b.AddBeam(a + Vector3.up * y, c + Vector3.up * y, 0.08f, 0.03f, n, Dark);
        foreach (var p in new[] { a, c })
        {
            b.AddBox(p + Vector3.up * (tallHeight * 0.5f), new Vector3(0.11f, tallHeight, 0.11f), rot, Dark);
            b.AddBox(p + Vector3.up * (tallHeight + 0.03f), new Vector3(0.15f, 0.06f, 0.15f), rot, Wood);
        }
        return (a + Vector3.up * (tallHeight - 0.08f), c + Vector3.up * (tallHeight - 0.08f));
    }

    /// <summary>两点之间一根下垂的绳子（几段直的拼成），返回绳子上均匀分布的 lanterns 个挂点。</summary>
    public static List<Vector3> Rope(MeshBuilder b, Vector3 from, Vector3 to, int lanterns, float sag = 0.28f)
    {
        var hang = new List<Vector3>();
        int segs = Mathf.Max(4, lanterns * 2 + 2);
        Vector3 Prev(int i)
        {
            float t = i / (float)segs;
            return Vector3.Lerp(from, to, t) + Vector3.down * (sag * 4f * t * (1f - t));
        }
        Vector3 n = Vector3.Cross(Vector3.up, (to - from).normalized);
        for (int i = 0; i < segs; i++)
            b.AddBeam(Prev(i), Prev(i + 1), 0.02f, 0.02f, n, TrainColor.RedBrown);
        for (int k = 1; k <= lanterns; k++)
        {
            float t = k / (float)(lanterns + 1);
            hang.Add(Vector3.Lerp(from, to, t) + Vector3.down * (sag * 4f * t * (1f - t)));
        }
        return hang;
    }

    /// <summary>一盏纸灯笼的灯身（发光的部分，用不受光照的材质）。top 是挂点。</summary>
    public static void LanternGlow(MeshBuilder b, Vector3 top, float size = 0.13f)
    {
        var profile = new List<Vector2>
        {
            new(0f, 0f), new(size * 0.35f, 0f), new(size * 0.5f, -size * 0.3f), new(size * 0.5f, -size * 0.9f), new(size * 0.35f, -size * 1.2f), new(0f, -size * 1.2f),
        };
        var colors = new[] { TrainColor.Lantern, TrainColor.Lantern, TrainColor.Lantern, TrainColor.Lantern, TrainColor.Lantern };
        b.AddLathe(top + Vector3.down * 0.05f, Vector3.up, profile, colors, 8);
    }

    /// <summary>灯笼上下的盖子和吊绳（受光照的部分）。</summary>
    public static void LanternCaps(MeshBuilder b, Vector3 top, float size = 0.13f)
    {
        b.AddBox(top + Vector3.down * 0.025f, new Vector3(0.012f, 0.05f, 0.012f), TrainColor.RedBrown);
        b.AddCylinder(top + Vector3.down * 0.05f, Vector3.up, size * 0.38f, 0.02f, 8, Dark);
        b.AddCylinder(top + Vector3.down * (0.05f + size * 1.2f), Vector3.up, size * 0.38f, 0.02f, 8, Dark);
    }

    /// <summary>火把的杆和火盆（受光照的部分）。foot 在地面上，返回火焰的位置。</summary>
    public static Vector3 TorchPole(MeshBuilder b, Vector3 foot, float height = 1.75f)
    {
        b.AddCylinder(foot + Vector3.up * (height * 0.5f), Vector3.up, 0.028f, height, 6, Dark);
        b.AddCylinder(foot + Vector3.up * (height * 0.72f), Vector3.up, 0.036f, 0.12f, 6, TrainColor.Beige);
        var cup = new List<Vector2> { new(0f, 0.16f), new(0.1f, 0.16f), new(0.05f, 0f), new(0f, 0f) };
        b.AddLathe(foot + Vector3.up * height, Vector3.up, cup, new[] { TrainColor.Lantern, TrainColor.Wood, TrainColor.DarkWood }, 6);
        return foot + Vector3.up * (height + 0.16f);
    }

    /// <summary>低多边形的火焰（发光的部分）：下面宽上面尖的两层棱锥。</summary>
    public static void Flame(MeshBuilder b, Vector3 at, float size = 0.2f)
    {
        var outer = new List<Vector2> { new(0f, size * 1.5f), new(size * 0.42f, size * 0.45f), new(size * 0.3f, 0f), new(0f, 0f) };
        b.AddLathe(at, Vector3.up, outer, new[] { TrainColor.Gold, TrainColor.Lantern, TrainColor.Lantern }, 5);
    }

    // ---------------------------------------------------------------- 传送门、商人的桌子

    /// <summary>
    /// 传送门的门框：两根木柱立在石头底座上，上面一根出头的横梁。原点在门洞底边正中，门洞宽 width、高 height，门面朝 z。
    /// 门洞里的那一面由调用方另外放。
    /// </summary>
    public static void PortalFrame(MeshBuilder b, float width = 0.95f, float height = 2.05f)
    {
        const float post = 0.14f, baseH = 0.38f;
        foreach (float sx in new[] { -1f, 1f })
        {
            float x = sx * (width * 0.5f + post * 0.5f);
            b.AddBox(new Vector3(x, baseH * 0.5f, 0f), new Vector3(post + 0.1f, baseH, post + 0.12f), TrainColor.Beige);
            b.AddBox(new Vector3(x, baseH + 0.04f, 0f), new Vector3(post + 0.05f, 0.08f, post + 0.06f), TrainColor.White);
            b.AddBox(new Vector3(x, (baseH + height) * 0.5f, 0f), new Vector3(post, height - baseH, post), Wood);
            // 斜撑
            b.AddBeam(new Vector3(x - sx * post * 0.5f, height - 0.28f, 0f), new Vector3(x - sx * (post * 0.5f + 0.2f), height, 0f), 0.08f, 0.1f, Vector3.forward, Dark);
        }
        b.AddBox(new Vector3(0f, height + 0.08f, 0f), new Vector3(width + post * 2f + 0.3f, 0.16f, post + 0.06f), Dark);
        b.AddBox(new Vector3(0f, height + 0.18f, 0f), new Vector3(width + post * 2f + 0.4f, 0.05f, post + 0.12f), Wood);
    }

    /// <summary>
    /// 商人的小宝箱（大小固定，玩具尺度）：箱体、掀开的盖子、里面一堆金币。原点在箱底中心，箱子正面朝 +z。
    /// 商人没有自己的桌子，直接站在那张大桌子（摊位）上，宝箱放在他旁边（用户 2026-11-12）。
    /// </summary>
    public static void MerchantChest(MeshBuilder b)
    {
        Vector3 size = new Vector3(0.17f, 0.085f, 0.115f);
        b.AddBox(new Vector3(0f, size.y * 0.5f, 0f), size, TrainColor.DarkRed);
        // 包边和锁扣
        foreach (float sx in new[] { -1f, 1f })
            b.AddBox(new Vector3(sx * (size.x * 0.5f - 0.012f), size.y * 0.5f, 0f), new Vector3(0.02f, size.y + 0.004f, size.z + 0.006f), TrainColor.Gold);
        b.AddBox(new Vector3(0f, size.y * 0.72f, size.z * 0.5f + 0.004f), new Vector3(0.03f, 0.035f, 0.008f), TrainColor.Gold);
        // 掀开的盖子（向后仰）
        b.AddBox(new Vector3(0f, size.y + 0.05f, -size.z * 0.5f - 0.012f), new Vector3(size.x, 0.1f, 0.03f), Quaternion.Euler(-20f, 0f, 0f), TrainColor.DarkRed);
        b.AddBox(new Vector3(0f, size.y + 0.05f, -size.z * 0.5f + 0.004f), new Vector3(size.x - 0.03f, 0.085f, 0.006f), Quaternion.Euler(-20f, 0f, 0f), TrainColor.DarkGold);
        // 金币
        b.AddBox(new Vector3(0f, size.y + 0.004f, 0f), new Vector3(size.x - 0.03f, 0.014f, size.z - 0.03f), TrainColor.Gold);
        b.AddCylinder(new Vector3(-0.03f, size.y + 0.018f, 0.01f), Vector3.up, 0.024f, 0.014f, 8, TrainColor.DarkGold);
        b.AddCylinder(new Vector3(0.035f, size.y + 0.016f, -0.012f), Vector3.up, 0.024f, 0.012f, 8, TrainColor.DarkGold);
        b.AddCylinder(new Vector3(0.0f, size.y + 0.028f, 0.0f), new Vector3(0.3f, 1f, 0.1f), 0.024f, 0.01f, 8, TrainColor.Gold);
    }
}
