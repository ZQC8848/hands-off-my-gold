using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 生成程序化火车用的共享资源和测试场景，可以重复运行：
///  - Assets/Train/TrainPalette.png（按 TrainPalette.Colors 生成的 4×4 调色板）和 TrainPalette.mat（URP Lit）
///  - Assets/Train/RailSpec.asset（轨距等共用尺寸）
///  - Assets/Scenes/TrainLab.unity：一段直轨 + 火车头（驾驶室里站着司机小人）+ 一节车厢，用来看轮轨贴合、驾驶室净空和墙高滑条
/// </summary>
static class TrainLabSetup
{
    const string Dir = "Assets/Train";
    const string PalettePath = Dir + "/TrainPalette.png";
    const string MaterialPath = Dir + "/TrainPalette.mat";
    const string SpecPath = Dir + "/RailSpec.asset";
    const string ScenePath = "Assets/Scenes/TrainLab.unity";
    const string DriverPrefabPath = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/character (soldier hat).prefab";
    /// <summary>小人的统一缩放，和设计文档 §10.9 性能预算里的"约 0.2 倍"一致。</summary>
    public const float MinionScale = 0.2f;

    [MenuItem("Tools/Train/Setup Train Lab")]
    public static void Run()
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
        BuildScene(material, spec);
        Debug.Log("[TrainLabSetup] done");
    }

    static Material EnsurePaletteMaterial()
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
        tg.length = 2.0f;
        tg.paletteMaterial = material;
        tg.Rebuild();

        var loco = new GameObject("Locomotive", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(loco, scene);
        loco.transform.position = new Vector3(0f, spec.RailTop, 0.45f); // 原点在轨顶
        var lg = loco.AddComponent<LocomotiveGenerator>();
        lg.rail = spec;
        lg.paletteMaterial = material;
        lg.Rebuild();
        var driverPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(DriverPrefabPath);
        if (driverPrefab != null)
        {
            var driver = (GameObject)PrefabUtility.InstantiatePrefab(driverPrefab, scene);
            driver.name = "Driver (soldier hat)";
            driver.transform.SetParent(loco.transform.Find("Driver"), false);
            driver.transform.localScale = Vector3.one * MinionScale;
        }

        var wagon = new GameObject("MineWagon", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(wagon, scene);
        var wg = wagon.AddComponent<MineWagonGenerator>();
        wg.rail = spec;
        wg.paletteMaterial = material;
        wg.Rebuild();
        // 车厢前挂钩环和火车头后挂钩环重合
        float wagonFrontRing = wg.chassisLength * 0.5f + 0.065f;
        wagon.transform.position = loco.transform.TransformPoint(loco.transform.Find("RearCoupler").localPosition)
            - new Vector3(0f, 0f, wagonFrontRing);
        wagon.transform.position = new Vector3(0f, spec.RailTop, wagon.transform.position.z);
        var pile = wagon.transform.Find("CoinPile").gameObject.AddComponent<CoinPileGenerator>();
        pile.wagon = wg;
        pile.paletteMaterial = material;
        pile.Rebuild();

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
