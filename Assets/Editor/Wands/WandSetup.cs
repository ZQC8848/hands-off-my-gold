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
}
