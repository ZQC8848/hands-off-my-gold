using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

/// <summary>
/// 搭建"真实墙破墙 + 洞里看到竞技场"。可以重复运行，每一步都先检查是否已经做过。
///  1. 层：Arena（20）、RoomSurface（21）、RoomFloor（22）、Debris（23），见 SpellLayers；法术特效粒子只碰 RoomSurface。
///  2. URP 渲染器：常规的不透明/透明绘制排除 Arena 层，再用两个 Render Objects 只在 stencil = 1 的地方画它。
///  3. PXR_ProjectSetting 打开 sceneCapture（读取房间的墙和地板）。
///  4. 材质：洞口遮罩（StencilHoleMask）、竞技场天空球。
///  5. WallBreak_MR 场景：DemoXRHands 的竞技场 NewLevel 和天空球放进 ArenaRoot（Arena 层），
///     加上 MR 物体（RoomWalls + ArenaPortal），原型墙也挂上洞口遮罩。
/// 竞技场用 DemoXRHands 的（NewLevel，原点周围约 14 m 半径是空地，房间放得下）；天空球用 DemoXRHands 的天空盒
/// Sunset4 的参数（ArenaSkyDome 是 Stylized/Sky 的移植）。
/// 改写自 2026-10-27 的 MRArenaSetup。
/// </summary>
static class MRWallBreakSetup
{
    const string k_ArenaLayer = "Arena";
    const int k_ArenaLayerIndex = 20;
    const string k_RendererPath = "Assets/GraphicSettings/ForwardRenderer.asset";
    const string k_PxrSettingsPath = "Assets/Resources/PXR_ProjectSetting.asset";
    const string k_Scene = "Assets/Scenes/WallBreak_MR.unity";
    const string k_SkyboxMaterial = "Assets/Customizable Skybox/Stylized Sky/Materials/Sunset4.mat";
    const float k_SkyDomeDiameter = 1600f; // 相机远裁剪面是 1000 m，天空球半径要在它以内
    const string k_MaterialDir = "Assets/Spikes/WallBreak";

    [MenuItem("Tools/PicoSwan/Setup MR Wall Break")]
    public static void Run()
    {
        EnsureLayer(k_ArenaLayerIndex, k_ArenaLayer);
        EnsureLayer(21, "RoomSurface");
        EnsureLayer(22, "RoomFloor");
        EnsureLayer(23, "Debris");
        SetParticleCollisionMasks();
        ConfigureRenderer();
        EnableSceneCapture();
        var holeMask = EnsureMaterial("WallHoleMask", "CallMeMerlin/StencilHoleMask");
        var sky = EnsureMaterial("ArenaSky", "CallMeMerlin/ArenaSkyDome");
        var sunset = AssetDatabase.LoadAssetAtPath<Material>(k_SkyboxMaterial);
        if (sunset != null)
        {
            sky.CopyPropertiesFromMaterial(sunset); // 同名属性
            EditorUtility.SetDirty(sky);
        }
        BuildScene(holeMask, sky);
        AssetDatabase.SaveAssets();
        Debug.Log("[MRWallBreakSetup] done");
    }

    /// <summary>
    /// 法术特效的粒子碰撞只碰墙和天花板（RoomSurface）。原来碰所有层（-1）的几个改掉；
    /// 只碰 BoardPenLine 层（64）的那些在 MR 场景里本来就碰不到东西，不动。
    /// </summary>
    static void SetParticleCollisionMasks()
    {
        int mask = 1 << 21;
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/PixPlays" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.Contains("Version_URP"))
                continue;
            var root = PrefabUtility.LoadPrefabContents(path);
            bool changed = false;
            foreach (var ps in root.GetComponentsInChildren<ParticleSystem>(true))
            {
                var col = ps.collision;
                if (!col.enabled || col.type != ParticleSystemCollisionType.World || col.collidesWith.value != -1)
                    continue;
                col.collidesWith = mask;
                changed = true;
            }
            if (changed)
            {
                PrefabUtility.SaveAsPrefabAsset(root, path);
                Debug.Log($"[MRWallBreakSetup] 粒子碰撞改为只碰 RoomSurface：{path}");
            }
            PrefabUtility.UnloadPrefabContents(root);
        }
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

    static void ConfigureRenderer()
    {
        var data = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(k_RendererPath);
        int arenaMask = 1 << k_ArenaLayerIndex;
        data.opaqueLayerMask &= ~arenaMask;
        data.transparentLayerMask &= ~arenaMask;
        AddArenaFeature(data, "ArenaOpaque", RenderPassEvent.AfterRenderingOpaques, RenderQueueType.Opaque, arenaMask);
        AddArenaFeature(data, "ArenaTransparent", RenderPassEvent.AfterRenderingTransparents, RenderQueueType.Transparent, arenaMask);
        EditorUtility.SetDirty(data);
    }

