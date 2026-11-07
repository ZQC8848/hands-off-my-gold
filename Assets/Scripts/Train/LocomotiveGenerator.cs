using UnityEngine;

/// <summary>
/// 程序化蒸汽火车头，按三视图 ~/Assets/generated/CallMeMerlin/orthos/ortho-locomotive.png：
/// 两对大红辐条动轮加连杆、八角锅炉加三道米色箍、漏斗形烟囱、汽包、红色排障器，后部是开放式驾驶室。
///
/// 坐标和车厢一致：原点在轨顶高度，Z 是前进方向（车头朝 +Z），X 是横向。
/// 车轮的横向位置和宽度取自 <see cref="RailSpec"/>，和车厢共用同一套轮轨贴合规则。
///
/// 驾驶室按司机（派对小人，缩放 0.2）的尺寸来定：内部净空由 <see cref="cabInterior"/> 给出，
/// 默认值来自小人动画烘焙后的包围盒再加余量：Idle 含帽子高约 0.52 m、宽约 0.34 m、前后约 0.25 m；
/// Win（双臂举起前伸）前后约 0.34 m，举起的手臂会从侧窗伸出去，这是允许的。
/// 驾驶室地板沉在动轮后方、比走台低，这样整车不会因为要装下小人而变得太高。
/// 生成后会创建子物体 Driver（司机站立点，朝 +Z）和 RearCoupler（后挂钩中心）。
/// </summary>
public class LocomotiveGenerator : ProceduralMesh
{
    public RailSpec rail;

    [Header("动轮")]
    public float wheelRadius = 0.095f;
    [Range(8, 16)] public int wheelSides = 12;
    [Range(4, 12)] public int spokes = 10;
    public float flangeDepth = 0.012f;
    public float flangeWidth = 0.008f;
    [Tooltip("前、后动轮轴的 Z 位置。")]
    public Vector2 axleZ = new(0.20f, -0.03f);

    [Header("锅炉")]
    public float boilerRadius = 0.12f;
    [Tooltip("锅炉中心线离轨顶的高度。")]
    public float boilerCenterY = 0.33f;
    [Tooltip("锅炉前端（烟箱门）的 Z。后端接在驾驶室前墙上。")]
    public float boilerFrontZ = 0.33f;
    public float chimneyZ = 0.24f;
    public float domeZ = 0.06f;

    [Header("走台与车架")]
    [Tooltip("走台（锅炉下方两侧的米色平台）顶面高度，要高过动轮。")]
    public float runningBoardY = 0.215f;
    public float runningBoardHalfWidth = 0.22f;
    [Tooltip("车架前端（排障器后面）的 Z。")]
    public float frameFrontZ = 0.37f;

    [Header("驾驶室（按司机尺寸）")]
    [Tooltip("驾驶室内部净空：宽（X）、高（Y，从地板到顶棚）、深（Z）。")]
    public Vector3 cabInterior = new(0.38f, 0.57f, 0.36f);
    [Tooltip("驾驶室地板顶面离轨顶的高度。")]
    public float cabFloorY = 0.10f;
    public float cabWall = 0.025f;
    [Tooltip("侧窗下沿离地板的高度。司机胸口以上从窗口露出来。")]
    public float windowSill = 0.22f;
    [Tooltip("顶棚横梁的高度。")]
    public float headerHeight = 0.07f;
    public float roofOverhang = 0.035f;
    public float roofRise = 0.04f;
    [Tooltip("司机站立点相对驾驶室地板中心的偏移。小人的 Win 动作双臂往前伸，所以站位往后挪一点；抬高 1.3 cm 是因为鞋底在原点以下。")]
    public Vector3 driverOffset = new(0f, 0.013f, -0.04f);

    // ---------------------------------------------------------------- 尺寸

