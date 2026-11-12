using UnityEditor;
using UnityEngine;

/// <summary>
/// 法杖的美术资源：调色板材质（WandPalette，照抄火车调色板材质的设置，只换贴图），
/// 四个模型（Blender 脚本 ~/Assets/CallMeMerlin/Models/build_wands.py 导出）的导入设置。
/// </summary>
public static class WandSetup
{
    public const string Dir = "Assets/Wands";
    public const string MaterialPath = Dir + "/WandPalette.mat";
    public static readonly string[] Names = { "Fire", "Water", "Wind", "Earth" };

    public static string ModelPath(string name) => $"{Dir}/Models/Wand_{name}.fbx";

    [MenuItem("Tools/Wands/Import Wand Models")]
    public static void Import()
    {
        AssetDatabase.Refresh();
        const string texPath = Dir + "/WandPalette.png";
        var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
        ti.filterMode = FilterMode.Point;
        ti.mipmapEnabled = false;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.SaveAndReimport();
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (mat == null)
        {
            mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Train/TrainPalette.mat")) { name = "WandPalette" };
            AssetDatabase.CreateAsset(mat, MaterialPath);
        }
        mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_MainTex"))
            mat.SetTexture("_MainTex", tex);
        EditorUtility.SetDirty(mat);
        AssetDatabase.SaveAssets();

        foreach (string n in Names)
        {
            var mi = (ModelImporter)AssetImporter.GetAtPath(ModelPath(n));
            mi.bakeAxisConversion = true;
            mi.importAnimation = false;
            mi.importCameras = false;
            mi.importLights = false;
            mi.isReadable = true;   // 悬浮描边要在运行时读顶点、平滑法线
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "WandPalette"), mat);
            mi.SaveAndReimport();
        }
    }

    /// <summary>
    /// 给玩家配上手柄玩法（可以重复运行）：一只手拿法杖（火杖和风杖两根，握着哪根用哪根；扳机发射，杖身可以敲），另一只手空着（握键抓小人、拿金币）。
    /// 原来读手部追踪的抓取组件会被换掉。
    /// </summary>
    public static void AddPlayerHands(GameObject root, bool wandInLeftHand = false)
    {
        foreach (var c in root.GetComponents<CoinGrabber>()) Object.DestroyImmediate(c);
        foreach (var c in root.GetComponents<MinionGrabber>()) Object.DestroyImmediate(c);
        foreach (var c in root.GetComponents<Wand>()) Object.DestroyImmediate(c);
        var wandHand = wandInLeftHand ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
        var freeHand = wandInLeftHand ? UnityEngine.XR.Hands.Handedness.Right : UnityEngine.XR.Hands.Handedness.Left;

        // 火杖：点射火球，蓄满放光束。开局出现在手柄的位置
        var wand = AddWand(root, wandInLeftHand, MagicElement.Fire, "Fire");
        if (AssetDatabase.LoadAssetAtPath<GameObject>(WandBeamPath("Fire")) == null)
            BuildWandBeam("Fire");
        wand.beamPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(WandBeamPath("Fire")).GetComponent<PixPlays.ElementalVFX.BaseVfx>();

        // 风杖（用户 2026-11-10 定的数值，都是相对火杖）：风球伤害 0.8 倍、飞得快一倍、两发的间隔减半；
        // 蓄力 0.8 秒，蓄满放一阵风：大范围一次伤害（和风球一样大），把小人推开、倒地 0.5 秒。开局悬在手柄左边 25 厘米
        var wind = AddWand(root, wandInLeftHand, MagicElement.Wind, "Wind");
        wind.spawnOffset = new Vector3(wandInLeftHand ? 0.25f : -0.25f, 0f, 0.05f);
        wind.projectileDamageScale = 0.8f;
        wind.projectileSpeed = wand.projectileSpeed * 2f;
        wind.fireInterval = wand.fireInterval * 0.5f;
        wind.chargeTime = 0.8f;
        wind.circleFadeStart = 0.15f;
        wind.circleFadeEnd = 0.6f;
        wind.chargedAttack = Wand.ChargedAttack.Blast;
        wind.blastDownTime = 0.5f;
        // 用户 2026-11-12：实际生效的范围压到和特效一样大。特效（blastVfxRadius = 3.2）从正上方量：
        // 长约 3.3 米，2.5 米处半宽约 1.45 米（半角约 30°）。落点周围的额外范围取消。
        wind.blastRange = 3.3f;
        wind.blastAngle = 30f;
        wind.blastSplash = 0f;
        wind.blastVfxRadius = 3.2f;    // 特效的大小参数；实际看到的风锥长约 3.3 米
        wind.blastPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BuildWandWindBlast()).GetComponent<PixPlays.ElementalVFX.BaseVfx>();
        BuildWandWindBullet();

        var melee = root.AddComponent<MinionGrabber>();   // 拿杖的手：只用杖身敲
        melee.hand = wandHand;
        melee.wand = wand;

        root.AddComponent<MinionGrabber>().hand = freeHand;   // 空手：抓、扔、打
        // 两只手功能一样（用户 2026-11-12）：都能握任何一根杖、拿金币、抓小人。握着杖的那只手握键和扳机归杖用，不拿金币
        root.AddComponent<CoinGrabber>().hand = freeHand;
        root.AddComponent<CoinGrabber>().hand = wandHand;

        // 手部模型：PICO SDK 自带的握着手柄的手。握杖时手不动、手柄模型藏起来，杖摆在拳心里
        wand.gripOffset = ControllerHandVisual.PalmOffset(wandInLeftHand);
        foreach (var c in root.GetComponents<ControllerHandVisual>()) Object.DestroyImmediate(c);
        var wandVisual = root.AddComponent<ControllerHandVisual>();
        wandVisual.leftHand = wandInLeftHand;
        wandVisual.wand = wand;
        root.AddComponent<ControllerHandVisual>().leftHand = !wandInLeftHand;
    }

    /// <summary>加一根杖，填上所有元素共用的设置（模型、握的角度、描边、法阵）。</summary>
    static Wand AddWand(GameObject root, bool leftHand, MagicElement element, string modelName)
    {
        var wand = root.AddComponent<Wand>();
        wand.leftHand = leftHand;
        wand.element = element;
        wand.gripEuler = new Vector3(-10f, 0f, 0f);   // 相对手柄指的方向上翘 10°（真机上试过下压 35° 和 0°）
        wand.model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath(modelName));
        wand.outlineShader = AssetDatabase.LoadAssetAtPath<Shader>(Dir + "/Shaders/WandOutline.shader");
        // 法阵的贴图取自原来手势法阵的预制体（四种元素用的是同一组贴图，只是颜色不同）
        wand.circleShader = AssetDatabase.LoadAssetAtPath<Shader>(Dir + "/Shaders/WandCircle.shader");
        const string texDir = "Assets/Eric VFX Studio/Resource/Textures/";
        wand.circleTextures = new[]
        {
            AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + "m10_1.png"),
            AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + "circle2.PNG"),
            AssetDatabase.LoadAssetAtPath<Texture2D>(texDir + "S_C_DAVINT_02-3.png"),
        };
        return wand;
    }

    /// <summary>
    /// 把素材的预制体复制到 <paramref name="dest"/>。目标已经在的话只换文件内容、不动 .meta，GUID 保持不变。
    /// 以前是先删再复制，每重新生成一次 GUID 就换一个，场景和预制体里指向它的引用全部失效
    /// （2026-11-11：风杖的 blastPrefab 因此变空，一阵风的特效不出来）。
    /// </summary>
    static bool CopyKeepingGuid(string source, string dest)
    {
        if (!System.IO.File.Exists(dest))
            return AssetDatabase.CopyAsset(source, dest);
        if (!System.IO.File.Exists(source))
            return false;
        System.IO.File.Copy(source, dest, true);
        AssetDatabase.ImportAsset(dest, ImportAssetOptions.ForceUpdate);
        return true;
    }

    const string WandWindBlastPath = Dir + "/Vfx/WindBlast_Wand.prefab";

    /// <summary>
    /// 法杖用的一阵风特效：素材的 WindBlast 只按水平方向吹（勾了"忽略上下方向"），站着往地上指时风还是平着出去。
    /// 复制一份把这个选项关掉，风就沿着杖指的方向吹。原来的预制体不动。可以重复运行。
    /// </summary>
    public static string BuildWandWindBlast()
    {
        const string source = "Assets/PixPlays/ElementalBlastVFX/WindBlast/Version_URP/WindBlast.prefab";
        System.IO.Directory.CreateDirectory(Dir + "/Vfx");
        AssetDatabase.Refresh();
        if (!CopyKeepingGuid(source, WandWindBlastPath))
            return null;
        var root = PrefabUtility.LoadPrefabContents(WandWindBlastPath);
        var so = new SerializedObject(root.GetComponent<PixPlays.ElementalVFX.LocationVfx>());
        so.FindProperty("_IgnoreYDirection").boolValue = false;
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(root, WandWindBlastPath);
        PrefabUtility.UnloadPrefabContents(root);
        return WandWindBlastPath;
    }

    const string WandWindBulletPath = Dir + "/Vfx/WindBullet_Wand.prefab";

    /// <summary>
    /// 法杖用的风球特效：和火球一样，素材包的特效是给大场地做的（出手的那一下有 2 米，击中有 4 米多）。
    /// 复制一份，把出手特效缩到 0.25 倍（约半米）、击中特效缩到 0.15 倍（约 0.6 米），
    /// 再让玩家预制体里的弹体法术在风元素时改用它。原来的预制体不动。可以重复运行。
    /// </summary>
    public static string BuildWandWindBullet(float hitScale = 0.15f, float castScale = 0.25f)
    {
        const string source = "Assets/PixPlays/ElementalProjectiles/Windbullet/Version_URP/WindBullet.prefab";
        System.IO.Directory.CreateDirectory(Dir + "/Vfx");
        AssetDatabase.Refresh();
        if (!CopyKeepingGuid(source, WandWindBulletPath))
            return "copy failed";
        var root = PrefabUtility.LoadPrefabContents(WandWindBulletPath);
        var hit = root.transform.Find("WindbulletHit");
        hit.localScale = Vector3.one * hitScale;
        var cast = root.transform.Find("WindbulletCast");
        cast.localScale = Vector3.one * castScale;
        var parts = new System.Collections.Generic.List<ParticleSystem>(hit.GetComponentsInChildren<ParticleSystem>(true));
        parts.AddRange(cast.GetComponentsInChildren<ParticleSystem>(true));
        foreach (var ps in parts)
        {
            var main = ps.main;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;   // 根节点原来是 Local，不跟着缩
            main.maxParticles = Mathf.Min(main.maxParticles, 60);
        }
        PrefabUtility.SaveAsPrefabAsset(root, WandWindBulletPath);
        PrefabUtility.UnloadPrefabContents(root);

        var rig = PrefabUtility.LoadPrefabContents(RigPrefab);
        var eff = rig.GetComponentInChildren<ProjectileVfxEffect>(true);
        var so = new SerializedObject(eff);
        so.FindProperty("windPrefab").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<GameObject>(WandWindBulletPath).GetComponent<PixPlays.ElementalVFX.BaseVfx>();
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(rig, RigPrefab);
        PrefabUtility.UnloadPrefabContents(rig);
        return WandWindBulletPath;
    }

    const string MRScene = "Assets/Scenes/WallBreak_MR.unity";
    const string RigPrefab = "Assets/Prefabs/NetworkRig.prefab";

    /// <summary>
    /// 把 MR 场景从手势玩法换成手柄玩法：
    ///  - RoomTrain 上换成法杖和读手柄的抓取组件；
    ///  - 玩家预制体（NetworkRig）里去掉手势施法：删掉 MagicManager，关掉手势识别、法阵显示和法术书。
    ///    法术效果本身（BehaviourContainer）留着，法杖直接调用它们。
    /// </summary>
    [MenuItem("Tools/Wands/Switch MR Scene To Controllers")]
    public static void SwitchToControllers()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(MRScene, UnityEditor.SceneManagement.OpenSceneMode.Single);
        GameObject root = null;
        foreach (var g in scene.GetRootGameObjects())
            if (g.name == "RoomTrain")
                root = g;
        if (root == null)
        {
            Debug.LogError("[WandSetup] MR 场景里没有 RoomTrain，先运行 Tools/Train/Add Room Train To MR Scene");
            return;
        }
        AddPlayerHands(root);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        RemoveGestureCasting();
        Debug.Log("[WandSetup] MR 场景已换成手柄玩法");
    }

    public static string RemoveGestureCasting()
    {
        var rig = PrefabUtility.LoadPrefabContents(RigPrefab);
        var log = new System.Text.StringBuilder();
        foreach (var m in rig.GetComponentsInChildren<MagicManager>(true))
        {
            log.Append("removed MagicManager on " + m.name + "; ");
            Object.DestroyImmediate(m);
        }
        foreach (string path in new[] { "Gesture Detection", "MagicCircleDisplay", "SpellbookActiveStateController" })
        {
            var t = rig.transform.Find(path);
            if (t == null)
                continue;
            if (t.gameObject.activeSelf)
                log.Append("disabled " + path + "; ");
            t.gameObject.SetActive(false);
        }
        PrefabUtility.SaveAsPrefabAsset(rig, RigPrefab);
        PrefabUtility.UnloadPrefabContents(rig);
        return log.ToString();
    }

    public const string WandFireballPath = Dir + "/Vfx/Fireball_Wand.prefab";
    const string SourceFireball = "Assets/PixPlays/ElementalProjectiles/Fireball/Version_URP/Fireball.prefab";
    /// <summary>
    /// 击中特效原来有多大：粒子起始大小写的是 2.5 米，但会随时间放大，Play 模式里量到的包围范围是 6.4 米。
    /// 按量到的值缩到直径 0.7 米，和 0.36 米的溅射范围相称。
    /// </summary>
    const float HitDiameter = 0.7f, SourceHitDiameter = 6.36f;

    /// <summary>
    /// 法杖用的火球特效：素材包的 Fireball 是给十几米的竞技场做的，击中时的烟和冲击波有 2 米多，
    /// 在房间里贴着脸炸开会铺满画面、真机掉帧。这里复制一份，把击中特效整体缩到直径 0.7 米、粒子数减半，
    /// 再让玩家预制体里的火球法术改用它。原来的预制体不动。可以重复运行。
    /// </summary>
    [MenuItem("Tools/Wands/Build Wand Fireball VFX")]
    public static string BuildWandFireball()
    {
        System.IO.Directory.CreateDirectory(Dir + "/Vfx");
        AssetDatabase.Refresh();
        if (!CopyKeepingGuid(SourceFireball, WandFireballPath))
            return "copy failed";
        var root = PrefabUtility.LoadPrefabContents(WandFireballPath);
        var log = new System.Text.StringBuilder();
        var hit = root.transform.Find("FireballHit");
        float k = HitDiameter / SourceHitDiameter;
        hit.localScale = Vector3.one * k;
        foreach (var ps in hit.GetComponentsInChildren<ParticleSystem>(true))
        {
            var em = ps.emission;
            var bursts = new ParticleSystem.Burst[em.burstCount];
            em.GetBursts(bursts);
            for (int i = 0; i < bursts.Length; i++)
            {
                var c = bursts[i].count;
                float before = c.constantMax;
                if (before > 2f)
                {
                    c.constantMin = Mathf.Max(1f, Mathf.Round(c.constantMin * 0.5f));
                    c.constantMax = Mathf.Max(1f, Mathf.Round(c.constantMax * 0.5f));
                    c.constant = c.constantMax;
                    bursts[i].count = c;
                }
                log.Append($"{ps.name} burst {before}->{bursts[i].count.constantMax}; ");
            }
            em.SetBursts(bursts);
            var main = ps.main;
            main.maxParticles = Mathf.Min(main.maxParticles, 60);
        }
        PrefabUtility.SaveAsPrefabAsset(root, WandFireballPath);
        PrefabUtility.UnloadPrefabContents(root);

        var rig = PrefabUtility.LoadPrefabContents(RigPrefab);
        var eff = rig.GetComponentInChildren<ProjectileVfxEffect>(true);
        var so = new SerializedObject(eff);
        so.FindProperty("firePrefab").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<GameObject>(WandFireballPath).GetComponent<PixPlays.ElementalVFX.BaseVfx>();
        so.ApplyModifiedPropertiesWithoutUndo();
        PrefabUtility.SaveAsPrefabAsset(rig, RigPrefab);
        PrefabUtility.UnloadPrefabContents(rig);
        return $"hit scale {k:F2}; " + log;
    }

    public static string WandBeamPath(string element) => $"{Dir}/Vfx/{element}Beam_Wand.prefab";

    /// <summary>
    /// 法杖用的光束特效：素材包的光束是给十几米的竞技场做的。这里复制一份，原来的预制体不动，可以重复运行：
    ///  - 光束本身保持原来的粗细，从整个法阵圆盘喷出来（用户 2026-11-10：不需要从法阵中心的小点出发）；
    ///  - 起手的那团火缩到 0.15 倍（约 30 厘米粗，和蓄满的法阵差不多大），束尖同样；击中特效缩到 0.2 倍；
    ///  - 光束的长度是脚本按起点终点拉出来的，不能缩根节点。火焰的宽度大约是光束长度的十分之一，靠 Wand.beamRange 限制长度来控制。
    /// </summary>
    public static string BuildWandBeam(string element)
    {
        string source = $"Assets/PixPlays/ElementalBeams/{element}Beam/Version_URP/{element}Beam.prefab";
        string path = WandBeamPath(element);
        System.IO.Directory.CreateDirectory(Dir + "/Vfx");
        AssetDatabase.Refresh();
        if (!CopyKeepingGuid(source, path))
            return "copy failed";
        var root = PrefabUtility.LoadPrefabContents(path);
        var so = new SerializedObject(root.GetComponent<PixPlays.ElementalVFX.BeamVfx>());
        Transform Part(string n) => ((Component)so.FindProperty(n).objectReferenceValue).transform;
        const float ends = 0.15f, hit = 0.2f;
        Part("_CastEffect").localScale *= ends;
        Part("_BodyTip").localScale *= ends;
        Part("_HitEffect").localScale *= hit;
        foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
        {
            var main = ps.main;
            main.maxParticles = Mathf.Min(main.maxParticles, 80);
        }
        PrefabUtility.SaveAsPrefabAsset(root, path);
        PrefabUtility.UnloadPrefabContents(root);
        return path;
    }

    [MenuItem("Tools/Wands/Build Wand Beam VFX")]
    public static void BuildWandBeams() => Debug.Log("[WandSetup] " + BuildWandBeam("Fire"));
}
