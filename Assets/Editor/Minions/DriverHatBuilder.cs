using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 火车司机的大檐帽（列车长帽）：白色帽顶，海军蓝的帽墙和帽檐，金色的编绳和圆徽章（用户 2026-11-11 定）。
/// 整顶帽子一个网格、一个材质，颜色来自一张小调色板贴图（每种颜色一格，顶点的 UV 指到那一格的中心）。
/// 概念图 Docs/art-pipeline/driver-concept-v2.png。网格是程序生成的，尺寸按小人素材包里帽子的坐标系定：
/// 原点和别的帽子一样（挂在 customize_objects 下、localPosition (0, 0.273, 0)），+Z 朝前，帽墙半径 0.5（和棒球帽一样宽）。
/// 菜单 CallMeMerlin/Build Driver Hat 生成网格、调色板贴图、材质和预制体 Assets/Minions/Prefabs/DriverHat.prefab，可以重复执行。
/// </summary>
public static class DriverHatBuilder
{
    const string Dir = "Assets/Minions/Models/DriverHat";
    const string PrefabPath = "Assets/Minions/Prefabs/DriverHat.prefab";
    /// <summary>和素材包里别的帽子一样，挂在 customize_objects 下的这个位置。</summary>
    public static readonly Vector3 MountPosition = new Vector3(0f, 0.273f, 0f);

    const int Around = 24;          // 一圈分几段
    const float BandRadius = 0.47f; // 帽墙半径
    const float BandBottom = 0.36f, BandTop = 0.5f; // 帽墙戴在头顶的圆弧上、眼睛上方（眼睛大约在 0.15，头顶在 0.56）
    const float RimRadius = 0.7f;   // 帽顶外沿半径
    const float RimLift = 0.25f;    // 帽顶外沿比帽墙上沿高多少
    const float Tilt = 0.3f;        // 帽顶前高后低：前半边每往前 1 个单位抬高这么多，后半边只压低三成
    const float VisorHalfAngle = 62f, VisorReach = 0.24f, VisorDrop = 0.06f;

    class Part
    {
        public readonly List<Vector3> v = new List<Vector3>();
        public readonly List<int> t = new List<int>();
    }

    static readonly Part[] Parts = { new Part(), new Part(), new Part() }; // 0 白，1 海军蓝，2 金
    const int White = 0, Navy = 1, Gold = 2;
    // 调色板：一行，每种颜色一格（每格 8 像素宽，点采样）
    static readonly Color[] Palette =
    {
        new Color(0.96f, 0.96f, 0.97f),
        new Color(0.09f, 0.17f, 0.40f),
        new Color(0.98f, 0.76f, 0.18f),
        new Color(1f, 1f, 1f), // 备用
    };
    const int CellPixels = 8;

    [MenuItem("CallMeMerlin/Build Driver Hat")]
    public static string Build()
    {
        foreach (var p in Parts) { p.v.Clear(); p.t.Clear(); }
        Band();
        Underside();
        Crown();
        Visor();
        Braid();
        Badge();

        if (!AssetDatabase.IsValidFolder(Dir))
            AssetDatabase.CreateFolder("Assets/Minions/Models", "DriverHat");
        var mesh = new Mesh { name = "DriverHat" };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var idx = new List<int>();
        for (int i = 0; i < Parts.Length; i++)
        {
            int offset = verts.Count;
            verts.AddRange(Parts[i].v);
            var uv = new Vector2((i + 0.5f) / Palette.Length, 0.5f);
            for (int k = 0; k < Parts[i].v.Count; k++) uvs.Add(uv);
            foreach (int k in Parts[i].t) idx.Add(k + offset);
        }
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(idx, 0);
        int tris = idx.Count / 3;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        string meshPath = Dir + "/DriverHat.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
        if (existing != null)
        {
            // 覆盖原来的网格资源，预制体和场景里的引用不会断
            existing.Clear();
            EditorUtility.CopySerialized(mesh, existing);
            Object.DestroyImmediate(mesh);
            mesh = existing;
        }
        else
            AssetDatabase.CreateAsset(mesh, meshPath);

        var material = PaletteMaterial();
        // 以前是三个材质，现在不用了
        foreach (string old in new[] { "M_DriverHat_White", "M_DriverHat_Navy", "M_DriverHat_Cyan" })
            AssetDatabase.DeleteAsset($"{Dir}/{old}.mat");

        var go = new GameObject("DriverHat");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        go.transform.localPosition = MountPosition;
        PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        Object.DestroyImmediate(go);
        AssetDatabase.SaveAssets();
        return $"DriverHat：{tris} 个三角形，{verts.Count} 个顶点，大小 {mesh.bounds.size:F2}";
    }