    float CabFrontZ => axleZ.y - wheelRadius - 0.025f;           // 驾驶室前墙内表面
    float CabRearZ => CabFrontZ - cabInterior.z;                  // 驾驶室后沿（敞开）
    float CabHalfX => cabInterior.x * 0.5f;                       // 内表面半宽
    float CeilingY => cabFloorY + cabInterior.y;                  // 顶棚下表面
    float CouplerY => 0.12f;                                       // 和车厢挂钩同高（车厢 WheelCenterY + 0.035）

    /// <summary>驾驶室内部净空（局部坐标）。司机的包围盒应该在它里面（窗口处手臂伸出去不算）。</summary>
    public Bounds CabInteriorBounds => new(
        new Vector3(0f, cabFloorY + cabInterior.y * 0.5f, (CabFrontZ + CabRearZ) * 0.5f),
        cabInterior);

    // ---------------------------------------------------------------- 生成

    protected override void Build(MeshBuilder b)
    {
        if (rail == null)
            return;
        BuildWheels(b);
        BuildFrame(b);
        BuildBoiler(b);
        BuildFront(b);
        BuildCab(b);
        BuildCoupler(b);
    }

    float WheelX => rail.gauge * 0.5f;                            // 踏面中心 = 钢轨中心线
    float OuterFaceX => WheelX + rail.railHeadWidth * 0.5f;       // 车轮外侧面

    void BuildWheels(MeshBuilder b)
    {
        float y = wheelRadius, tread = rail.railHeadWidth;
        float crank = wheelRadius * 0.45f;
        foreach (float z in new[] { axleZ.x, axleZ.y })
        {
            foreach (float sx in new[] { -1f, 1f })
            {
                var c = new Vector3(sx * WheelX, y, z);
                // 米色轮箍 + 暗红轮心 + 红色辐条 + 米色八角轮毂
                b.AddLathe(c, Vector3.right * sx, new[]
                {
                    new Vector2(wheelRadius * 0.80f, tread * 0.5f), new Vector2(wheelRadius, tread * 0.5f),
                    new Vector2(wheelRadius, -tread * 0.5f), new Vector2(wheelRadius * 0.80f, -tread * 0.5f),
                }, new[] { TrainColor.Beige, TrainColor.Beige, TrainColor.Beige }, wheelSides, 90f);
                b.AddCylinder(c - Vector3.right * sx * 0.003f, Vector3.right, wheelRadius * 0.80f, tread - 0.006f, wheelSides, TrainColor.DarkRed, 90f);
                Vector3 face = c + Vector3.right * sx * (tread * 0.5f - 0.004f);
                for (int i = 0; i < spokes; i++)
                {
                    float a = (i + 0.5f) * Mathf.PI * 2f / spokes;
                    var dir = new Vector3(0f, Mathf.Cos(a), Mathf.Sin(a));
                    // 辐条外表面比轮箍外侧面缩进 1 mm，伸进轮箍的那一截不会和轮箍端面重合
                    Vector3 sf = face - Vector3.right * sx * 0.001f;
                    b.AddBeam(sf + dir * wheelRadius * 0.2f, sf + dir * wheelRadius * 0.81f,
                        wheelRadius * 0.16f, 0.008f, Vector3.right * sx, TrainColor.RedBrown);
                }
                b.AddCylinder(face, Vector3.right, wheelRadius * 0.26f, 0.016f, 8, TrainColor.Beige, 22.5f);
                // 轮缘在钢轨内侧
                float fx = sx * (WheelX - tread * 0.5f - flangeWidth * 0.5f);
                b.AddCylinder(new Vector3(fx, y, z), Vector3.right, wheelRadius + flangeDepth, flangeWidth, wheelSides, TrainColor.RailGrey, 90f);
                // 曲柄销（两轮相位相同，连杆保持水平）
                b.AddCylinder(new Vector3(sx * (OuterFaceX + 0.012f), y, z + crank), Vector3.right, 0.016f, 0.02f, 8, TrainColor.Beige, 22.5f);
            }
            b.AddCylinder(new Vector3(0f, y, z), Vector3.right, 0.014f, rail.gauge, 6, TrainColor.RailGrey);
        }
        // 连杆：连接两个曲柄销
        foreach (float sx in new[] { -1f, 1f })
        {
            float x = sx * (OuterFaceX + 0.024f);
            b.AddBox(new Vector3(x, y, (axleZ.x + axleZ.y) * 0.5f + crank),
                new Vector3(0.008f, 0.016f, axleZ.x - axleZ.y + 0.04f), TrainColor.Beige);
            // 汽缸：动轮前方的八角筒
            float cz = axleZ.x + wheelRadius + 0.045f;
            b.AddCylinder(new Vector3(sx * (OuterFaceX + 0.01f), y + 0.035f, cz), Vector3.forward, 0.038f, 0.07f, 8, TrainColor.Beige, 22.5f);
            b.AddCylinder(new Vector3(sx * (OuterFaceX + 0.01f), y + 0.035f, cz), Vector3.forward, 0.042f, 0.012f, 8, TrainColor.Slate, 22.5f);
        }
    }

