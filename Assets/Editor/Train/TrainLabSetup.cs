using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 生成程序化火车用的共享资源和测试场景，可以重复运行：
///  - Assets/Train/TrainPalette.png（按 TrainPalette.Colors 生成的 4×4 调色板）和 TrainPalette.mat（URP Lit）
///  - Assets/Train/RailSpec.asset（轨距等共用尺寸）
///  - Assets/Scenes/TrainLab.unity：一段 4 m 直轨 + 火车头（驾驶室里站着司机小人）+ 一节车厢，用来看轮轨贴合、驾驶室净空和墙高滑条。
///    进入 Play 模式后 TrackRunner 让整列车沿轨道循环行驶，车轮和连杆由各车的 WheelSpin 按行驶距离转动。
/// </summary>
static class TrainLabSetup
{
    const string Dir = "Assets/Train";
    const string PalettePath = Dir + "/TrainPalette.png";
    const string MaterialPath = Dir + "/TrainPalette.mat";
    const string SpecPath = Dir + "/RailSpec.asset";
    const string ScenePath = "Assets/Scenes/TrainLab.unity";
    const string DriverPrefabPath = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/character (soldier hat).prefab";
    /// <summary>小人的统一缩放。原来是 0.2（设计文档 §10.9 性能预算按"约 0.2 倍"估算）；为了让火车头驾驶室矮一些、比例更像卡通火车，改成 0.14。</summary>
    public const float MinionScale = 0.14f;

    [MenuItem("Tools/Train/Setup Train Lab")]
    public static void Run()
    {
        var (material, spec) = EnsureAssets();
        BuildScene(material, spec);
        Debug.Log("[TrainLabSetup] done");
    }

    internal static (Material, RailSpec) EnsureAssets()
    {
        Directory.CreateDirectory(Dir);
        var material = EnsurePaletteMaterial();
        var spec = AssetDatabase.LoadAssetAtPath<RailSpec>(SpecPath);
        if (spec == null)
        {
            spec = ScriptableObject.CreateInstance<RailSpec>();
            AssetDatabase.CreateAsset(spec, SpecPath);
        }
        AssetDatabase.SaveAssets();
        return (material, spec);
    }

    /// <summary>给列车加上站点布置：起终点门架和装金币站（模型来自 Assets/Train/Models）。</summary>
    internal static TrackStations AddStations(GameObject host, RoomTrackGenerator track, TrackRunner runner, Transform[] cars, Material material)
    {
        var st = host.AddComponent<TrackStations>();
        st.track = track;
        st.runner = runner;
        st.locomotive = cars[0].GetComponent<LocomotiveGenerator>();
        st.wagon = cars[1].GetComponent<MineWagonGenerator>();
        st.pile = cars[1].GetComponentInChildren<CoinPileGenerator>(true);
        // 车上的金币：显示用金币堆，数量和拿取由 WagonCoins 管理；开局空车
        st.coins = cars[1].GetComponent<WagonCoins>();
        if (st.coins == null)
            st.coins = cars[1].gameObject.AddComponent<WagonCoins>();
        st.coins.coinMaterial = material;
        if (st.pile != null)
        {
            st.pile.enabled = true;
            st.pile.SetCoins(0);
        }
        st.stationModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Train/Models/CoinStation.fbx");
        st.gateModel = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Train/Models/FinishGate.fbx");
        st.paletteMaterial = material;
        return st;
    }

    /// <summary>火车头（带司机）+ 一节装金币的车厢，沿 +Z 摆成一条直线、挂钩对齐。返回两节车。</summary>
    internal static Transform[] BuildConsist(Scene scene, Material material, RailSpec spec, Vector3 locoPosition)
    {
        var loco = new GameObject("Locomotive", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(loco, scene);
        loco.transform.position = locoPosition;
        var lg = loco.AddComponent<LocomotiveGenerator>();
        lg.rail = spec;
        lg.paletteMaterial = material;
        lg.Rebuild();
        var driverPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DriverPrefabPath);
        if (driverPrefab != null)
        {
            var driver = (GameObject)PrefabUtility.InstantiatePrefab(driverPrefab, scene);
            driver.name = "Driver";
            driver.transform.SetParent(loco.transform.Find("Driver"), false);
            driver.transform.localScale = Vector3.one * MinionScale;
            DriverHatBuilder.Build();
            DriverHatBuilder.Dress(driver); // 海军蓝的身体、平静的表情、白色大檐帽
        }

        var wagon = new GameObject("MineWagon", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(wagon, scene);
        var wg = wagon.AddComponent<MineWagonGenerator>();
        wg.rail = spec;
        wg.paletteMaterial = material;
        wg.Rebuild();
        // 车厢前挂钩环和火车头后挂钩环重合
        float wagonFrontRing = wg.chassisLength * 0.5f + 0.065f;
        Vector3 ring = loco.transform.TransformPoint(loco.transform.Find("RearCoupler").localPosition);
        wagon.transform.position = new Vector3(locoPosition.x, locoPosition.y, ring.z - wagonFrontRing);
        var pile = wagon.transform.Find("CoinPile").gameObject.AddComponent<CoinPileGenerator>();
        pile.wagon = wg;
        pile.paletteMaterial = material;
        pile.Rebuild();
        return new[] { loco.transform, wagon.transform };
    }

    internal static Material EnsurePaletteMaterial()
    {
        int n = TrainPalette.Size;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var pixels = new Color32[n * n];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = i < TrainPalette.Colors.Length ? TrainPalette.Colors[i] : new Color32(255, 0, 255, 255);
        tex.SetPixels32(pixels);
        File.WriteAllBytes(PalettePath, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(PalettePath);

        var importer = (TextureImporter)AssetImporter.GetAtPath(PalettePath);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Point;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(PalettePath));
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Smoothness", 0.15f);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void BuildScene(Material material, RailSpec spec)
    {
        var active = SceneManager.GetActiveScene();
        Scene scene = File.Exists(ScenePath)
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);

        foreach (var go in scene.GetRootGameObjects())
            Object.DestroyImmediate(go);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        light.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
        SceneManager.MoveGameObjectToScene(light.gameObject, scene);

        var track = new GameObject("TrackSegment", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(track, scene);
        var tg = track.AddComponent<TrackSegmentGenerator>();
        tg.rail = spec;
        tg.length = 4.0f;
        tg.paletteMaterial = material;
        tg.Rebuild();

        var cars = BuildConsist(scene, material, spec, new Vector3(0f, spec.RailTop, 0.45f)); // 原点在轨顶

        var runner = new GameObject("TrackRunner").AddComponent<TrackRunner>();
        SceneManager.MoveGameObjectToScene(runner.gameObject, scene);
        runner.track = tg;
        runner.cars = cars;

        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.transform.position = new Vector3(1.6f, 1.0f, 1.6f);
        cam.transform.LookAt(new Vector3(0f, 0.25f, 0.1f));
        cam.nearClipPlane = 0.01f;
        SceneManager.MoveGameObjectToScene(cam.gameObject, scene);

        EditorSceneManager.SaveScene(scene, ScenePath);
        if (scene != active)
            EditorSceneManager.CloseScene(scene, true);
    }
}