    /// <summary>
    /// 把火车头上的司机（素材包的小人预制体实例）打扮成司机的样子：身体换成海军蓝，表情换成平静微笑，
    /// 原来的帽子都关掉，戴上大檐帽。可以重复执行。
    /// </summary>
    public static bool Dress(GameObject driver)
    {
        var hatPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (driver == null || hatPrefab == null)
            return false;
        Transform mount = null;
        foreach (var t in driver.GetComponentsInChildren<Transform>(true))
            if (t.name == "customize_objects") mount = t;
        SkinnedMeshRenderer body = null;
        foreach (var s in driver.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (s.bones.Length > 0) { body = s; break; }
        if (mount == null || body == null)
            return false;
        // 帽子：原来的全部关掉（包括以前戴上的大檐帽），再戴一顶新的
        for (int i = mount.childCount - 1; i >= 0; i--)
        {
            var c = mount.GetChild(i);
            if (c.name == "DriverHat") Object.DestroyImmediate(c.gameObject);
            else c.gameObject.SetActive(false);
        }
        var hat = (GameObject)PrefabUtility.InstantiatePrefab(hatPrefab, mount);
        hat.name = "DriverHat";
        hat.transform.localPosition = MountPosition;
        hat.transform.localRotation = Quaternion.identity;
        hat.transform.localScale = Vector3.one;
        // 身体和脸
        var mats = body.sharedMaterials;
        string bodyPath = Dir + "/M_Driver_Body.mat";
        var bodyMat = AssetDatabase.LoadAssetAtPath<Material>(bodyPath);
        if (bodyMat == null)
        {
            bodyMat = new Material(mats[0]);
            AssetDatabase.CreateAsset(bodyMat, bodyPath);
        }
        bodyMat.SetColor("_BaseColor", new Color(0.13f, 0.29f, 0.62f)); // 海军蓝，比友军的蓝深一档
        EditorUtility.SetDirty(bodyMat);
        mats[0] = bodyMat;
        var faces = AssetDatabase.LoadAssetAtPath<MinionFaceSet>(AssetDatabase.GUIDToAssetPath(AssetDatabase.FindAssets("t:MinionFaceSet")[0]));
        var calm = faces != null ? faces.Get(MinionExpression.Calm) : null;
        if (calm != null && calm.face != null && mats.Length > 1)
            mats[1] = calm.face;
        body.sharedMaterials = mats;
        driver.name = "Driver";

        // 动作：只有待机、高兴、难过三个状态的控制器
        var anim = driver.GetComponent<Animator>();
        if (anim != null)
        {
            anim.runtimeAnimatorController = DriverController();
            anim.applyRootMotion = false;
        }
        // 表情
        var face = driver.GetComponent<MinionFace>();
        if (face == null) face = driver.AddComponent<MinionFace>();
        face.faces = faces;
        face.body = body;
        face.faceSlot = 1;
        face.startExpression = MinionExpression.Calm;
        // 对局面的反应、透视描边
        if (driver.GetComponent<TrainDriver>() == null) driver.AddComponent<TrainDriver>();
        var outline = driver.GetComponent<MinionOutline>();
        if (outline == null) outline = driver.AddComponent<MinionOutline>();
        outline.outlineShader = Shader.Find("CallMeMerlin/WandOutline");
        EditorUtility.SetDirty(driver);
        return true;
    }

    static RuntimeAnimatorController DriverController()
    {
        const string path = "Assets/Minions/Animations/Driver.controller";
        var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(path);
        if (ctrl != null)
            return ctrl;
        ctrl = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(path);
        var sm = ctrl.layers[0].stateMachine;
        foreach (string name in new[] { "Idle", "Win", "Lose" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"Assets/Pack_PartyCharacters/Animations/{name}.anim");
            var state = sm.AddState(name);
            state.motion = clip;
            if (name == "Idle") sm.defaultState = state;
        }
        AssetDatabase.SaveAssets();
        return ctrl;
    }

    [MenuItem("CallMeMerlin/Dress Train Driver")]
    public static string DressInScene()
    {
        int n = 0;
        foreach (var loco in Object.FindObjectsByType<LocomotiveGenerator>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            var anchor = loco.transform.Find("Driver");
            if (anchor == null || anchor.childCount == 0)
                continue;
            if (Dress(anchor.GetChild(0).gameObject))
            {
                n++;
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(loco.gameObject.scene);
            }
        }
        return $"打扮了 {n} 个司机";
    }

    /// <summary>写出调色板贴图（点采样、不压缩、没有 mipmap）和用它的材质。</summary>
    static Material PaletteMaterial()
    {
        string texPath = Dir + "/DriverHatPalette.png";
        var tex = new Texture2D(Palette.Length * CellPixels, CellPixels, TextureFormat.RGBA32, false);
        for (int x = 0; x < tex.width; x++)
            for (int y = 0; y < tex.height; y++)
                tex.SetPixel(x, y, Palette[x / CellPixels]);
        tex.Apply();
        System.IO.File.WriteAllBytes(texPath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(texPath, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
        if (importer.filterMode != FilterMode.Point || importer.mipmapEnabled || importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.filterMode = FilterMode.Point;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
        }
        string path = Dir + "/M_DriverHat.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(m, path);
        }
        m.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        m.SetColor("_BaseColor", Color.white);
        m.SetFloat("_Smoothness", 0.3f);
        m.SetFloat("_Metallic", 0f);
        EditorUtility.SetDirty(m);
        return m;
    }

    // ───────── 零件 ─────────

    /// <summary>帽顶前高后低：帽墙上沿以上的部分按前后位置抬高或压低。</summary>
    static Vector3 Tilted(Vector3 p) => new Vector3(p.x, p.y + (p.z > 0f ? p.z * Tilt : p.z * Tilt * 0.3f), p.z);

    static Vector3 Ring(float radius, float y, int i) =>
        new Vector3(Mathf.Sin(i * Mathf.PI * 2f / Around) * radius, y, Mathf.Cos(i * Mathf.PI * 2f / Around) * radius);

    /// <summary>把几圈点连成一个旋转面（每圈 Around 个点，首尾相接）。rings 从下往上排。</summary>
    static void Lathe(Part part, List<Vector3[]> rings)
    {
        int start = part.v.Count;
        foreach (var ring in rings) part.v.AddRange(ring);
        for (int r = 0; r + 1 < rings.Count; r++)
            for (int i = 0; i < Around; i++)
            {
                int a = start + r * Around + i, b = start + r * Around + (i + 1) % Around;
                int c = a + Around, d = b + Around;
                part.t.Add(a); part.t.Add(b); part.t.Add(c);
                part.t.Add(b); part.t.Add(d); part.t.Add(c);
            }
    }

    static Vector3[] RingOf(float radius, float y, bool tilt)
    {
        var ring = new Vector3[Around];
        for (int i = 0; i < Around; i++)
        {
            var p = Ring(radius, y, i);
            ring[i] = tilt ? Tilted(p) : p;
        }
        return ring;
    }

    static void Band()
    {
        // 帽墙：略微上大下小的一圈；上沿跟着帽顶一起倾斜，和帽顶接上
        Lathe(Parts[Navy], new List<Vector3[]>
        {
            RingOf(BandRadius - 0.01f, BandBottom, false),
            RingOf(BandRadius, BandBottom + 0.02f, false),
            RingOf(BandRadius + 0.015f, BandTop, true),
        });
    }

    /// <summary>帽墙底下封一圈（朝下的环面）：帽墙比头顶的圆弧宽，不封的话从下面能看进帽子里。</summary>
    static void Underside()
    {
        var part = Parts[Navy];
        int start = part.v.Count;
        for (int i = 0; i < Around; i++)
        {
            part.v.Add(Ring(BandRadius - 0.01f, BandBottom, i));
            part.v.Add(Ring(0.2f, BandBottom, i));
        }
        for (int i = 0; i < Around; i++)
        {
            int a = start + i * 2, b = start + (i + 1) % Around * 2;
            Quad(part, a, a + 1, b + 1, b);
        }
    }

    static void Crown()
    {
        // 帽顶：从帽墙上沿向外张开到外沿，外沿是圆角，顶面微微鼓起
        float y0 = BandTop, y1 = BandTop + RimLift;
        var rings = new List<Vector3[]>
        {
            RingOf(BandRadius + 0.015f, y0, true),
            RingOf(Mathf.Lerp(BandRadius, RimRadius, 0.6f), y0 + RimLift * 0.45f, true),
            RingOf(RimRadius - 0.02f, y1 - 0.035f, true),
            RingOf(RimRadius, y1, true),
            RingOf(RimRadius - 0.03f, y1 + 0.045f, true),
            RingOf(RimRadius * 0.74f, y1 + 0.1f, true),
            RingOf(RimRadius * 0.38f, y1 + 0.135f, true),
        };
        Lathe(Parts[White], rings);
        // 顶面中心封口
        var part = Parts[White];
        int last = part.v.Count - Around, center = part.v.Count;
        part.v.Add(Tilted(new Vector3(0f, y1 + 0.145f, 0f)));
        for (int i = 0; i < Around; i++)
        {
            part.t.Add(last + i); part.t.Add(last + (i + 1) % Around); part.t.Add(center);
        }
    }

    static void Visor()
    {
        // 帽檐：前面一段月牙，中间伸得最远，往两边收窄；上下两面加外沿一圈
        var part = Parts[Navy];
        const int n = 14;
        const float thick = 0.03f;
        int start = part.v.Count;
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.Lerp(-VisorHalfAngle, VisorHalfAngle, i / (float)n) * Mathf.Deg2Rad;
            float w = Mathf.Max(0f, Mathf.Cos(a / (VisorHalfAngle * Mathf.Deg2Rad) * Mathf.PI * 0.5f)); // 中间 1，两端 0（两端可能算出极小的负数，开方会变成 NaN）
            float reach = VisorReach * Mathf.Pow(w, 0.6f);
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            Vector3 inner = dir * (BandRadius - 0.02f) + Vector3.up * (BandBottom + 0.02f);
            Vector3 outer = dir * (BandRadius + reach) + Vector3.up * (BandBottom + 0.02f - VisorDrop * Mathf.Pow(w, 0.6f));
            part.v.Add(inner);                       // 0 上内
            part.v.Add(outer);                       // 1 上外
            part.v.Add(outer + Vector3.down * thick); // 2 下外
            part.v.Add(inner + Vector3.down * thick); // 3 下内
        }
        for (int i = 0; i < n; i++)
        {
            int a = start + i * 4, b = a + 4;
            Quad(part, a, a + 1, b + 1, b);         // 上面
            Quad(part, a + 1, a + 2, b + 2, b + 1); // 外沿
            Quad(part, a + 2, a + 3, b + 3, b + 2); // 下面
        }
    }

    static void Quad(Part part, int a, int b, int c, int d)
    {
        part.t.Add(a); part.t.Add(b); part.t.Add(c);
        part.t.Add(a); part.t.Add(c); part.t.Add(d);
    }

    static void Braid()
    {
        // 编绳（金色）：帽檐上方、贴着帽墙的一串斜着的小椭球，一左一右交错，看起来像麻花辫；两头各一颗圆扣
        var part = Parts[Gold];
        const int beads = 15;
        float y = BandBottom + 0.055f, radius = BandRadius + 0.03f;
        for (int i = 0; i < beads; i++)
        {
            float a = Mathf.Lerp(-VisorHalfAngle + 6f, VisorHalfAngle - 6f, i / (float)(beads - 1)) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            Vector3 tangent = new Vector3(dir.z, 0f, -dir.x);
            var rot = Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 0f, i % 2 == 0 ? 38f : -38f);
            Blob(part, dir * radius + Vector3.up * y, rot, new Vector3(0.062f, 0.036f, 0.034f));
        }
        foreach (float side in new[] { -1f, 1f })
        {
            float a = side * (VisorHalfAngle + 1f) * Mathf.Deg2Rad;
            Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            Blob(part, dir * (radius + 0.005f) + Vector3.up * y, Quaternion.identity, Vector3.one * 0.05f);
        }
    }