    void BuildFrame(MeshBuilder b)
    {
        // 车架夹在两侧轮缘之间，留 1 cm 间隙
        float width = 2f * (WheelX - rail.railHeadWidth * 0.5f - flangeWidth - 0.01f);
        // 车架只铺到驾驶室前墙；驾驶室下面换成一根低梁，顶面贴着地板底面，不会从地板里冒出来
        float cabZ = CabFrontZ + cabWall * 0.5f, rearZ = CabRearZ; // 前端埋进前墙里，端面不和墙面重合
        b.AddBox(new Vector3(0f, 0.105f, (frameFrontZ + cabZ) * 0.5f), new Vector3(width, 0.07f, frameFrontZ - cabZ), TrainColor.Slate);
        float floorBottom = cabFloorY - 0.04f;
        b.AddBox(new Vector3(0f, (0.03f + floorBottom) * 0.5f, (cabZ + rearZ) * 0.5f), new Vector3(width, floorBottom - 0.03f, cabZ - rearZ), TrainColor.Slate);

        // 走台：从驾驶室前墙到车架前端，米色面板 + 下方一道石板灰裙边
        float z0 = CabFrontZ + cabWall * 0.5f, z1 = frameFrontZ; // 同上，从前墙中间开始
        b.AddBox(new Vector3(0f, runningBoardY - 0.01f, (z0 + z1) * 0.5f), new Vector3(runningBoardHalfWidth * 2f, 0.02f, z1 - z0), TrainColor.Beige);
        b.AddBox(new Vector3(0f, runningBoardY - 0.035f, (z0 + z1) * 0.5f), new Vector3(runningBoardHalfWidth * 2f - 0.02f, 0.03f, z1 - z0 - 0.01f), TrainColor.Slate);
        // 锅炉鞍座
        b.AddBox(new Vector3(0f, (runningBoardY + boilerCenterY) * 0.5f, (z0 + boilerFrontZ) * 0.5f),
            new Vector3(boilerRadius * 1.3f, boilerCenterY - runningBoardY, boilerFrontZ - z0 - 0.02f), TrainColor.RailGrey);
    }

