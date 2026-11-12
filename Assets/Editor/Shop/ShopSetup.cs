using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Experimental.Rendering.Universal;

/// <summary>
/// 夜市（商店）要用的资源和场景配置，一次性生成，可以重复运行：
///  - Assets/Shop/ 下的材质：调色板的不受光照版本、光晕、夜晚的天空、亮灯的窗户、传送门的门面；
///  - Assets/Minions/Prefabs/Merchant.prefab：戴礼帽的商人（普通小偷的模型，去掉 AI，只有待机 / 高兴 / 难过）；
///  - 当前场景里 MinionDirector 所在的物体上加 NightMarket 和 ShopPortal 并填好引用。
/// 顺便按 TrainPalette.Colors 重新生成调色板贴图（夜市加了布篷、毯子、灯笼的颜色）。
/// </summary>
public static class ShopSetup
{
    const string Dir = "Assets/Shop";

    [MenuItem("CallMeMerlin/Setup Night Market")]
    public static string Setup()
    {
        if (!AssetDatabase.IsValidFolder(Dir))
            AssetDatabase.CreateFolder("Assets", "Shop");
        var palette = TrainLabSetup.EnsurePaletteMaterial();
        var paletteTex = palette.GetTexture("_BaseMap");

        var unlit = Shader.Find("Universal Render Pipeline/Unlit");
        var bright = Mat("M_PaletteUnlit", unlit);
        bright.SetTexture("_BaseMap", paletteTex);
        bright.SetColor("_BaseColor", Color.white);

        var glow = Mat("M_Glow", Shader.Find("CallMeMerlin/AdditiveGlow"));
        glow.SetFloat("_Intensity", 1f);
        glow.SetFloat("_Falloff", 2f);

        var window = Mat("M_NightWindow", unlit);
        window.SetColor("_BaseColor", new Color(1f, 0.76f, 0.36f));

        ConfigureRendering();
        var mask = AssetDatabase.LoadAssetAtPath<Material>("Assets/Spikes/WallBreak/WallHoleMask.mat");

        // 夜晚的天空：白天那张的深蓝版本
        var daySky = AssetDatabase.LoadAssetAtPath<Material>("Assets/Environment/DesertTown/DesertSky.mat");
        Material nightSky = null;
        if (daySky != null)
        {
            string path = Dir + "/M_NightSky.mat";
            nightSky = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (nightSky == null)
            {
                nightSky = new Material(daySky);
                AssetDatabase.CreateAsset(nightSky, path);
            }
            nightSky.shader = daySky.shader;
            nightSky.CopyPropertiesFromMaterial(daySky);
            nightSky.SetColor("_SkyGradientTop", new Color(0.02f, 0.03f, 0.12f));
            nightSky.SetColor("_SkyGradientBottom", new Color(0.07f, 0.10f, 0.26f));
            nightSky.SetColor("_HorizonLineColor", new Color(0.10f, 0.13f, 0.30f));
            EditorUtility.SetDirty(nightSky);
        }

        var merchant = BuildMerchant();
        AssetDatabase.SaveAssets();

        // 场景
        var director = Object.FindFirstObjectByType<MinionDirector>(FindObjectsInactive.Include);
        if (director == null)
            return "材质和商人做好了；当前场景里没有 MinionDirector，没有挂夜市";
        var go = director.gameObject;
        var market = go.GetComponent<NightMarket>();
        if (market == null) market = go.AddComponent<NightMarket>();
        market.director = director;
        market.roomWalls = Object.FindFirstObjectByType<RoomWalls>(FindObjectsInactive.Include);
        market.arena = Object.FindFirstObjectByType<ArenaPortal>(FindObjectsInactive.Include);
        market.paletteMaterial = palette;
        market.glowBodyMaterial = bright;
        market.glowMaterial = glow;
        market.nightSkyMaterial = nightSky;
        market.nightWindowMaterial = window;
        market.merchantPrefab = merchant;
        market.sealMaterial = Mat("M_ShopSeal", Shader.Find("CallMeMerlin/ShopSeal"));
        var portal = go.GetComponent<ShopPortal>();
        if (portal == null) portal = go.AddComponent<ShopPortal>();
        portal.stations = go.GetComponent<TrackStations>();
        portal.market = market;
        portal.director = director;
        portal.paletteMaterial = palette;
        portal.maskMaterial = mask;
        portal.glowBodyMaterial = bright;
        portal.glowMaterial = glow;
        // 关和关之间换铁轨
        var rebuilder = go.GetComponent<TrackRebuilder>();
        if (rebuilder == null) rebuilder = go.AddComponent<TrackRebuilder>();
        rebuilder.stations = portal.stations;
        rebuilder.director = director;
        rebuilder.track = director.track;
        rebuilder.runner = portal.stations != null ? portal.stations.runner : null;
        portal.rebuilder = rebuilder;
        EditorUtility.SetDirty(rebuilder);
        var hud = Mat("M_CoinHud", Shader.Find("CallMeMerlin/HudUnlit"));
        hud.SetTexture("_BaseMap", paletteTex);
        portal.hudMaterial = hud;
        // 风杖改成在商店里买：开局不归玩家
        foreach (var w in Object.FindObjectsByType<Wand>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (w.element == MagicElement.Wind)
            {
                w.owned = false;
                EditorUtility.SetDirty(w);
            }
        // 墙上碎块的侧面：换成门洞里不画的材质（不然从门洞里看过去，后面那面墙的碎块侧面是一条条细线）
        if (market.roomWalls != null)
        {
            var inside = Mat("M_WallInsideAttached", Shader.Find("CallMeMerlin/WallInside"));
            var source = market.roomWalls.insideMaterial;
            if (source != null && source.HasProperty("_BaseColor"))
                inside.SetColor("_BaseColor", source.GetColor("_BaseColor"));
            market.roomWalls.insideAttachedMaterial = inside;
            EditorUtility.SetDirty(market.roomWalls);
        }
        EditorUtility.SetDirty(market);
        EditorUtility.SetDirty(portal);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
        return $"夜市挂在 {go.name} 上；商人预制体 {(merchant != null ? "有" : "没有")}，夜晚的天空 {(nightSky != null ? "有" : "没有")}";
    }

    const string RendererPath = "Assets/GraphicSettings/ForwardRenderer.asset";
    const int DoorLayer = 24, InsideLayer = 25, DayLayer = 26;

    /// <summary>
    /// 夜市要用的两个层和四个渲染通道（见 NightMarket 和 ShopPortal 的说明）：
    ///   ShopDoor 层只在模板 = 3 的地方画（玩家在房间里，隔着门洞看夜市）；
    ///   ShopInside 层只在模板 = 1 的地方画（玩家在夜市里，门洞里不画）。
    /// 默认的不透明、半透明通道不画这两个层。另外把小镇的不透明通道从"模板等于 1"改成"模板不小于 1"，
    /// 这样门洞里（模板 3）也画得出小镇。
    /// </summary>
    static void ConfigureRendering()
    {
        EnsureLayer(DoorLayer, "ShopDoor");
        EnsureLayer(InsideLayer, "ShopInside");
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
        EnsureLayer(DayLayer, "ShopDay");
        int door = 1 << DoorLayer, inside = 1 << InsideLayer, day = 1 << DayLayer;
        data.opaqueLayerMask &= ~(door | inside | day);
        data.transparentLayerMask &= ~(door | inside | day);
        // 门洞里的不透明物体（小镇和夜市）由 NightDoorFeature 按夜晚的灯光画，原来的 ShopDoorOpaque 关掉
        var oldDoor = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == "ShopDoorOpaque");
        if (oldDoor != null) { oldDoor.SetActive(false); EditorUtility.SetDirty(oldDoor); }
        // 门洞里"另一个时间"的小镇：在房间里看门洞是夜晚（模板 3），在夜市里看门洞、再透过房间的墙洞是白天（模板 5）
        TimeFeature(data, "NightDoor", NightDoorFeature.Slot.NightThroughDoor, door, 3);
        TimeFeature(data, "DayDoor", NightDoorFeature.Slot.DayThroughDoor, day, 5);
        AddFeature(data, "ShopDoorTransparent", RenderPassEvent.AfterRenderingTransparents, RenderQueueType.Transparent, door, 3, CompareFunction.Equal);
        AddFeature(data, "ShopInsideOpaque", RenderPassEvent.AfterRenderingOpaques, RenderQueueType.Opaque, inside, 1, CompareFunction.Equal);
        AddFeature(data, "ShopInsideTransparent", RenderPassEvent.AfterRenderingTransparents, RenderQueueType.Transparent, inside, 1, CompareFunction.Equal);
        var arena = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == "ArenaOpaque");
        if (arena != null)
        {
            // 只在墙洞里（模板 = 1）画白天的小镇；门洞里（模板 = 3）的那一遍归 NightDoorFeature
            arena.settings.stencilSettings.stencilCompareFunction = CompareFunction.Equal;
            EditorUtility.SetDirty(arena);
        }
        EditorUtility.SetDirty(data);
    }

    static void EnsureLayer(int index, string name)
    {
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var element = tagManager.FindProperty("layers").GetArrayElementAtIndex(index);
        if (element.stringValue == name)
            return;
        if (!string.IsNullOrEmpty(element.stringValue))
            throw new System.Exception($"Layer {index} is already '{element.stringValue}'");
        element.stringValue = name;
        tagManager.ApplyModifiedProperties();
    }

    static void TimeFeature(UniversalRendererData data, string name, NightDoorFeature.Slot slot, int layers, int stencil)
    {
        var feature = data.rendererFeatures.OfType<NightDoorFeature>().FirstOrDefault(f => f.name == name);
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<NightDoorFeature>();
            feature.name = name;
            Register(data, feature);
        }
        feature.slot = slot;
        feature.layers = layers;
        feature.stencilReference = stencil;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
    }

    /// <summary>和渲染器 Inspector 一样把渲染通道注册成渲染器的子资源。</summary>
    static void Register(UniversalRendererData data, ScriptableRendererFeature feature)
    {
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

    static void AddFeature(UniversalRendererData data, string name, RenderPassEvent evt, RenderQueueType queue, int mask, int reference, CompareFunction compare)
    {
        var feature = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == name);
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<RenderObjects>();
            feature.name = name;
            Register(data, feature);
        }
        var s = feature.settings;
        s.passTag = name;
        s.Event = evt;
        s.filterSettings.RenderQueueType = queue;
        s.filterSettings.LayerMask = mask;
        s.stencilSettings.overrideStencilState = true;
        s.stencilSettings.stencilReference = reference;
        s.stencilSettings.stencilCompareFunction = compare;
        s.stencilSettings.passOperation = StencilOp.Keep;
        s.stencilSettings.failOperation = StencilOp.Keep;
        s.stencilSettings.zFailOperation = StencilOp.Keep;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
    }

    static Material Mat(string name, Shader shader)
    {
        string path = $"{Dir}/{name}.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(shader);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = shader;
        EditorUtility.SetDirty(m);
        return m;
    }

    const string MerchantPath = "Assets/Minions/Prefabs/Merchant.prefab";

    /// <summary>商人：普通小偷的模型，去掉 AI 和碰撞，戴礼帽，身体深紫色，动作用司机的那套（待机 / 高兴 / 难过）。</summary>
    static GameObject BuildMerchant()
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Thief.prefab");
        if (source == null)
            return null;
        var go = (GameObject)PrefabUtility.InstantiatePrefab(source);
        PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        go.name = "Merchant";
        var thief = go.GetComponent<Thief>();
        if (thief != null)
        {
            foreach (var s in thief.shoes) if (s != null) s.SetActive(false);
            Object.DestroyImmediate(thief);
        }
        foreach (var c in go.GetComponents<SprintFx>()) Object.DestroyImmediate(c);
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        foreach (var c in go.GetComponentsInChildren<Rigidbody>(true)) Object.DestroyImmediate(c);
        // 帽子：只留礼帽
        bool hat = false;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "customize_objects")
                continue;
            foreach (Transform c in t)
            {
                bool on = !hat && c.name == "top hat";
                c.gameObject.SetActive(on);
                hat |= on;
            }
        }
        if (!hat)
            Debug.LogWarning("[ShopSetup] 模型里没有 top hat，商人没戴帽子");
        // 身体颜色
        foreach (var smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.bones.Length == 0)
                continue;
            var mats = smr.sharedMaterials;
            string bodyPath = Dir + "/M_Merchant_Body.mat";
            var body = AssetDatabase.LoadAssetAtPath<Material>(bodyPath);
            if (body == null)
            {
                body = new Material(mats[0]);
                AssetDatabase.CreateAsset(body, bodyPath);
            }
            body.SetColor("_BaseColor", new Color(0.42f, 0.22f, 0.52f));
            EditorUtility.SetDirty(body);
            mats[0] = body;
            smr.sharedMaterials = mats;
            break;
        }
        var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/Minions/Animations/Driver.controller");
        var anim = go.GetComponent<Animator>();
        if (anim != null && controller != null)
            anim.runtimeAnimatorController = controller;
        var face = go.GetComponent<MinionFace>();
        if (face != null)
            face.startExpression = MinionExpression.Calm;
        PrefabUtility.SaveAsPrefabAsset(go, MerchantPath);
        Object.DestroyImmediate(go);
        return AssetDatabase.LoadAssetAtPath<GameObject>(MerchantPath);
    }
}