    /// <summary>一个低面数的椭球（6 段 × 4 圈），radii 是三个轴的半径。</summary>
    static void Blob(Part part, Vector3 center, Quaternion rotation, Vector3 radii)
    {
        const int seg = 6, rings = 4;
        int start = part.v.Count;
        part.v.Add(center + rotation * new Vector3(0f, radii.y, 0f));
        for (int r = 1; r < rings; r++)
        {
            float phi = Mathf.PI * r / rings;
            for (int s = 0; s < seg; s++)
            {
                float th = Mathf.PI * 2f * s / seg;
                part.v.Add(center + rotation * new Vector3(Mathf.Sin(phi) * Mathf.Cos(th) * radii.x, Mathf.Cos(phi) * radii.y, Mathf.Sin(phi) * Mathf.Sin(th) * radii.z));
            }
        }
        int bottom = part.v.Count;
        part.v.Add(center + rotation * new Vector3(0f, -radii.y, 0f));
        for (int s = 0; s < seg; s++)
        {
            int n = (s + 1) % seg;
            part.t.Add(start); part.t.Add(start + 1 + n); part.t.Add(start + 1 + s);
            for (int r = 0; r < rings - 2; r++)
            {
                int a = start + 1 + r * seg + s, b = start + 1 + r * seg + n;
                Quad(part, a, b, b + seg, a + seg);
            }
            int last = start + 1 + (rings - 2) * seg;
            part.t.Add(bottom); part.t.Add(last + s); part.t.Add(last + n);
        }
    }

