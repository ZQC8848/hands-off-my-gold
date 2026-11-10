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
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "WandPalette"), mat);
            mi.SaveAndReimport();
        }
    }

    /// <summary>
    /// 给玩家配上手柄玩法（可以重复运行）：一只手拿火杖（扳机发射，杖身可以敲），另一只手空着（握键抓小人、拿金币）。
    /// 原来读手部追踪的抓取组件会被换掉。
    /// </summary>
    public static void AddPlayerHands(GameObject root, bool wandInLeftHand = false)
    {
        foreach (var c in root.GetComponents<CoinGrabber>()) Object.DestroyImmediate(c);
        foreach (var c in root.GetComponents<MinionGrabber>()) Object.DestroyImmediate(c);
        foreach (var c in root.GetComponents<Wand>()) Object.DestroyImmediate(c);
        var wandHand = wandInLeftHand ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
        var freeHand = wandInLeftHand ? UnityEngine.XR.Hands.Handedness.Right : UnityEngine.XR.Hands.Handedness.Left;

        var wand = root.AddComponent<Wand>();
        wand.leftHand = wandInLeftHand;
        wand.element = MagicElement.Fire;
        wand.gripEuler = new Vector3(-10f, 0f, 0f);   // 相对手柄指的方向上翘 10°（真机上试过下压 35° 和 0°）
        wand.model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath("Fire"));
        var melee = root.AddComponent<MinionGrabber>();   // 拿杖的手：只用杖身敲
        melee.hand = wandHand;
        melee.wand = wand;

        root.AddComponent<MinionGrabber>().hand = freeHand;   // 空手：抓、扔、打
        root.AddComponent<CoinGrabber>().hand = freeHand;     // 空手：拿金币

        // 手部模型：手柄驱动，拿杖的手是固定的握杖姿势
        foreach (var c in root.GetComponents<ControllerHandVisual>()) Object.DestroyImmediate(c);
        var wandVisual = root.AddComponent<ControllerHandVisual>();
        wandVisual.leftHand = wandInLeftHand;
        wandVisual.handModel = HandModel(wandInLeftHand);
        wandVisual.wand = wand;
        ComputeWandGrip(wandInLeftHand, wandVisual.wandFlex, out wandVisual.wandHandPosition, out wandVisual.wandHandRotation);
        var freeVisual = root.AddComponent<ControllerHandVisual>();
        freeVisual.leftHand = !wandInLeftHand;
        freeVisual.handModel = HandModel(!wandInLeftHand);
        // 空手相对手柄的摆法：沿用示例预制体里给 Touch 手柄调的偏移（PICO 手柄上要在真机上再调）
        var offset = AssetDatabase.LoadAssetAtPath<GameObject>(HandPrefab(!wandInLeftHand)).transform.Find("Offset");
        freeVisual.freeHandPosition = offset.localPosition;
        freeVisual.freeHandEuler = offset.localEulerAngles;
    }

    const string HandDir = "Assets/Photon/FusionAddons/XRShared/Runtime/SimpleHands/ThirdParty/OculusSampleFrameworkHands";
    static string HandPrefab(bool left) => $"{HandDir}/Prefabs/OSF{(left ? "Left" : "Right")}Hand.prefab";
    static GameObject HandModel(bool left) =>
        AssetDatabase.LoadAssetAtPath<GameObject>(HandPrefab(left)).transform.Find($"Offset/{(left ? "l" : "r")}_hand_skeletal_lowres").gameObject;

    /// <summary>让杖从握点往后退多少（米）：杖握在手心里，握点大致在食指和中指之间。</summary>
    const float GripAlongRod = 0.0f;

    /// <summary>
    /// 算出握杖时手的模型相对法杖握点的位姿。做法：把手摆成握拳的姿势（flex 对应的动画），
    /// 用骨骼找出"手心里那根杆子"的位置和方向——四指的第二指节围成的空心，从小指一侧指向食指一侧——
    /// 让它和杖重合；再绕杖转到手腕在杖的后下方（手柄握在手里时前臂的方向）。
    /// </summary>
    public static void ComputeWandGrip(bool left, float flex, out Vector3 position, out Quaternion rotation)
    {
        string side = left ? "l" : "r";
        var go = Object.Instantiate(HandModel(left));
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        try
        {
            string clipName = flex >= 0.92f ? "fist" : flex >= 0.67f ? "relax_3qtr_fist" : "relax_mid_fist";
            string clipPath = $"{HandDir}/CustomHands/Animations/{side}_hand_{clipName}_anim.fbx";
            AnimationClip clip = null;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(clipPath))
                if (o is AnimationClip c && !c.name.StartsWith("__"))
                    clip = c;
            if (clip == null)
                Debug.LogWarning("[WandSetup] 找不到握拳动画 " + clipPath);
            else
                clip.SampleAnimation(go, 0f);
            Transform Bone(string n)
            {
                foreach (var t in go.GetComponentsInChildren<Transform>(true))
                    if (t.name == $"hands:b_{side}_{n}")
                        return t;
                throw new System.Exception("no bone " + n);
            }
            // 握拳后手心的空心：每根手指的掌指关节(1)和第二指节末端(3)的中点
            Vector3 Hollow(string finger) => (Bone(finger + "1").position + Bone(finger + "3").position) * 0.5f;
            Vector3 index = Hollow("index"), pinky = Hollow("pinky");
            Vector3 center = (index + Hollow("middle") + Hollow("ring") + pinky) * 0.25f;
            Vector3 axis = (index - pinky).normalized;
            Vector3 wrist = Bone("hand").position;
            // 手的坐标系：z = 杆的方向，y = 手腕的反方向（去掉沿杆的分量）
            Vector3 toWrist = Vector3.ProjectOnPlane(wrist - center, axis).normalized;
            Quaternion handFrame = Quaternion.LookRotation(axis, -toWrist);
            // 杖的坐标系里：杆沿 +Z，手腕在正下方 → 模型的旋转 = handFrame 的逆
            rotation = Quaternion.Inverse(handFrame);
            position = rotation * -center + Vector3.forward * GripAlongRod;
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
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
        AssetDatabase.DeleteAsset(WandFireballPath);
        if (!AssetDatabase.CopyAsset(SourceFireball, WandFireballPath))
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
}
