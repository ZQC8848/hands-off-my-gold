using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 用 Desert Town Environment 素材包在 ArenaRoot 下搭出墙洞外面的沙漠小镇，替换原来的竞技场（NewLevel）。
/// 布局以房间地板中心为原点（ArenaPortal 运行时把 ArenaRoot 对到房间上）：
///   0 到 clearRadius   空地：小人在洞外助跑，ArenaPortal 也会把落在房间范围内的东西藏掉，所以这里只有地面
///   内圈（约 14 m）    一圈正面朝内的房子，留四条街口
///   外圈（约 30 m）    便宜的房子，从街口和屋顶上方露出来
///   沙丘（55 到 120 m） 程序生成的低多边形沙丘，两圈，和岩壁交错
///   远景（约 85 m）    放大的岩壁围一圈，挡住地平线
/// 摆完之后烘焙（见 Bake）：删掉从房间里永远看不到的面，再按材质合并。游戏里用的是烘焙结果 Baked，
/// 摆放用的原件 Source 关掉并标成 EditorOnly。菜单 CallMeMerlin/Desert Town 显示原件 可以切回完整模型看布局。
/// 菜单 CallMeMerlin/Build Desert Town 可以重复执行，每次先删掉旧的 DesertTown 再搭；随机数固定种子，结果可复现。
/// </summary>
public static class DesertTownBuilder
{
    const string Pack = "Assets/Desert Town Environment/PREFABS/";
    const string MatDir = "Assets/Environment/DesertTown";
    const float GroundY = -0.02f;   // 略低于房间地板，ArenaPortal 按"低于地板的是地面"保留它
    const float ClearRadius = 9.5f; // 这个半径内除了地面什么都不放
    const float InnerMin = 14f;
    const float OuterRadius = 30f;
    const float CliffRadius = 85f;
    const float StreetGap = 4.6f, HouseGap = 1.2f;

    static readonly Color Horizon = new Color(0.93f, 0.86f, 0.74f);

    static System.Random _rng;
    static Transform _root, _source;
    static int _tris;

    static float Rand(float a, float b) => a + (float)_rng.NextDouble() * (b - a);
    static T Pick<T>(IList<T> l) => l[_rng.Next(l.Count)];

    [MenuItem("CallMeMerlin/Build Desert Town")]
    public static string Build()
    {
        var portal = Object.FindFirstObjectByType<ArenaPortal>(FindObjectsInactive.Include);
        if (portal == null || portal.arenaRoot == null) return "场景里没有 ArenaPortal";
        var arena = portal.arenaRoot.transform;
        // 摆放按世界坐标的包围盒量尺寸，所以先把 ArenaRoot 摆正。预览对齐（AlignToSnapshot）会把它转一个角度，
        // 带着这个角度重建的话房子的正面对不齐、窗户和屋顶的刷新点也会少（2026-11-12：屋顶从 14 个掉到 7 个）。
        arena.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        _rng = new System.Random(20261111);
        _houses.Clear();
        _tris = 0;

        var old = arena.Find("DesertTown");
        if (old != null) Object.DestroyImmediate(old.gameObject);
        _root = new GameObject("DesertTown").transform;
        _root.SetParent(arena, false);
        _source = new GameObject("Source").transform;
        _source.SetParent(_root, false);

        // 原竞技场留在场景里但关掉，并标成 EditorOnly，不进包。
        var level = arena.Find("NewLevel");
        if (level != null) { level.gameObject.SetActive(false); level.gameObject.tag = "EditorOnly"; }

        Ground();
        var streets = InnerRing();
        CollectSpawns();
        OuterRing();
        Trees(streets);
        Props(streets);
        Scatter();
        Dunes();
        Cliffs();
        Sky(arena);
        string spawns = Spawns(streets);
        string baked = Bake(portal);
        portal.AlignToSnapshot(); // 场景视图里和快照房间的线框对上（运行时还会按真实房间重新摆）

        EditorSceneManager.MarkSceneDirty(arena.gameObject.scene);
        return $"摆放：{_source.GetComponentsInChildren<Renderer>(true).Length + 1} 个渲染器，{_tris} 个三角形\n{spawns}\n{baked}";
    }

    // ───────── 摆放 ─────────

    static Transform Group(string name)
    {
        var t = new GameObject(name).transform;
        t.SetParent(_source, false);
        return t;
    }

    static GameObject Load(string path)
    {
        var p = AssetDatabase.LoadAssetAtPath<GameObject>(Pack + path + ".prefab");
        if (p == null) Debug.LogError("[DesertTown] 找不到 " + path);
        return p;
    }

    static Bounds BoundsOf(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    /// <summary>
    /// 素材包的预制体根节点带着示例场景里的位置，所以按包围盒摆：包围盒底面中心落在 point（ArenaRoot 局部坐标），
    /// 再绕竖轴转 yaw。frontAligned 时改成包围盒正面（+z 面）的中点落在 point，用来把房子正面对齐到圆上。
    /// </summary>
    static GameObject Place(Transform parent, string path, Vector3 point, float yaw, float scale = 1f, bool frontAligned = false, bool shadows = true)
    {
        var prefab = Load(path);
        if (prefab == null) return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.transform.SetPositionAndRotation(Vector3.zero, prefab.transform.rotation);
        go.transform.localScale = prefab.transform.localScale * scale;
        var b = BoundsOf(go);
        var anchor = new Vector3(b.center.x, b.min.y, frontAligned ? b.max.z : b.center.z);
        var rot = Quaternion.Euler(0f, yaw, 0f);
        var world = parent.TransformPoint(point);
        go.transform.SetPositionAndRotation(world - rot * anchor, rot * prefab.transform.rotation);
        float sink = BaseLift(go);
        foreach (var (model, extra) in ExtraSink)
            if (path.EndsWith(model)) sink += extra;
        if (sink > 0f) go.transform.position -= parent.up * sink;
        foreach (var c in go.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(c); // 只用来看
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            if (!shadows) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) _tris += mf.sharedMesh.triangles.Length / 3;
        }
        return go;
    }

