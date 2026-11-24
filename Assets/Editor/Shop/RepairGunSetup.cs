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
        SetupHammer(beam);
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