    static void Badge()
    {
        // 圆徽章（金色）：贴在帽顶正面的斜面上，一个圆盘加一圈凸起的边
        var part = Parts[Gold];
        // 斜面上的位置和朝向：取帽顶正前方那条线上两点
        Vector3 low = Tilted(new Vector3(0f, BandTop + 0.01f, BandRadius + 0.02f));
        Vector3 high = Tilted(new Vector3(0f, BandTop + RimLift - 0.035f, RimRadius - 0.02f));
        Vector3 along = (high - low).normalized;
        Vector3 normal = Vector3.Cross(Vector3.right, along).normalized;
        if (normal.z < 0f) normal = -normal;
        Vector3 center = Vector3.Lerp(low, high, 0.56f) + normal * 0.012f;
        var rot = Quaternion.LookRotation(normal, along);
        const int seg = 14;
        const float radius = 0.13f;
        // 外圈：一个矮圆台
        int start = part.v.Count;
        for (int i = 0; i < seg; i++)
        {
            float a = i * Mathf.PI * 2f / seg;
            Vector3 d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            part.v.Add(center + rot * (d * radius));                                 // 底边
            part.v.Add(center + rot * (d * (radius - 0.012f) + Vector3.forward * 0.03f)); // 外圈顶
            part.v.Add(center + rot * (d * (radius * 0.62f) + Vector3.forward * 0.03f));  // 内圈顶
            part.v.Add(center + rot * (d * (radius * 0.55f) + Vector3.forward * 0.014f)); // 凹下去的盘面
        }
        int hub = part.v.Count;
        part.v.Add(center + rot * (Vector3.forward * 0.024f));
        for (int i = 0; i < seg; i++)
        {
            int a = start + i * 4, b = start + (i + 1) % seg * 4;
            Quad(part, a, b, b + 1, a + 1);
            Quad(part, a + 1, b + 1, b + 2, a + 2);
            Quad(part, a + 2, b + 2, b + 3, a + 3);
            part.t.Add(a + 3); part.t.Add(b + 3); part.t.Add(hub);
        }
    }
}