    /// <summary>
    /// 这个物体的"主体底面"比它的最低点高多少。有几栋房子（desert_b_04、a_03、c_05、c_01、c_04）和几块大石头的模型
    /// 底下伸出一小块台阶或柱脚，按最低点贴地的话墙脚会悬空 5–55 厘米（2026-11-12 真机上看到房子浮着）。
    /// 从最低点往上每 5 厘米看一次：这个高度以下的顶点占地超过整体的六成，就认为到了主体底面，物体往下沉这么多。
    /// 只管占地 3 米以上的（房子、大石头）；树和仙人掌本来就只有树干着地，找不到这样的高度，不动。
    /// </summary>
    /// <summary>
    /// 个别模型的底边不是平的（是给坡地做的），按主体底面贴地之后高的那一侧还悬着，再多沉一点。
    /// desert_a_03（内圈的白房子）：右侧墙脚和外楼梯比左侧高约 0.3 米（2026-11-12 真机上看到它还浮着）。
    /// </summary>
    static readonly (string model, float extra)[] ExtraSink = { ("SM_building_desert_a_03", 0.3f) };

    static float BaseLift(GameObject go)
    {
        var pts = new List<Vector3>();
        foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            if (mf.sharedMesh != null)
                foreach (var v in mf.sharedMesh.vertices) pts.Add(mf.transform.TransformPoint(v));
        if (pts.Count == 0) return 0f;
        Vector3 min = pts[0], max = pts[0];
        foreach (var q in pts) { min = Vector3.Min(min, q); max = Vector3.Max(max, q); }
        float full = (max.x - min.x) * (max.z - min.z);
        if (Mathf.Max(max.x - min.x, max.z - min.z) < 3f || full <= 0f) return 0f;
        for (float h = 0.05f; h <= 0.801f; h += 0.05f)
        {
            float ax = float.MaxValue, bx = float.MinValue, az = float.MaxValue, bz = float.MinValue;
            foreach (var q in pts)
                if (q.y <= min.y + h) { ax = Mathf.Min(ax, q.x); bx = Mathf.Max(bx, q.x); az = Mathf.Min(az, q.z); bz = Mathf.Max(bz, q.z); }
            if ((bx - ax) * (bz - az) > 0.6f * full)
                return h - 0.05f;
        }
        return 0f;
    }

    static Vector3 Polar(float angle, float radius, float y = GroundY)
        => new Vector3(Mathf.Sin(angle) * radius, y, Mathf.Cos(angle) * radius);

    /// <summary>让预制体的 +z（房子正面）朝向圆心。</summary>
    static float FaceCenter(float angle) => angle * Mathf.Rad2Deg + 180f;

    static float Width(string path)
    {
        var p = Load(path);
        var go = Object.Instantiate(p, Vector3.zero, p.transform.rotation);
        float w = BoundsOf(go).size.x;
        Object.DestroyImmediate(go);
        return w;
    }

    // ───────── 各层 ─────────

