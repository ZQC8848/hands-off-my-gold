using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 把墙壁修复枪放进现在打开的场景（CallMeMerlin/Setup Repair Gun）：建材质（机身的调色板材质、枪口的发光材质、
/// 扫描光的材质），在场景里放一个 RepairGun 物体并接好引用。可以重复运行。
/// </summary>
public static class RepairGunSetup
{
    const string Dir = "Assets/Models/RepairGun/";

    [MenuItem("CallMeMerlin/Setup Repair Gun")]
    public static void Setup()
    {
        var palette = AssetImporter.GetAtPath(Dir + "RepairGunPalette.png") as TextureImporter;
        if (palette != null && (palette.filterMode != FilterMode.Point || palette.mipmapEnabled))
        {
            palette.filterMode = FilterMode.Point;
            palette.mipmapEnabled = false;
            palette.textureCompression = TextureImporterCompression.Uncompressed;
            palette.SaveAndReimport();
        }
        var body = Material(Dir + "RepairGunPalette.mat", "Universal Render Pipeline/Lit");
        body.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(Dir + "RepairGunPalette.png"));
        body.SetColor("_BaseColor", Color.white);
        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.2f);
        var glow = Material(Dir + "RepairGunGlow.mat", "Universal Render Pipeline/Unlit");
        glow.SetColor("_BaseColor", new Color(0.30f, 0.85f, 1f));
        var beam = Material(Dir + "RepairBeam.mat", "CallMeMerlin/RepairBeam");
        beam.SetColor("_Color", new Color(0.30f, 0.85f, 1f, 1f));
        foreach (var m in new[] { body, glow, beam })
            EditorUtility.SetDirty(m);
        AssetDatabase.SaveAssets();

        var gun = Object.FindFirstObjectByType<RepairGun>(FindObjectsInactive.Include);
        if (gun == null)
        {
            var go = new GameObject("RepairGun");
            Undo.RegisterCreatedObjectUndo(go, "Setup Repair Gun");
            gun = go.AddComponent<RepairGun>();
        }
        gun.model = AssetDatabase.LoadAssetAtPath<GameObject>(Dir + "RepairGunModel.fbx");
        gun.bodyMaterial = body;
        gun.glowMaterial = glow;
        gun.beamMaterial = beam;
        gun.holdEuler = new Vector3(58f, 0f, 0f);       // 握把和手柄的握把重合（见 RepairGun.holdEuler）
        EditorUtility.SetDirty(gun);
        EditorSceneManager.MarkSceneDirty(gun.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 修复枪放好了：模型 {(gun.model != null ? gun.model.name : "没找到")}，归玩家 {gun.owned}，价格 {gun.price}");
        SetupHammer(beam);
        SetupBow();
        SetupVisor();
        SetupMagnet();
        // 描边要把同一位置的法线合并平均（不然硬边推出去会裂开），网格得能读
        foreach (var path in new[] { Dir + "RepairGunModel.fbx", "Assets/Models/Weapons/StoneHammer.fbx", "Assets/Models/Weapons/ThunderBow.fbx" })
        {
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi != null && !mi.isReadable)
            {
                mi.isReadable = true;
                mi.SaveAndReimport();
            }
        }
    }

    /// <summary>
    /// 激光墨镜（玩法还没做，这里只备好材质）：镜框和镜腿用 LaserVisor.mat（颜色贴图加发光贴图），
    /// 镜片（模型里单独的物体 Lens）用 VisorLens.mat：红色的有色玻璃，见 VisorLens.shader。
    /// </summary>
    /// <summary>金币磁铁：调色板材质、吸力范围的材质（MagnetField），场景里放一个 CoinMagnet。</summary>
    static void SetupMagnet()
    {
        const string dir = "Assets/Models/Weapons/";
        var palette = AssetImporter.GetAtPath(dir + "CoinMagnetPalette.png") as TextureImporter;
        if (palette != null && (palette.filterMode != FilterMode.Point || palette.mipmapEnabled))
        {
            palette.filterMode = FilterMode.Point;
            palette.mipmapEnabled = false;
            palette.textureCompression = TextureImporterCompression.Uncompressed;
            palette.SaveAndReimport();
        }
        var mi = AssetImporter.GetAtPath(dir + "CoinMagnet.fbx") as ModelImporter;
        if (mi != null && !mi.isReadable)
        {
            mi.isReadable = true;       // 描边要合并法线，网格得能读
            mi.SaveAndReimport();
        }
        var body = Material(dir + "CoinMagnet.mat", "Universal Render Pipeline/Lit");
        body.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "CoinMagnetPalette.png"));
        body.SetColor("_BaseColor", Color.white);
        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.3f);
        var field = Material(dir + "MagnetField.mat", "CallMeMerlin/MagnetField");
        EditorUtility.SetDirty(body);
        EditorUtility.SetDirty(field);
        AssetDatabase.SaveAssets();
        var magnet = Object.FindFirstObjectByType<CoinMagnet>(FindObjectsInactive.Include);
        if (magnet == null)
        {
            var go = new GameObject("CoinMagnet");
            Undo.RegisterCreatedObjectUndo(go, "Setup Coin Magnet");
            magnet = go.AddComponent<CoinMagnet>();
        }
        magnet.model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "CoinMagnet.fbx");
        magnet.bodyMaterial = body;
        magnet.fieldMaterial = field;
        // 球的颜色（场景里存着数，改默认值不会跟着变，所以在这里写明）
        magnet.fieldColor = new Color(1f, 0.78f, 0.1f, 0.025f);
        magnet.fieldRim = new Color(1f, 0.86f, 0.35f, 0.38f);
        magnet.coverColor = new Color(1f, 0.78f, 0.1f, 0.11f);
        magnet.coverEdge = new Color(1f, 0.9f, 0.45f, 0.7f);
        EditorUtility.SetDirty(magnet);
        EditorSceneManager.MarkSceneDirty(magnet.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 金币磁铁放好了：模型 {(magnet.model != null ? magnet.model.name : "没找到")}，归玩家 {magnet.owned}，价格 {magnet.price}");
    }

    static void SetupVisor()
    {
        const string dir = "Assets/Models/Weapons/";
        var body = Material(dir + "LaserVisor.mat", "Universal Render Pipeline/Lit");
        body.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "LaserVisor_BaseColor.png"));
        body.SetColor("_BaseColor", Color.white);
        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.25f);
        body.EnableKeyword("_EMISSION");
        body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        body.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "LaserVisor_Emission.png"));
        body.SetColor("_EmissionColor", Color.white * 0.6f);
        var lens = Material(dir + "VisorLens.mat", "CallMeMerlin/VisorLens");
        lens.SetColor("_Color", new Color(1f, 0.08f, 0.10f, 0.55f));
        lens.SetColor("_RimColor", new Color(1f, 0.45f, 0.40f, 0.75f));
        EditorUtility.SetDirty(body);
        EditorUtility.SetDirty(lens);
        AssetDatabase.SaveAssets();
        // 激光和指示圈：和弓的光同一个着色器，颜色由网格的顶点色定；戴上之后的全屏滤镜
        var beam = Material(dir + "VisorBeam.mat", "CallMeMerlin/RepairBeam");
        beam.SetColor("_Color", Color.white);
        beam.SetFloat("_Intensity", 1.7f);
        var filter = Material(dir + "VisorFilter.mat", "CallMeMerlin/VisorFilter");
        filter.SetColor("_Color", new Color(1f, 0.08f, 0.10f, 0.16f));
        var scorch = Material(dir + "VisorScorch.mat", "CallMeMerlin/Scorch");
        EditorUtility.SetDirty(beam);
        EditorUtility.SetDirty(filter);
        EditorUtility.SetDirty(scorch);
        AssetDatabase.SaveAssets();
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "LaserVisor.fbx");
        bool hasLens = model != null && model.transform.Find("Lens") != null;
        var mi = AssetImporter.GetAtPath(dir + "LaserVisor.fbx") as ModelImporter;
        if (mi != null && !mi.isReadable)
        {
            mi.isReadable = true;       // 描边要合并法线，网格得能读
            mi.SaveAndReimport();
        }
        var visor = Object.FindFirstObjectByType<LaserVisor>(FindObjectsInactive.Include);
        if (visor == null)
        {
            var go = new GameObject("LaserVisor");
            Undo.RegisterCreatedObjectUndo(go, "Setup Laser Visor");
            visor = go.AddComponent<LaserVisor>();
        }
        visor.model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "LaserVisor.fbx");
        visor.bodyMaterial = body;
        visor.lensMaterial = lens;
        visor.beamMaterial = beam;
        visor.filterMaterial = filter;
        visor.scorchMaterial = scorch;
        visor.range = 300f;             // 射程不设上限（用户 2026-11-24）
        EditorUtility.SetDirty(visor);
        EditorSceneManager.MarkSceneDirty(visor.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 激光墨镜放好了：模型 {(model != null ? "有" : "没找到")}，镜片物体 {(hasLens ? "有" : "没有（要重新跑 process_tripo.py visor）")}，归玩家 {visor.owned}，价格 {visor.price}");
    }

    /// <summary>雷电弓：材质（带发光贴图）、弦和箭的光的材质（同一个着色器，颜色由网格的顶点色定），场景里放一个 ThunderBow。</summary>
    static void SetupBow()
    {
        const string dir = "Assets/Models/Weapons/";
        var body = Material(dir + "ThunderBow.mat", "Universal Render Pipeline/Lit");
        body.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "ThunderBow_BaseColor.png"));
        body.SetColor("_BaseColor", Color.white);
        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.25f);
        body.EnableKeyword("_EMISSION");
        body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        body.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "ThunderBow_Emission.png"));
        body.SetColor("_EmissionColor", Color.white * 0.7f);
        var bolt = Material(dir + "ThunderBolt.mat", "CallMeMerlin/RepairBeam");
        bolt.SetColor("_Color", Color.white);
        bolt.SetFloat("_Intensity", 1.6f);
        EditorUtility.SetDirty(body);
        EditorUtility.SetDirty(bolt);
        AssetDatabase.SaveAssets();
        var bow = Object.FindFirstObjectByType<ThunderBow>(FindObjectsInactive.Include);
        if (bow == null)
        {
            var go = new GameObject("ThunderBow");
            Undo.RegisterCreatedObjectUndo(go, "Setup Thunder Bow");
            bow = go.AddComponent<ThunderBow>();
        }
        bow.model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "ThunderBow.fbx");
        bow.bodyMaterial = body;
        bow.boltMaterial = bolt;
        bow.holdEuler = new Vector3(68f, 0f, 0f);       // 弓把和手柄的握把重合
        bow.orbDamage = 20f;                            // 光球刚好打死一个满血的普通小人，球里不衰减
        bow.orbEdge = 1f;
        // 弓把在模型原点前面 7 厘米：能握的一段和拳心的位置都挪到弓把上
        bow.gripCenter = new Vector3(0f, 0f, 0.069f);
        bow.gripA = new Vector3(0f, -0.08f, 0.069f);
        bow.gripB = new Vector3(0f, 0.08f, 0.069f);
        // 弦的两头：按模型量出来的弓梢（水晶根部）
        bow.tipTop = new Vector3(0f, 0.345f, -0.090f);
        bow.tipBottom = new Vector3(0f, -0.282f, -0.065f);
        EditorUtility.SetDirty(bow);
        EditorSceneManager.MarkSceneDirty(bow.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 雷电弓放好了：模型 {(bow.model != null ? bow.model.name : "没找到")}，归玩家 {bow.owned}，价格 {bow.price}");
    }

    /// <summary>石之锤：材质（带发光贴图）、冲击波的材质（和修复枪的光同一个着色器，琥珀色），场景里放一个 StoneHammer。</summary>
    static void SetupHammer(Material beam)
    {
        const string dir = "Assets/Models/Weapons/";
        var body = Material(dir + "StoneHammer.mat", "Universal Render Pipeline/Lit");
        body.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "StoneHammer_BaseColor.png"));
        body.SetColor("_BaseColor", Color.white);
        body.SetFloat("_Metallic", 0f);
        body.SetFloat("_Smoothness", 0.2f);
        body.EnableKeyword("_EMISSION");
        body.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        body.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(dir + "StoneHammer_Emission.png"));
        body.SetColor("_EmissionColor", Color.white * 0.5f);
        var wave = Material(dir + "HammerWave.mat", "CallMeMerlin/RepairBeam");
        wave.SetColor("_Color", new Color(1f, 0.74f, 0.18f, 1f));
        wave.SetFloat("_Intensity", 1.8f);
        EditorUtility.SetDirty(body);
        EditorUtility.SetDirty(wave);
        AssetDatabase.SaveAssets();
        var hammer = Object.FindFirstObjectByType<StoneHammer>(FindObjectsInactive.Include);
        if (hammer == null)
        {
            var go = new GameObject("StoneHammer");
            Undo.RegisterCreatedObjectUndo(go, "Setup Stone Hammer");
            hammer = go.AddComponent<StoneHammer>();
        }
        hammer.model = AssetDatabase.LoadAssetAtPath<GameObject>(dir + "StoneHammer.fbx");
        hammer.bodyMaterial = body;
        hammer.waveMaterial = wave;
        hammer.holdEuler = new Vector3(-22f, 0f, 0f);   // 柄和手柄的握把重合
        hammer.blastDamage = 20f;                       // 石爆刚好打死一个满血的普通小人
        // 震动（用户 2026-11-24）：击中一下短促的强震（脆），石爆的余震（闷），挥动的轻震保留
        hammer.impactSeconds = new Vector2(0.08f, 0.12f);
        hammer.impactQuiet = 0.25f;
        hammer.impactHz = 300;
        hammer.rumbleHz = 60;
        hammer.swingHz = 150;
        hammer.rumbleDelay = 0.04f;
        hammer.rumbleSeconds = 0.5f;
        hammer.rumbleAmp = new Vector2(0.75f, 0.15f);
        hammer.swingBuzz = 0.2f;
        // 场景里存着旧的数：冲击波的范围改成跟着速度变得更明显（用户 2026-11-24）
        hammer.waveRadiusMin = 0.4f;
        hammer.waveRadiusMax = 1.8f;
        hammer.blastPrefab = AssetDatabase.LoadAssetAtPath<PixPlays.ElementalVFX.BaseVfx>("Assets/PixPlays/ElementalBlastVFX/EarthBlast/Version_URP/EarthBlast.prefab");
        if (hammer.blastPrefab == null)
            Debug.LogWarning("[RepairGunSetup] 没找到 EarthBlast.prefab，重砸时没有石爆的特效");
        EditorUtility.SetDirty(hammer);
        EditorSceneManager.MarkSceneDirty(hammer.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 石之锤放好了：模型 {(hammer.model != null ? hammer.model.name : "没找到")}，归玩家 {hammer.owned}，价格 {hammer.price}");
    }

    static Material Material(string path, string shaderName)
    {
        var shader = Shader.Find(shaderName);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
            mat.shader = shader;
        return mat;
    }
}
