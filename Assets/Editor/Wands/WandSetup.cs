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
        wand.model = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath("Fire"));
        var melee = root.AddComponent<MinionGrabber>();   // 拿杖的手：只用杖身敲
        melee.hand = wandHand;
        melee.wand = wand;

        root.AddComponent<MinionGrabber>().hand = freeHand;   // 空手：抓、扔、打
        root.AddComponent<CoinGrabber>().hand = freeHand;     // 空手：拿金币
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
}