    static void Ground()
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Plane);
        g.name = "Ground";
        Object.DestroyImmediate(g.GetComponent<Collider>());
        g.transform.SetParent(_root, false);
        g.transform.localPosition = new Vector3(0f, GroundY, 0f);
        g.transform.localScale = Vector3.one * 40f; // 400 m，边缘在雾里
        var r = g.GetComponent<Renderer>();
        r.sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Desert Town Environment/MATERIALS/M_sand 1.mat");
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _tris += 200;
    }

    /// <summary>内圈：正面朝内的房子，每隔两栋留一条街口。返回街口的角度。</summary>
    static List<float> InnerRing()
    {
        var parent = Group("InnerRing");
        // (预制体, 墙面颜色, 后面是不是街口)
        var plan = new (string path, string tint, bool street)[]
        {
            ("Buildings/SM_building_desert_a_02", "Coral", false),
            ("Buildings/SM_building_desert_c_04", null, true),
            ("Buildings/SM_building_desert_b_04", "Terracotta", false),
            ("Buildings/SM_building_desert_a_03", "White", true),
            ("Buildings/SM_building_desert_c_02", "Peach", false),
            ("Buildings/SM_building_desert_b_01", "Ochre", true),
            ("Buildings/SM_building_template_03", "Pink", true),
        };
        float total = 0f;
        var widths = new float[plan.Length];
        for (int i = 0; i < plan.Length; i++)
        {
            widths[i] = Width(plan[i].path);
            total += widths[i] + (plan[i].street ? StreetGap : HouseGap);
        }
        float radius = Mathf.Max(InnerMin, total / (2f * Mathf.PI));
        float slack = (2f * Mathf.PI * radius - total) / plan.Length; // 半径取下限时多出来的弧长摊到每个间隙
        var streets = new List<float>();
        float arc = 0f;
        for (int i = 0; i < plan.Length; i++)
        {
            float angle = (arc + widths[i] * 0.5f) / radius;
            var go = Place(parent, plan[i].path, Polar(angle, radius), FaceCenter(angle), 1f, true);
            Tint(go, plan[i].tint);
            _houses.Add((go, angle, widths[i]));
            float gap = (plan[i].street ? StreetGap : HouseGap) + slack;
            arc += widths[i] + gap;
            if (plan[i].street) streets.Add((arc - gap * 0.5f) / radius);
        }
        _innerRadius = radius;
        return streets;
    }
    static float _innerRadius;
    static readonly List<(GameObject go, float angle, float width)> _houses = new List<(GameObject, float, float)>();

    static void OuterRing()
    {
        var parent = Group("OuterRing");
        var pool = new[]
        {
            "Buildings/SM_building_desert_c_01", "Buildings/SM_building_template_01", "Buildings/SM_building_desert_c_03",
            "Buildings/SM_building_template_02", "Buildings/SM_building_desert_c_05", "Buildings/SM_building_desert_c_04",
            "Buildings/SM_building_desert_c_02", "Buildings/SM_building_template_03", "Buildings/SM_building_template_04",
            "Buildings/SM_building_desert_c_01", "Buildings/SM_building_template_01", "Buildings/SM_building_desert_c_03",
        };
        var tints = new[] { null, "Coral", null, "White", "Ochre", null, "Terracotta", null, "Pink", "Peach", null, "White" };
        for (int i = 0; i < pool.Length; i++)
        {
            float angle = (i + Rand(-0.25f, 0.25f)) / pool.Length * Mathf.PI * 2f + 0.2f;
            float scale = Rand(1.05f, 1.5f); // 放大一点，从内圈屋顶上面露头
            var go = Place(parent, pool[i], Polar(angle, OuterRadius + Rand(-3f, 5f)), FaceCenter(angle) + Rand(-30f, 30f), scale, false, false);
            Tint(go, tints[i]);
        }
    }

    static void Trees(List<float> streets)
    {
        var parent = Group("Trees");
        var palms = new[] { "Nature/SM_tree_palm_01", "Nature/SM_tree_palm_02", "Nature/SM_tree_palm_03", "Nature/SM_tree_palm_small_01", "Nature/SM_tree_palm_small_02" };
        var trees = new[] { "Nature/SM_tree_regular_01", "Nature/SM_tree_regular_02", "Nature/SM_tree_regular_03" };
        // 街口两侧各一棵棕榈，站在房子前面，是洞里最近的一层。
        foreach (float s in streets)
            for (int side = -1; side <= 1; side += 2)
            {
                // 挡在刷新点跳出来的路线上就往外挪，挪几次还不行就不种
                for (int attempt = 0; attempt < 5; attempt++)
                {
                    float a = s + side * (StreetGap * 0.5f + 1.2f + attempt * 0.9f) / _innerRadius;
                    Vector3 at = Polar(a, _innerRadius - Rand(1.6f, 3f));
                    if (InLane(at, 0.9f)) continue;
                    Place(parent, Pick(palms), at, Rand(0f, 360f), Rand(0.9f, 1.15f));
                    break;
                }
            }
        // 内外圈之间再散一些，从屋顶后面冒出树冠。
        for (int i = 0; i < 10; i++)
        {
            float a = Rand(0f, Mathf.PI * 2f);
            Place(parent, i % 3 == 0 ? Pick(trees) : Pick(palms), Polar(a, Rand(22f, 27f)), Rand(0f, 360f), Rand(1.2f, 1.6f), false, false);
        }
    }

    static void Props(List<float> streets)
    {
        var parent = Group("Props");
        var pots = new[] { "Props/SM_pottery_01", "Props/SM_pottery_02", "Props/SM_pottery_03" };
        var fences = new[] { "Props/SM_fence_desert_01", "Props/SM_fence_desert_02", "Props/SM_fence_desert_03" };
        float front = _innerRadius - 0.9f;
        // 每条街口上空挂一串晾衣绳，街里靠墙放桶和围栏。
        foreach (float s in streets)
        {
            Place(parent, "Props/SM_clothes_hanging", Polar(s, _innerRadius + 1.5f, GroundY + 2.6f), s * Mathf.Rad2Deg, 1f, false, false);
            float a = s + (StreetGap * 0.5f - 0.5f) / _innerRadius;
            Place(parent, "Props/SM_barrel", Polar(a, _innerRadius + 0.8f), Rand(0f, 360f));
            Place(parent, "Props/SM_barrel", Polar(a, _innerRadius + 1.6f), Rand(0f, 360f));
            Place(parent, Pick(fences), Polar(s, _innerRadius + 9f), s * Mathf.Rad2Deg, 1f, false, false);
        }
        // 房子门前的坛子、桶、矮墙。
        for (int i = 0; i < 16; i++)
        {
            float a = (i + Rand(-0.3f, 0.3f)) / 16f * Mathf.PI * 2f;
            if (NearStreet(a, streets, 0.5f)) continue;
            int kind = i % 4;
            // 门前的东西让开刷新点跳出来的路线：左右挪一挪，实在没地方就不放
            float reach = kind == 0 ? 0.9f : kind == 1 ? 0.4f : 1.6f;
            bool ok = false;
            for (int attempt = 0; attempt < 9 && !ok; attempt++)
            {
                float shifted = a + (attempt % 2 == 0 ? 1 : -1) * ((attempt + 1) / 2) * 0.8f / front;
                if (!InLane(Polar(shifted, front - (kind >= 2 ? 1.4f : 0.2f)), reach) && !NearStreet(shifted, streets, 0.5f)) { a = shifted; ok = true; }
            }
            if (!ok) continue;
            if (kind == 0)
                for (int k = 0; k < 3; k++)
                    Place(parent, Pick(pots), Polar(a + k * 0.45f / front, front - Rand(0f, 0.5f)), Rand(0f, 360f), Rand(0.9f, 1.3f));
            else if (kind == 1)
                Place(parent, "Props/SM_barrel", Polar(a, front), Rand(0f, 360f));
            else if (kind == 2)
                Place(parent, "Modular Pieces/SM_wall_small_clay", Polar(a, front - 1.6f), a * Mathf.Rad2Deg + Rand(-12f, 12f));
            else
                Place(parent, Pick(fences), Polar(a, front - 1.2f), a * Mathf.Rad2Deg + Rand(-8f, 8f));
        }
        void Single(string path, float angle, float radius, float yaw, float scale, float reach)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                float a = angle + (attempt % 2 == 0 ? 1 : -1) * ((attempt + 1) / 2) * 1.0f / radius;
                if (InLane(Polar(a, radius), reach)) continue;
                Place(parent, path, Polar(a, radius), yaw, scale);
                return;
            }
        }
        Single("Props/SM_firepit", streets[0] + 0.35f, _innerRadius - 3f, 0f, 1f, 0.7f);
        Single("Modular Pieces/SM_stonewall_corner", streets[1] - 0.4f, _innerRadius - 2.6f, streets[1] * Mathf.Rad2Deg + 180f, 1f, 2.4f);
        Single("Props/SM_ladder", streets[2] + 0.5f, _innerRadius - 0.25f, FaceCenter(streets[2] + 0.5f), 0.6f, 0.5f);
    }

    static bool NearStreet(float angle, List<float> streets, float margin)
    {
        foreach (float s in streets)
            if (Mathf.Abs(Mathf.DeltaAngle(angle * Mathf.Rad2Deg, s * Mathf.Rad2Deg)) * Mathf.Deg2Rad * _innerRadius < StreetGap * 0.5f + margin)
                return true;
        return false;
    }

    static void Scatter()
    {
        var parent = Group("Scatter");
        var items = new[] { "Nature/SM_cactus_01", "Nature/SM_cactus_02", "Nature/SM_cactus_03", "Nature/SM_bush_01", "Nature/SM_bush_02", "Nature/SM_rock_01", "Nature/SM_rock_02", "Nature/SM_cliff_02", "Nature/SM_cliff_03" };
        for (int i = 0; i < 22; i++)
            Place(parent, Pick(items), Polar(Rand(0f, Mathf.PI * 2f), Rand(38f, 62f)), Rand(0f, 360f), Rand(1f, 2.2f), false, false);
    }

    /// <summary>
    /// 沙丘：两圈，近的一圈矮（在岩壁前面），远的一圈高（从岩壁之间和后面露出来）。
    /// 网格是程序生成的，存成 Assets/Environment/DesertTown/Dunes.asset 的子资源，每次搭建重新生成。
    /// </summary>
    static void Dunes()
    {
        var parent = Group("Dunes");
        EnsureFolder();
        string meshPath = MatDir + "/Dunes.asset";
        AssetDatabase.DeleteAsset(meshPath);
        string matPath = MatDir + "/M_dune.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Desert Town Environment/MATERIALS/M_sand 1.mat"));
            AssetDatabase.CreateAsset(mat, matPath);
        }
        mat.SetColor("_BaseColor", new Color(0.90f, 0.74f, 0.50f)); // 比地面的沙色深一点、暖一点，轮廓才分得出来
        EditorUtility.SetDirty(mat);

        const int variants = 4;
        var meshes = new Mesh[variants];
        for (int i = 0; i < variants; i++)
        {
            meshes[i] = DuneMesh(i);
            if (i == 0) AssetDatabase.CreateAsset(meshes[i], meshPath);
            else AssetDatabase.AddObjectToAsset(meshes[i], meshPath);
        }

        void Ring(int count, float radius, float spread, Vector2 length, Vector2 height, float phase)
        {
            for (int i = 0; i < count; i++)
            {
                float a = (i + Rand(-0.3f, 0.3f)) / count * Mathf.PI * 2f + phase;
                var go = new GameObject("Dune");
                go.transform.SetParent(parent, false);
                float len = Rand(length.x, length.y);
                go.transform.localPosition = Polar(a, radius + Rand(-spread, spread), GroundY - 0.3f);
                // 长轴大致沿切线方向，横在视线上。
                go.transform.localRotation = Quaternion.Euler(0f, a * Mathf.Rad2Deg + 90f + Rand(-25f, 25f), 0f);
                go.transform.localScale = new Vector3(len, Rand(height.x, height.y), len * Rand(0.45f, 0.7f));
                var mesh = meshes[_rng.Next(variants)];
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _tris += mesh.triangles.Length / 3;
            }
        }
        Ring(9, 60f, 6f, new Vector2(26f, 40f), new Vector2(3.5f, 6f), 0.15f);
        Ring(11, 112f, 10f, new Vector2(60f, 95f), new Vector2(14f, 24f), 0.4f);
    }

    /// <summary>
    /// 一座单位大小的沙丘（长 1、宽 1、高 1，用缩放定尺寸）：椭圆底、迎风面缓、背风面陡、脊线略弯。
    /// 三角形不共用顶点，法线按面算，得到低多边形的硬边。
    /// </summary>
    static Mesh DuneMesh(int seed)
    {
        const int nx = 12, nz = 7;
        var rng = new System.Random(977 + seed * 31);
        float R() => (float)rng.NextDouble();
        float bend = (R() - 0.5f) * 0.5f, crest = 0.1f + R() * 0.15f, bump = 0.5f + R() * 0.5f, shift = (R() - 0.5f) * 0.4f;
        var grid = new Vector3[nx + 1, nz + 1];
        for (int i = 0; i <= nx; i++)
            for (int j = 0; j <= nz; j++)
            {
                float u = (float)i / nx * 2f - 1f, v = (float)j / nz * 2f - 1f;
                // 格点抖一下，避免规则的网格感；边缘不抖，保证落在地面上。
                bool edge = i == 0 || j == 0 || i == nx || j == nz;
                if (!edge) { u += (R() - 0.5f) * 0.9f / nx; v += (R() - 0.5f) * 0.9f / nz; }
                float ridge = crest + bend * u * u;            // 脊线的位置，沿长轴弯一点
                float d = v - ridge;
                float across = d < 0f ? Mathf.Clamp01(1f + d / (1f + ridge)) : Mathf.Clamp01(1f - d / (1f - ridge));
                across = d < 0f ? Mathf.Pow(across, 1.6f) : Mathf.Pow(across, 0.75f); // 迎风面缓，背风面陡
                float along = Mathf.Clamp01(1f - u * u);
                along *= 1f + bump * 0.35f * Mathf.Sin((u + shift) * 4.2f);          // 脊线高低起伏
                float h = edge ? 0f : Mathf.Max(0f, across * Mathf.Pow(along, 0.8f));
                grid[i, j] = new Vector3(u * 0.5f, h, v * 0.5f);
            }
        var verts = new List<Vector3>();
        var tris = new List<int>();
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            if (a.y <= 0f && b.y <= 0f && c.y <= 0f) return; // 贴地的面不要
            tris.Add(verts.Count); verts.Add(a); tris.Add(verts.Count); verts.Add(b); tris.Add(verts.Count); verts.Add(c);
        }
        for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                Vector3 a = grid[i, j], b = grid[i, j + 1], c = grid[i + 1, j + 1], d = grid[i + 1, j];
                if ((i + j) % 2 == 0) { Tri(a, b, c); Tri(a, c, d); } else { Tri(a, b, d); Tri(b, c, d); }
            }
        var mesh = new Mesh { name = "Dune" + seed };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static void Cliffs()
    {
        var parent = Group("Cliffs");
        var items = new[] { "Nature/SM_cliff_06", "Nature/SM_cliff_04", "Nature/SM_cliff_05", "Nature/SM_cliff_01" };
        const int n = 16;
        for (int i = 0; i < n; i++)
        {
            float a = (i + Rand(-0.2f, 0.2f)) / n * Mathf.PI * 2f;
            // 沉下去一点，底边埋进沙里。
            Place(parent, items[i % items.Length], Polar(a, CliffRadius + Rand(-6f, 10f), GroundY - 2f), Rand(0f, 360f), Rand(5f, 7.5f), false, false);
        }
    }

    // ───────── 小人的刷新点 ─────────

    static readonly HashSet<string> WindowMaterials = new HashSet<string> { "M_windows_dark", "M_windowlight", "M_windows_emissive" };
    const float JumpOut = 3.5f; // 从窗户或屋檐跳出来，落在房前这么远的地上（在门前的道具更靠里的位置）

    /// <summary>
    /// 从内圈房子上提取小人的刷新点，写进 DesertTown 上的 TownSpawns：
    ///   窗户：窗玻璃是单独的材质，按材质取出三角形，连在一起的算一扇窗，取朝向广场、离地 0.5 到 4.8 m 的
    ///   屋顶：每栋房子正面左右各一个点，高度取正面那一段墙的最高处
    ///   街口：每条街口中间一个点，在房子后面一点，直接跑出来
    /// 跳出来的弧线上有树或道具挡着的点不要。
    /// </summary>
    static readonly List<TownSpawns.Point> _candidates = new List<TownSpawns.Point>();

    /// <summary>内圈房子摆好之后先把窗户和屋顶的刷新点找出来，后面摆树和道具时让开它们跳出来的路线（见 InLane）。</summary>
    static void CollectSpawns()
    {
        _candidates.Clear();
        var toLocal = _root.worldToLocalMatrix;
        foreach (var (go, angle, width) in _houses)
        {
            Vector3 facade = Polar(angle, _innerRadius, 0f);
            Vector3 front = -new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)); // 朝广场
            Vector3 side = new Vector3(front.z, 0f, -front.x);
            var all = new List<Vector3>();
            var found = new List<TownSpawns.Point>();
            foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                var m = toLocal * r.localToWorldMatrix;
                var src = mesh.vertices;
                var pos = new Vector3[src.Length];
                for (int i = 0; i < src.Length; i++) { pos[i] = m.MultiplyPoint3x4(src[i]); all.Add(pos[i]); }
                var mats = r.sharedMaterials;
                for (int s = 0; s < mesh.subMeshCount && s < mats.Length; s++)
                {
                    if (mats[s] == null || !WindowMaterials.Contains(mats[s].name)) continue;
                    foreach (var (center, normal, size) in Panes(pos, mesh.GetTriangles(s)))
                    {
                        Vector3 flat = new Vector3(normal.x, 0f, normal.z);
                        if (Mathf.Abs(normal.y) > 0.3f || Vector3.Dot(flat.normalized, front) < 0.6f) continue; // 不朝广场
                        if (center.y < 0.5f || center.y > 4.8f || size.y < 0.4f || size.y > 3f) continue;
                        Vector3 n = flat.normalized;
                        var p = new TownSpawns.Point
                        {
                            kind = TownSpawns.Kind.Window,
                            inside = center - n * 0.6f - Vector3.up * 0.35f,
                            sill = center + n * 0.2f,
                            ground = new Vector3(center.x, 0f, center.z) + n * JumpOut,
                        };
                        found.Add(p);
                    }
                }
            }
            // 每栋房子最多用三扇窗，先用低的（从洞里平视看得到的是一楼）
            found.Sort((x, y) => x.sill.y.CompareTo(y.sill.y));
            for (int i = 0; i < found.Count && i < 3; i++) _candidates.Add(found[i]);
            // 屋顶：正面左右各一个点
            for (int k = -1; k <= 1; k += 2)
            {
                float off = k * width * 0.25f;
                float eave = 0f;
                foreach (var v in all)
                {
                    Vector3 d = v - facade;
                    float depth = -Vector3.Dot(d, front), lateral = Vector3.Dot(d, side) - off;
                    if (depth > -0.4f && depth < 1.2f && Mathf.Abs(lateral) < 0.8f) eave = Mathf.Max(eave, v.y);
                }
                if (eave < 2.5f) continue;
                Vector3 edge = facade + side * off;
                var p = new TownSpawns.Point
                {
                    kind = TownSpawns.Kind.Roof,
                    inside = edge - front * 0.9f + Vector3.up * (eave - 0.25f),
                    sill = edge + front * 0.3f + Vector3.up * (eave + 0.4f),
                    ground = edge + front * (JumpOut + 0.3f),
                };
                _candidates.Add(p);
            }
        }
    }

    /// <summary>这个位置（小镇局部坐标）是不是挡在某个刷新点跳出来的路线上。屋顶的点跳得高，只看落地前的后半段。</summary>
    static bool InLane(Vector3 point, float radius)
    {
        Vector2 q = new Vector2(point.x, point.z);
        foreach (var p in _candidates)
        {
            Vector2 a = new Vector2(p.inside.x, p.inside.z), b = new Vector2(p.ground.x, p.ground.z);
            if (p.kind == TownSpawns.Kind.Roof) a = Vector2.Lerp(a, b, 0.55f);
            b += (b - a).normalized * 0.6f; // 落地后还要有地方站
            float t = Mathf.Clamp01(Vector2.Dot(q - a, b - a) / (b - a).sqrMagnitude);
            if ((q - (a + (b - a) * t)).magnitude < 0.6f + radius)
                return true;
        }
        return false;
    }

    static string Spawns(List<float> streets)
    {
        var spawns = _root.gameObject.AddComponent<TownSpawns>();
        var toLocal = _root.worldToLocalMatrix;
        // 障碍物：树和道具的包围盒（小镇局部坐标）
        var blockers = new List<Bounds>();
        foreach (string g in new[] { "Trees", "Props" })
            foreach (var r in _source.Find(g).GetComponentsInChildren<Renderer>())
            {
                var b = new Bounds(toLocal.MultiplyPoint3x4(r.bounds.center), r.bounds.size); // 根节点没有旋转和缩放
                if (g == "Trees") b = new Bounds(new Vector3(b.center.x, b.center.y, b.center.z), new Vector3(1.2f, b.size.y, 1.2f)); // 只算树干附近
                blockers.Add(b);
            }

        bool Clear(Vector3 inside, Vector3 sill, Vector3 ground)
        {
            Vector3 apex = TownSpawns.DropApex(inside, sill, ground);
            Vector3 c = 2f * apex - 0.5f * (inside + ground);
            for (int k = 2; k <= 12; k++)
            {
                float t = k / 12f, u = 1f - t;
                Vector3 p = u * u * inside + 2f * u * t * c + t * t * ground;
                foreach (var b in blockers)
                    if (Mathf.Abs(p.x - b.center.x) < b.extents.x + 0.35f && Mathf.Abs(p.z - b.center.z) < b.extents.z + 0.35f && p.y < b.max.y + 0.15f)
                        return false;
            }
            return true;
        }

        int windows = 0, roofs = 0, blocked = 0;
        foreach (var p in _candidates)
        {
            if (!Clear(p.inside, p.sill, p.ground)) { blocked++; continue; }
            spawns.points.Add(p);
            if (p.kind == TownSpawns.Kind.Window) windows++; else roofs++;
        }
        foreach (float s in streets)
        {
            Vector3 at = Polar(s, _innerRadius + 5f, 0f);
            spawns.points.Add(new TownSpawns.Point { kind = TownSpawns.Kind.Street, inside = at, sill = at, ground = at });
        }
        return $"刷新点：窗户 {windows} 个，屋顶 {roofs} 个，街口 {streets.Count} 个（被树或道具挡住而没用的 {blocked} 个）";
    }

    /// <summary>把一组三角形按连通性分成一块块（一扇窗的玻璃），返回每块的中心、面积加权的法线、包围盒大小。</summary>
    static List<(Vector3 center, Vector3 normal, Vector3 size)> Panes(Vector3[] pos, int[] tris)
    {
        var parent = new Dictionary<Vector3Int, Vector3Int>();
        Vector3Int Key(Vector3 v) => new Vector3Int(Mathf.RoundToInt(v.x * 100f), Mathf.RoundToInt(v.y * 100f), Mathf.RoundToInt(v.z * 100f));
        Vector3Int Find(Vector3Int k)
        {
            if (!parent.TryGetValue(k, out var p)) { parent[k] = k; return k; }
            if (p == k) return k;
            return parent[k] = Find(p);
        }
        for (int t = 0; t < tris.Length; t += 3)
        {
            var a = Find(Key(pos[tris[t]]));
            parent[Find(Key(pos[tris[t + 1]]))] = a;
            parent[Find(Key(pos[tris[t + 2]]))] = a;
        }
        var groups = new Dictionary<Vector3Int, (Bounds b, Vector3 n, bool any)>();
        for (int t = 0; t < tris.Length; t += 3)
        {
            Vector3 a = pos[tris[t]], b = pos[tris[t + 1]], c = pos[tris[t + 2]];
            var root = Find(Key(a));
            groups.TryGetValue(root, out var g);
            if (!g.any) g = (new Bounds(a, Vector3.zero), Vector3.zero, true);
            g.b.Encapsulate(a); g.b.Encapsulate(b); g.b.Encapsulate(c);
            g.n += Vector3.Cross(b - a, c - a);
            groups[root] = g;
        }
        var result = new List<(Vector3, Vector3, Vector3)>();
        foreach (var g in groups.Values)
            if (g.n.sqrMagnitude > 1e-8f)
                result.Add((g.b.center, g.n.normalized, g.b.size));
        return result;
    }

    // ───────── 烘焙：删看不到的面，按材质合并 ─────────

    // 玩家眼睛可能在的范围（ArenaRoot 局部坐标）：比支持的最大房间还大一圈的圆柱。
    const float ViewRadius = 8.5f, ViewTop = 3.2f; // 半径要大于房间的最小外接圆半径（测试房间 7.3 m），ArenaPortal 在房间超出时会报警告
    const int Sectors = 4; // 合并后的网格按方位分成几块，这样背后的那几块能被视锥剔除
    const string BakedPath = MatDir + "/TownBaked.asset";
    static readonly HashSet<string> CullGroups = new HashSet<string> { "InnerRing", "OuterRing", "Scatter", "Dunes", "Cliffs" };

    class Bucket
    {
        public Material material;
        public UnityEngine.Rendering.ShadowCastingMode shadows;
        public int sector;
        public readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> indices = new List<int>();
    }

    /// <summary>
    /// 玩家只会从房间里往外看，所以一个三角形如果整个可视范围（圆柱）都在它背面，就永远看不到，可以删。
    /// 房子的后墙、外侧墙、屋顶顶面，石块和沙丘的背面都属于这种。树和小道具面数少、叶片是双面的，只合并不删面。
    /// 删面的那几组把阴影投射改成双面：剩下的壳从太阳方向看，轮廓和完整的房子基本一样。
    /// 合并按（阴影模式，方位，材质）分桶。合并后包围盒很大，所以让 ArenaPortal 不要按包围盒隐藏 Baked 下面的东西。
    /// </summary>
    static string Bake(ArenaPortal portal)
    {
        var buckets = new Dictionary<(int, int, Material), Bucket>();
        var toLocal = _root.worldToLocalMatrix;
        var report = new System.Text.StringBuilder();
        int before = 0, after = 0;
        foreach (Transform group in _source)
        {
            bool cull = CullGroups.Contains(group.name);
            int groupBefore = 0, groupAfter = 0;
            foreach (var r in group.GetComponentsInChildren<MeshRenderer>())
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                var m = toLocal * r.localToWorldMatrix;
                bool flip = m.determinant < 0f;
                var normalMatrix = m.inverse.transpose;
                var src = mesh.vertices; var srcN = mesh.normals; var srcUv = mesh.uv;
                var pos = new Vector3[src.Length];
                for (int i = 0; i < src.Length; i++) pos[i] = m.MultiplyPoint3x4(src[i]);
                var mats = r.sharedMaterials;
                var shadows = r.shadowCastingMode;
                if (cull && shadows == UnityEngine.Rendering.ShadowCastingMode.On) shadows = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
                var c = toLocal.MultiplyPoint3x4(r.bounds.center);
                int sector = Mathf.FloorToInt(Mathf.Repeat(Mathf.Atan2(c.x, c.z) / (Mathf.PI * 2f), 1f) * Sectors) % Sectors;
                for (int s = 0; s < mesh.subMeshCount && s < mats.Length; s++)
                {
                    var mat = mats[s];
                    if (mat == null) continue;
                    // 双面材质的面两边都看得到，不能按朝向删。
                    bool twoSided = mat.HasProperty("_Cull") && mat.GetFloat("_Cull") < 1.5f;
                    var key = ((int)shadows, sector, mat);
                    if (!buckets.TryGetValue(key, out var b))
                        buckets[key] = b = new Bucket { material = mat, shadows = shadows, sector = sector };
                    var tris = mesh.GetTriangles(s);
                    var remap = new Dictionary<int, int>();
                    groupBefore += tris.Length / 3;
                    for (int t = 0; t < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = flip ? tris[t + 2] : tris[t + 1], i2 = flip ? tris[t + 1] : tris[t + 2];
                        if (cull && !twoSided && !CanBeSeen(pos[i0], pos[i1], pos[i2])) continue;
                        groupAfter++;
                        foreach (int i in new[] { i0, i1, i2 })
                        {
                            if (!remap.TryGetValue(i, out int j))
                            {
                                remap[i] = j = b.vertices.Count;
                                b.vertices.Add(pos[i]);
                                b.normals.Add(i < srcN.Length ? normalMatrix.MultiplyVector(srcN[i]).normalized : Vector3.up);
                                b.uvs.Add(i < srcUv.Length ? srcUv[i] : Vector2.zero);
                            }
                            b.indices.Add(j);
                        }
                    }
                }
            }
            report.AppendLine($"  {group.name}：{groupBefore} → {groupAfter}");
            before += groupBefore; after += groupAfter;
        }

        AssetDatabase.DeleteAsset(BakedPath);
        var bakedRoot = new GameObject("Baked").transform;
        bakedRoot.SetParent(_root, false);
        bool first = true;
        int vertexCount = 0;
        foreach (var b in buckets.Values)
        {
            if (b.indices.Count == 0) continue;
            var mesh = new Mesh { name = $"{b.material.name}_s{b.sector}_{b.shadows}" };
            if (b.vertices.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(b.vertices);
            mesh.SetNormals(b.normals);
            mesh.SetUVs(0, b.uvs);
            mesh.SetTriangles(b.indices, 0);
            mesh.RecalculateBounds();
            if (first) { AssetDatabase.CreateAsset(mesh, BakedPath); first = false; }
            else AssetDatabase.AddObjectToAsset(mesh, BakedPath);
            var go = new GameObject(mesh.name);
            go.transform.SetParent(bakedRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = b.material;
            r.shadowCastingMode = b.shadows;
            vertexCount += b.vertices.Count;
        }
        AssetDatabase.SaveAssets();

        _source.gameObject.SetActive(false);
        _source.gameObject.tag = "EditorOnly"; // 原件不进包
        portal.neverHide = new[] { bakedRoot };
        EditorUtility.SetDirty(portal);
        return $"烘焙：{bakedRoot.childCount} 个渲染器（另有地面 1 个），三角形 {before} → {after}，顶点 {vertexCount}\n{report}";
    }

    /// <summary>可视圆柱里有没有一个点在三角形正面。圆柱上离三角形平面最远的点可以直接算出来。</summary>
    static bool CanBeSeen(Vector3 a, Vector3 b, Vector3 c)
    {
        var n = Vector3.Cross(b - a, c - a);
        float len = n.magnitude;
        if (len < 1e-9f) return false; // 退化的三角形
        n /= len;
        float best = ViewRadius * Mathf.Sqrt(n.x * n.x + n.z * n.z) + Mathf.Max(n.y * GroundY, n.y * ViewTop) - Vector3.Dot(n, a);
        return best > 0.001f;
    }

    [MenuItem("CallMeMerlin/Desert Town 对准快照房间（预览）")]
    static void AlignPreview()
    {
        var portal = Object.FindFirstObjectByType<ArenaPortal>(FindObjectsInactive.Include);
        if (portal != null && portal.AlignToSnapshot())
            EditorSceneManager.MarkSceneDirty(portal.gameObject.scene);
    }

    [MenuItem("CallMeMerlin/Desert Town 显示原件（看布局用）")]
    static void ShowSource() => Toggle(true);

    [MenuItem("CallMeMerlin/Desert Town 显示烘焙结果（游戏用）")]
    static void ShowBaked() => Toggle(false);

    static void Toggle(bool source)
    {
        var town = GameObject.Find("DesertTown");
        if (town == null) return;
        town.transform.Find("Source").gameObject.SetActive(source);
        town.transform.Find("Baked").gameObject.SetActive(!source);
        EditorSceneManager.MarkSceneDirty(town.scene);
    }

    // ───────── 颜色和天空 ─────────

    static readonly Dictionary<string, Color> Tints = new Dictionary<string, Color>
    {
        { "Coral", new Color(0.93f, 0.52f, 0.40f) },
        { "Pink",  new Color(0.95f, 0.68f, 0.62f) },
        { "Terracotta", new Color(0.80f, 0.45f, 0.30f) },
        { "Peach", new Color(0.97f, 0.76f, 0.55f) },
        { "Ochre", new Color(0.93f, 0.70f, 0.28f) },
        { "White", new Color(0.96f, 0.93f, 0.87f) },
    };

    /// <summary>素材包的墙面全是同一种沙色。这里把房子的墙面材质换成彩色灰泥的副本，其他材质不动。</summary>
    static void Tint(GameObject go, string tint)
    {
        if (go == null || tint == null) return;
        var mat = TintMaterial(tint);
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && mats[i].name == "M_sandstone_light") mats[i] = mat;
            r.sharedMaterials = mats;
        }
    }

    static Material TintMaterial(string tint)
    {
        EnsureFolder();
        string path = $"{MatDir}/M_stucco_{tint.ToLowerInvariant()}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Desert Town Environment/MATERIALS/M_sandstone_light.mat"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", Tints[tint]);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Environment")) AssetDatabase.CreateFolder("Assets", "Environment");
        if (!AssetDatabase.IsValidFolder(MatDir)) AssetDatabase.CreateFolder("Assets/Environment", "DesertTown");
    }

    /// <summary>天空换成暖色的沙漠天，地平线颜色和雾一致；雾从 45 m 开始，房间里的东西不受影响。</summary>
    static void Sky(Transform arena)
    {
        var dome = arena.Find("SkyDome");
        if (dome != null)
        {
            EnsureFolder();
            string path = MatDir + "/DesertSky.mat";
            var r = dome.GetComponent<Renderer>();
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(r.sharedMaterial);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_SkyGradientTop", new Color(0.30f, 0.60f, 0.82f));
            mat.SetColor("_SkyGradientBottom", Horizon);
            mat.SetColor("_HorizonLineColor", Horizon);
            mat.SetFloat("_SkyGradientExponent", 1.6f);
            EditorUtility.SetDirty(mat);
            r.sharedMaterial = mat;
        }
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        RenderSettings.fogColor = Horizon;
        RenderSettings.fogStartDistance = 45f;
        RenderSettings.fogEndDistance = 420f;
    }
}