    void BuildBoiler(MeshBuilder b)
    {
        float z0 = CabFrontZ - cabWall * 0.5f, z1 = boilerFrontZ;
        var axis = Vector3.forward;
        // 八角锅炉（相位 22.5° 让顶面是平的）
        b.AddCylinder(new Vector3(0f, boilerCenterY, (z0 + z1) * 0.5f), axis, boilerRadius, z1 - z0, 8, TrainColor.Slate, 22.5f);
        // 三道米色箍：前端烟箱一道宽的，中间一道，后端一道
        foreach (var (z, w) in new[] { (z1 - 0.024f, 0.052f), ((z0 + z1) * 0.5f - 0.02f, 0.03f), (z0 + 0.03f, 0.03f) })
            b.AddCylinder(new Vector3(0f, boilerCenterY, z), axis, boilerRadius * 1.07f, w, 8, TrainColor.Beige, 22.5f);

        float top = boilerCenterY + boilerRadius * Mathf.Cos(Mathf.PI / 8f);

        // 烟囱：底座 → 细烟管 → 红箍 → 倒锥（灰）→ 米色冠
        b.AddLathe(new Vector3(0f, top, chimneyZ), Vector3.up, new[]
        {
            new Vector2(0f, 0.33f), new Vector2(0.045f, 0.33f), new Vector2(0.08f, 0.295f), new Vector2(0.08f, 0.28f),
            new Vector2(0.034f, 0.175f), new Vector2(0.046f, 0.175f), new Vector2(0.046f, 0.135f), new Vector2(0.034f, 0.135f),
            new Vector2(0.034f, 0.03f), new Vector2(0.055f, -0.02f), new Vector2(0f, -0.02f),
        }, new[]
        {
            TrainColor.Beige, TrainColor.Beige, TrainColor.Beige, TrainColor.Slate,
            TrainColor.RedBrown, TrainColor.RedBrown, TrainColor.RedBrown, TrainColor.Slate,
            TrainColor.Slate, TrainColor.Slate,
        }, 8, 22.5f);

        // 汽包
        b.AddLathe(new Vector3(0f, top, domeZ), Vector3.up, new[]
        {
            new Vector2(0f, 0.075f), new Vector2(0.03f, 0.075f), new Vector2(0.048f, 0.055f), new Vector2(0.048f, 0.01f),
            new Vector2(0.06f, -0.02f), new Vector2(0f, -0.02f),
        }, new[] { TrainColor.Beige, TrainColor.Beige, TrainColor.Beige, TrainColor.Beige, TrainColor.Beige }, 8, 22.5f);
    }

    void BuildFront(MeshBuilder b)
    {
        float z = boilerFrontZ;
        var axis = Vector3.forward;
        // 烟箱门：米色外圈 → 灰色环 → 米色八角中心
        b.AddCylinder(new Vector3(0f, boilerCenterY, z + 0.006f), axis, boilerRadius * 0.95f, 0.012f, 8, TrainColor.Beige, 22.5f);
        b.AddCylinder(new Vector3(0f, boilerCenterY, z + 0.014f), axis, boilerRadius * 0.72f, 0.012f, 8, TrainColor.RailGrey, 22.5f);
        b.AddCylinder(new Vector3(0f, boilerCenterY, z + 0.024f), axis, boilerRadius * 0.32f, 0.02f, 8, TrainColor.Beige, 22.5f);

        // 缓冲梁和两侧八角缓冲器
        float fz = frameFrontZ;
        b.AddBox(new Vector3(0f, 0.15f, fz + 0.01f), new Vector3(runningBoardHalfWidth * 2f, 0.05f, 0.02f), TrainColor.Slate);
        foreach (float sx in new[] { -1f, 1f })
            b.AddCylinder(new Vector3(sx * 0.165f, 0.19f, fz + 0.025f), axis, 0.035f, 0.03f, 8, TrainColor.Beige, 22.5f);

        // 排障器：暗红楔形底 + 四根红色斜板。正视是上窄下宽的梯形，侧视是斜坡。
        float zt = fz + 0.02f, zb = fz + 0.12f, yt = 0.125f, yb = 0.008f;
        float xt = 0.11f, xb = 0.16f;
        b.AddFrustum(
            new[] { new Vector3(-xb, yb, zt), new Vector3(xb, yb, zt), new Vector3(xb, yb, zb), new Vector3(-xb, yb, zb) },
            new[] { new Vector3(-xt, yt, zt), new Vector3(xt, yt, zt), new Vector3(xt, yt, zt + 0.02f), new Vector3(-xt, yt, zt + 0.02f) },
            TrainColor.DarkRed);
        Vector3 slope = new Vector3(0f, yt - yb, (zt + 0.02f) - zb);
        Vector3 n = Vector3.Cross(slope, Vector3.right).normalized;
        if (n.z < 0f) n = -n;
        for (int i = 0; i < 4; i++)
        {
            float t = (i + 0.5f) / 4f * 2f - 1f;
            var p0 = new Vector3(t * xb * 0.92f, yb + 0.004f, zb - 0.004f) + n * 0.006f;
            var p1 = new Vector3(t * xt * 0.92f, yt, zt + 0.02f) + n * 0.006f;
            b.AddBeam(p0, p1, 0.045f, 0.012f, n, TrainColor.RedBrown); // 顶部间距约 5 cm，宽 4.5 cm 不会互相重叠
        }
        // 排障器顶边
        b.AddBox(new Vector3(0f, yt + 0.006f, zt + 0.015f), new Vector3(xt * 2f + 0.02f, 0.012f, 0.03f), TrainColor.RedBrown); // 从缓冲梁前面开始，底面不和缓冲梁底面重叠
    }