    static void AddArenaFeature(UniversalRendererData data, string name, RenderPassEvent evt, RenderQueueType queue, int mask)
    {
        var feature = data.rendererFeatures.OfType<RenderObjects>().FirstOrDefault(f => f.name == name);
        if (feature == null)
        {
            feature = ScriptableObject.CreateInstance<RenderObjects>();
            feature.name = name;
            AssetDatabase.AddObjectToAsset(feature, data);
            // 和渲染器 Inspector 一样注册子资源。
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
        s.passTag = name;
        s.Event = evt;
        s.filterSettings.RenderQueueType = queue;
        s.filterSettings.LayerMask = mask;
        s.stencilSettings.overrideStencilState = true;
        s.stencilSettings.stencilReference = 1;
        s.stencilSettings.stencilCompareFunction = CompareFunction.Equal;
        s.stencilSettings.passOperation = StencilOp.Keep;
        s.stencilSettings.failOperation = StencilOp.Keep;
        s.stencilSettings.zFailOperation = StencilOp.Keep;
        feature.SetActive(true);
        EditorUtility.SetDirty(feature);
    }

    static void EnableSceneCapture()
    {
        var settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(k_PxrSettingsPath);
        var so = new SerializedObject(settings);
        var prop = so.FindProperty("sceneCapture");
        if (prop.boolValue)
            return;
        prop.boolValue = true;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(settings);
    }

    static Material EnsureMaterial(string name, string shader)
    {
        var path = $"{k_MaterialDir}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find(shader));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.shader = Shader.Find(shader);
        return mat;
    }

    static void BuildScene(Material holeMask, Material sky)
    {
        var scene = EditorSceneManager.OpenScene(k_Scene, OpenSceneMode.Single);

        var arenaRoot = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "ArenaRoot");
        if (arenaRoot == null)
        {
            arenaRoot = new GameObject("ArenaRoot");
            SceneManager.MoveGameObjectToScene(arenaRoot, scene);
        }
        // 早先的版本搬过 Turtorial 的 Static level，现在改用 DemoXRHands 的竞技场，删掉它。
        var staticLevel = arenaRoot.transform.Find("Static level");
        if (staticLevel != null)
            Object.DestroyImmediate(staticLevel.gameObject);
        var newLevel = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "NewLevel");
        if (newLevel != null)
            newLevel.transform.SetParent(arenaRoot.transform, true);
        newLevel = arenaRoot.transform.Find("NewLevel")?.gameObject;
        if (newLevel != null)
            newLevel.SetActive(true);

        var dome = arenaRoot.transform.Find("SkyDome")?.gameObject;
        if (dome == null)
        {
            dome = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dome.name = "SkyDome";
            Object.DestroyImmediate(dome.GetComponent<Collider>());
            dome.transform.SetParent(arenaRoot.transform, false);
        }
        dome.transform.localScale = Vector3.one * k_SkyDomeDiameter;
        var domeRenderer = dome.GetComponent<MeshRenderer>();
        domeRenderer.sharedMaterial = sky;
        domeRenderer.shadowCastingMode = ShadowCastingMode.Off;
        SetLayerRecursively(arenaRoot.transform, k_ArenaLayerIndex);

        var mrFloor = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MRFloorCollider");
        if (mrFloor != null)
            mrFloor.layer = 22; // RoomFloor：只给碎块落地用

        var proto = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "BreakableWall_Proto");
        var protoWall = proto != null ? proto.GetComponent<BreakableWall>() : null;
        if (protoWall != null)
        {
            protoWall.holeMaskMaterial = holeMask;
            EditorUtility.SetDirty(protoWall);
        }

        var mr = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "MR");
        if (mr == null)
        {
            mr = new GameObject("MR");
            SceneManager.MoveGameObjectToScene(mr, scene);
        }
        var room = mr.GetComponent<RoomWalls>() ?? mr.AddComponent<RoomWalls>();
        var crack = proto != null ? proto.GetComponent<MeshRenderer>().sharedMaterial : null;
        room.crackMaterial = crack;
        room.insideMaterial = protoWall != null ? protoWall.insideMaterial : null;
        room.holeMaskMaterial = holeMask;
        room.prototypeWall = proto;
        var portal = mr.GetComponent<ArenaPortal>() ?? mr.AddComponent<ArenaPortal>();
        portal.arenaRoot = arenaRoot;
        EditorUtility.SetDirty(room);
        EditorUtility.SetDirty(portal);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    static void SetLayerRecursively(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        foreach (Transform child in t)
            SetLayerRecursively(child, layer);
    }
}
