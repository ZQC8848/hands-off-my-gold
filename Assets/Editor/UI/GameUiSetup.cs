using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering.Universal;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 游戏界面要的资源和场景里的物体（菜单 CallMeMerlin/Setup Game UI，可以反复运行）：
///   Assets/UI/M_UiPanel.mat  底板、按钮、指示线（CallMeMerlin/UiPanel）
///   Assets/UI/M_UiText.mat   文字：字体自带材质的副本，着色器换成画在最前面的那种。
///                            放成资源是为了让这个着色器被打进包里（它不在 Resources 里，运行时 Shader.Find 找不到）
///   场景里的 GameUi 物体，填好材质、字体和游戏里的引用
///   "GameUi" 层，和渲染器里专门画这一层的通道（排在所有别的通道后面）：
///   夜市里的半透明物体是在"画完半透明之后"的通道里画的，界面要是留在默认层会被它们盖住
/// </summary>
public static class GameUiSetup
{
    const string Dir = "Assets/UI";
    const string RendererPath = "Assets/GraphicSettings/ForwardRenderer.asset";
    const int UiLayer = 27;
    const string FontPath = "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";

    [MenuItem("CallMeMerlin/Setup Game UI")]
    public static string Setup()
    {
        if (!AssetDatabase.IsValidFolder(Dir))
            AssetDatabase.CreateFolder("Assets", "UI");

        var panelShader = Shader.Find("CallMeMerlin/UiPanel");
        var textShader = Shader.Find("TextMeshPro/Mobile/Distance Field Overlay");
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (panelShader == null || textShader == null || font == null)
            return $"缺东西：UiPanel 着色器 {panelShader != null}，文字着色器 {textShader != null}，字体 {font != null}";

        var panelMat = AssetDatabase.LoadAssetAtPath<Material>(Dir + "/M_UiPanel.mat");
        if (panelMat == null)
        {
            panelMat = new Material(panelShader) { name = "M_UiPanel" };
            AssetDatabase.CreateAsset(panelMat, Dir + "/M_UiPanel.mat");
        }
        panelMat.shader = panelShader;
        panelMat.SetColor("_Color", Color.white);
        panelMat.SetFloat("_Alpha", 1f);
        panelMat.enableInstancing = true;
        EditorUtility.SetDirty(panelMat);

        var textMat = AssetDatabase.LoadAssetAtPath<Material>(Dir + "/M_UiText.mat");
        if (textMat == null)
        {
            textMat = new Material(font.material) { name = "M_UiText" };
            AssetDatabase.CreateAsset(textMat, Dir + "/M_UiText.mat");
        }
        textMat.CopyPropertiesFromMaterial(font.material);
        textMat.shader = textShader;
        textMat.SetTexture(ShaderUtilities.ID_MainTex, font.atlasTexture);
        EditorUtility.SetDirty(textMat);
        AssetDatabase.SaveAssets();

        string rendering = ConfigureRendering();

        var ui = Object.FindFirstObjectByType<GameUi>(FindObjectsInactive.Include);
        if (ui == null)
        {
            var go = new GameObject("GameUi");
            Undo.RegisterCreatedObjectUndo(go, "Setup Game UI");
            ui = go.AddComponent<GameUi>();
        }
        Undo.RecordObject(ui, "Setup Game UI");
        ui.panelMaterial = panelMat;
        ui.font = font;
        ui.textMaterial = textMat;
        ui.stations = Object.FindFirstObjectByType<TrackStations>(FindObjectsInactive.Include);
        ui.rebuilder = Object.FindFirstObjectByType<TrackRebuilder>(FindObjectsInactive.Include);
        ui.portal = Object.FindFirstObjectByType<ShopPortal>(FindObjectsInactive.Include);
        ui.market = Object.FindFirstObjectByType<NightMarket>(FindObjectsInactive.Include);
        ui.spawner = Object.FindFirstObjectByType<RoomTrackSpawner>(FindObjectsInactive.Include);
        // 一局五关的总管，和 GameUi 放在同一个物体上；传送门最后一关不开商店要问它
        var run = Object.FindFirstObjectByType<GameRun>(FindObjectsInactive.Include);
        if (run == null)
            run = Undo.AddComponent<GameRun>(ui.gameObject);
        run.stations = ui.stations;
        run.rebuilder = ui.rebuilder;
        run.director = Object.FindFirstObjectByType<MinionDirector>(FindObjectsInactive.Include);
        EditorUtility.SetDirty(run);
        if (ui.portal != null)
        {
            Undo.RecordObject(ui.portal, "Setup Game UI");
            ui.portal.run = run;
            EditorUtility.SetDirty(ui.portal);
        }
        EditorUtility.SetDirty(ui);
        EditorSceneManager.MarkSceneDirty(ui.gameObject.scene);
        return rendering + "；" + $"GameUi 就绪：stations {ui.stations != null}，rebuilder {ui.rebuilder != null}，portal {ui.portal != null}，market {ui.market != null}，spawner {ui.spawner != null}";
    }

    static string ConfigureRendering()
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var element = tagManager.FindProperty("layers").GetArrayElementAtIndex(UiLayer);
        if (element.stringValue != "GameUi")
        {
            if (!string.IsNullOrEmpty(element.stringValue))
                return $"第 {UiLayer} 层已经叫 '{element.stringValue}'，界面留在默认层";
            element.stringValue = "GameUi";
            tagManager.ApplyModifiedProperties();
        }
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        if (data == null)
            return "找不到渲染器 " + RendererPath;
        int mask = 1 << UiLayer;
        data.opaqueLayerMask &= ~mask;
        data.transparentLayerMask &= ~mask;
        var feature = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == "GameUi");
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<RenderObjects>();
            feature.name = "GameUi";
            AssetDatabase.AddObjectToAsset(feature, data);
            var so = new SerializedObject(data);
            var features = so.FindProperty("m_RendererFeatures");
            var map = so.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            so.ApplyModifiedProperties();
        }
        var s = feature.settings;
        s.passTag = "GameUi";
        // 比"画完半透明之后"还晚：夜市的半透明通道在那个时刻
        s.Event = RenderPassEvent.BeforeRenderingPostProcessing;
        s.filterSettings.RenderQueueType = RenderQueueType.Transparent;
        s.filterSettings.LayerMask = mask;
        s.stencilSettings.overrideStencilState = false;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();
        return "GameUi 层和渲染通道就绪";
    }
}
