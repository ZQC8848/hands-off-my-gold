using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 把 Assets/Minions/Faces 里的脸贴图（Tools/minion_faces/compose_faces.py 生成的）做成材质，
/// 生成"表情 → 脸材质"的对应表 MinionFaces.asset，并给拾荒者预制体挂上 MinionFace。
/// 素材包自带的 15 张脸直接用原来的材质，不复制。
/// </summary>
public static class MinionFaceBuilder
{
    const string PackFaceMats = "Assets/Pack_PartyCharacters/Resources/Materials/Face/";
    const string PackFaceTex = "Assets/Pack_PartyCharacters/Resources/Materials/Face Images/face 1.png";
    const string FaceDir = "Assets/Minions/Faces";
    public const string SetPath = "Assets/Minions/Faces/MinionFaces.asset";

    static Material Pack(int n) => AssetDatabase.LoadAssetAtPath<Material>($"{PackFaceMats}face {n}.mat");
    static Material New(string name) => AssetDatabase.LoadAssetAtPath<Material>($"{FaceDir}/{name}.mat");

    [MenuItem("Tools/Minions/Build Faces")]
    public static void Build()
    {
        AssetDatabase.Refresh();
        // 1. 贴图导入设置照抄素材包的脸，再各建一个材质
        var refImporter = (TextureImporter)AssetImporter.GetAtPath(PackFaceTex);
        var settings = new TextureImporterSettings();
        refImporter.ReadTextureSettings(settings);
        var template = Pack(1);
        foreach (string file in Directory.GetFiles(FaceDir, "*.png"))
        {
            string path = file.Replace('\\', '/');
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.SetTextureSettings(settings);
            ti.maxTextureSize = refImporter.maxTextureSize;
            ti.textureCompression = refImporter.textureCompression;
            ti.SaveAndReimport();
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            string matPath = path.Substring(0, path.Length - 4) + ".mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(template);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex"))
                mat.SetTexture("_MainTex", tex);
            EditorUtility.SetDirty(mat);
        }
        AssetDatabase.SaveAssets();

        // 2. 对应表
        var set = AssetDatabase.LoadAssetAtPath<MinionFaceSet>(SetPath);
        if (set == null)
        {
            set = ScriptableObject.CreateInstance<MinionFaceSet>();
            AssetDatabase.CreateAsset(set, SetPath);
        }
        set.entries = new List<MinionFaceSet.Entry>();
        void Add(MinionExpression e, Material face, Material blink = null) =>
            set.entries.Add(new MinionFaceSet.Entry { expression = e, face = face, blink = blink });
        Add(MinionExpression.Calm, Pack(4), New("Blink_04"));
        Add(MinionExpression.Sneaky, Pack(12), New("Blink_12"));
        Add(MinionExpression.Surprised, Pack(10), New("Blink_10"));
        Add(MinionExpression.EvilGrin, New("EvilGrin"), New("Blink_15"));
        Add(MinionExpression.Gleeful, Pack(11));
        Add(MinionExpression.Greedy, New("CoinEyes"));
        Add(MinionExpression.Hit, Pack(5));
        Add(MinionExpression.Scared, Pack(7), New("Blink_07"));
        Add(MinionExpression.Strained, Pack(9), New("Blink_09"));
        Add(MinionExpression.Dizzy, Pack(13));
        Add(MinionExpression.DizzyScream, New("DizzyScream"));
        Add(MinionExpression.KnockedOut, New("KnockedOut"));
        Add(MinionExpression.Happy, Pack(1), New("Blink_01"));
        Add(MinionExpression.Wink, Pack(8));
        Add(MinionExpression.Angry, Pack(2), New("Blink_02"));
        Add(MinionExpression.AngryShout, New("AngryShout"));
        Add(MinionExpression.Sad, Pack(3), New("Blink_03"));
        Add(MinionExpression.Crying, New("Crying"));
        Add(MinionExpression.Cool, Pack(14));
        EditorUtility.SetDirty(set);
        AssetDatabase.SaveAssets();

        // 3. 拾荒者挂上 MinionFace
        const string prefabPath = "Assets/Minions/Prefabs/Scavenger.prefab";
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        var face = root.GetComponent<MinionFace>();
        if (face == null)
            face = root.AddComponent<MinionFace>();
        face.faces = set;
        face.startExpression = MinionExpression.Surprised;
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        Debug.Log($"[MinionFaceBuilder] 表情表已生成，共 {set.entries.Count} 个表情。");
    }

    /// <summary>预览场景：一个拾荒者、相机、灯光和 MinionPreview 的按钮面板。打开后点 Play。</summary>
    [MenuItem("Tools/Minions/Create Preview Scene")]
    public static void CreatePreviewScene()
    {
        const string scenePath = "Assets/Scenes/MinionPreview.unity";
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Scavenger.prefab");
        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 160f, 0f));
        go.AddComponent<MinionPreview>();
        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(0.6f, 1f, 0.6f);
        var cam = Camera.main;
        cam.transform.SetPositionAndRotation(new Vector3(0f, 1.6f, -5.2f), Quaternion.Euler(6f, 0f, 0f));
        cam.fieldOfView = 35f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.85f, 0.87f, 0.9f);
        EditorSceneManager.SaveScene(scene, scenePath);
        Debug.Log("[MinionFaceBuilder] 预览场景已保存：" + scenePath);
    }
}