    void BuildCab(MeshBuilder b)
    {
        float hx = CabHalfX, w = cabWall;
        float zf = CabFrontZ, zr = CabRearZ;
        float yf = cabFloorY, yc = CeilingY;
        float y0 = yf - 0.04f;                // 驾驶室外壳底边（地板下面）
        float ys = yf + windowSill;           // 侧窗下沿
        float yh = yc;                        // 顶棚横梁下沿 = 窗口上沿
        float yTop = yc + headerHeight;       // 墙顶

        // 地板
        b.AddBox(new Vector3(0f, yf - 0.02f, (zf + zr) * 0.5f), new Vector3(2f * hx, 0.04f, zf - zr), TrainColor.Slate);

        // 侧墙：下半是米色框 + 石板灰嵌板，上半是窗框（前后立柱 + 顶梁），后部敞开
        float post = 0.045f;
        foreach (float sx in new[] { -1f, 1f })
        {
            float x = sx * (hx + w * 0.5f);
            b.AddBox(new Vector3(x, (y0 + ys) * 0.5f, (zf + w + zr) * 0.5f), new Vector3(w, ys - y0, zf + w - zr), TrainColor.Beige);
            b.AddBox(new Vector3(x + sx * w * 0.5f, (y0 + ys) * 0.5f + 0.005f, (zf + zr) * 0.5f + 0.005f),
                new Vector3(0.006f, (ys - y0) * 0.55f, (zf - zr) * 0.6f), TrainColor.Slate);
            b.AddBox(new Vector3(x, (ys + yh) * 0.5f, zf + w - post * 0.5f), new Vector3(w, yh - ys, post), TrainColor.Beige);
            b.AddBox(new Vector3(x, (ys + yh) * 0.5f, zr + post * 0.5f), new Vector3(w, yh - ys, post), TrainColor.Beige);
            b.AddBox(new Vector3(x, (yh + yTop) * 0.5f, (zf + w + zr) * 0.5f), new Vector3(w, yTop - yh, zf + w - zr), TrainColor.Beige);
            // 窗台
            b.AddBox(new Vector3(x + sx * 0.004f, ys, (zf + zr) * 0.5f), new Vector3(w + 0.012f, 0.014f, zf - zr + 0.01f), TrainColor.Beige);
        }

        // 前墙：只到锅炉顶的高度（挡住锅炉后端），上面整个敞开，司机往前看没有遮挡；两根角柱撑住屋顶
        // 前墙只在两侧墙之间（宽 2·hx），不和侧墙的转角重叠
        float zfw = zf + w * 0.5f, W = 2f * (hx + w), Wf = 2f * hx;
        float wallTop = boilerCenterY + boilerRadius;
        b.AddBox(new Vector3(0f, (y0 + wallTop) * 0.5f, zfw), new Vector3(Wf, wallTop - y0, w), TrainColor.Beige);
        b.AddBox(new Vector3(0f, wallTop, zfw), new Vector3(Wf - 0.002f, 0.014f, w + 0.012f), TrainColor.Beige);
        float fp = post - w; // 角柱：侧墙前立柱往里补一截，合起来宽 post
        foreach (float sx in new[] { -1f, 1f })
            b.AddBox(new Vector3(sx * (hx - fp * 0.5f), (wallTop + yh) * 0.5f, zfw), new Vector3(fp, yh - wallTop, w), TrainColor.Beige);
        b.AddBox(new Vector3(0f, (yh + yTop) * 0.5f, zfw), new Vector3(Wf, yTop - yh, w), TrainColor.Beige);

        // 顶棚（内表面）和红色坡屋顶
        b.AddBox(new Vector3(0f, yTop - 0.008f, (zf + zr) * 0.5f), new Vector3(2f * hx, 0.016f, zf - zr), TrainColor.Beige); // 夹在墙之间，不和墙顶重叠
        float rx = hx + w + roofOverhang, rz0 = zr - roofOverhang, rz1 = zf + w + roofOverhang;
        float ry = yTop, eave = 0.025f;
        b.AddFrustum(
            new[] { new Vector3(-rx, ry, rz0), new Vector3(rx, ry, rz0), new Vector3(rx, ry, rz1), new Vector3(-rx, ry, rz1) },
            new[] { new Vector3(-rx, ry + eave, rz0), new Vector3(rx, ry + eave, rz0), new Vector3(rx, ry + eave, rz1), new Vector3(-rx, ry + eave, rz1) },
            TrainColor.RedBrown);
        b.AddFrustum(
            new[] { new Vector3(-rx, ry + eave, rz0), new Vector3(rx, ry + eave, rz0), new Vector3(rx, ry + eave, rz1), new Vector3(-rx, ry + eave, rz1) },
            new[] { new Vector3(-rx * 0.15f, ry + eave + roofRise, rz0 + 0.01f), new Vector3(rx * 0.15f, ry + eave + roofRise, rz0 + 0.01f),
                    new Vector3(rx * 0.15f, ry + eave + roofRise, rz1 - 0.01f), new Vector3(-rx * 0.15f, ry + eave + roofRise, rz1 - 0.01f) },
            TrainColor.RedBrown);

        // 后部敞开，只在底边加一道米色挡板，方便从后面看到司机
        // 挡板坐在地板上面（不和地板的底面、后端面重合），两端夹在侧墙之间
        b.AddBox(new Vector3(0f, yf + 0.015f, zr + 0.01f), new Vector3(2f * hx, 0.03f, 0.02f), TrainColor.Beige);
    }

    void BuildCoupler(MeshBuilder b)
    {
        float z = CabRearZ - 0.02f;
        // 车钩杆从驾驶室后端面伸出（以前接在车架末端，车架现在不再穿过驾驶室）
        b.AddBox(new Vector3(0f, CouplerY, z), new Vector3(0.03f, 0.025f, 0.06f), TrainColor.Beige); // 后端埋在挡板里
        b.AddTorus(new Vector3(0f, CouplerY, z - 0.07f), Vector3.right, 0.025f, 0.008f, 8, 4, TrainColor.Beige);
    }

    // ---------------------------------------------------------------- 挂点

    protected override void OnRebuilt()
    {
        if (rail == null)
            return;
        Anchor("Driver").localPosition = new Vector3(0f, cabFloorY, (CabFrontZ + CabRearZ) * 0.5f) + driverOffset;
        Anchor("RearCoupler").localPosition = new Vector3(0f, CouplerY, CabRearZ - 0.09f);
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
