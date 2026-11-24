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
        EditorUtility.SetDirty(gun);
        EditorSceneManager.MarkSceneDirty(gun.gameObject.scene);
        Debug.Log($"[RepairGunSetup] 修复枪放好了：模型 {(gun.model != null ? gun.model.name : "没找到")}，归玩家 {gun.owned}，价格 {gun.price}");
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
