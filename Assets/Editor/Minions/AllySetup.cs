using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 雇佣兵（友军）的预制体：菜单 CallMeMerlin/Setup Allies，可以重复执行。
///   Mage.prefab       从 Thief.prefab 复制：换成 Mage 组件，戴女巫帽，身边飘一颗元素球；四种元素共用一个预制体，元素在雇的时候定
///   Charger.prefab    从 Sprinter.prefab 复制：换成 Charger 组件，留着跑鞋，戴消防帽
///   Collector.prefab  从 Scavenger.prefab 复制：换成 Collector 组件，戴牛仔帽，麻袋和捡东西的动作照旧
/// 身体的蓝色和透视描边在运行时由 AllyLook 加。执行完还会把两个预制体填到当前场景的 MinionDirector 上。
/// </summary>
public static class AllySetup
{
    const string Dir = "Assets/Minions/Models/Allies";
    const string MagePath = "Assets/Minions/Prefabs/Mage.prefab";
    const string CollectorPath = "Assets/Minions/Prefabs/Collector.prefab";
    const string ChargerPath = "Assets/Minions/Prefabs/Charger.prefab";

    static readonly (string name, Color color)[] Elements =
    {
        ("Fire", new Color(1.00f, 0.42f, 0.12f)),
        ("Wind", new Color(0.62f, 0.95f, 0.72f)),
        ("Water", new Color(0.25f, 0.62f, 1.00f)),
        ("Earth", new Color(0.72f, 0.52f, 0.30f)),
    };

    [MenuItem("CallMeMerlin/Setup Allies")]
    public static string Setup()
    {
        if (!AssetDatabase.IsValidFolder(Dir))
            AssetDatabase.CreateFolder("Assets/Minions/Models", "Allies");
        var materials = new Material[Elements.Length];
        for (int i = 0; i < Elements.Length; i++)
        {
            string path = $"{Dir}/M_Bolt_{Elements[i].name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                // 不透明、不受光照：在透视画面上不会打洞，也不用担心房间里暗
                m = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(m, path);
            }
            m.SetColor("_BaseColor", Elements[i].color);
            EditorUtility.SetDirty(m);
            materials[i] = m;
        }

        // ── 法师 ──
        var mageGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Thief.prefab"));
        PrefabUtility.UnpackPrefabInstance(mageGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        mageGo.name = "Mage";
        var thief = mageGo.GetComponent<Thief>();
        foreach (var s in thief.shoes) if (s != null) s.SetActive(false);
        float health = thief.maxHealth;
        Object.DestroyImmediate(thief);
        var sprint = mageGo.GetComponent<SprintFx>();
        if (sprint != null) Object.DestroyImmediate(sprint);
        var mage = mageGo.AddComponent<Mage>();
        mage.maxHealth = health;
        mage.elementMaterials = materials;
        WearOnly(mageGo, "witch hat");
        mageGo.GetComponent<Animator>().runtimeAnimatorController = MageController();
        var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Object.DestroyImmediate(orb.GetComponent<Collider>());
        orb.name = "ElementOrb";
        // 法师不拿法杖（用户 2026-11-12）：元素球浮在右肩外侧
        orb.transform.SetParent(mageGo.transform, false);
        orb.transform.localPosition = new Vector3(0.78f, 1.75f, 0.25f); // 右肩外侧、和脸差不多高（未缩放的小人高约 2.4）
        orb.transform.localScale = Vector3.one * 0.34f;
        var orbRenderer = orb.GetComponent<MeshRenderer>();
        orbRenderer.sharedMaterial = materials[0];
        orbRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mage.orb = orbRenderer;
        PrefabUtility.SaveAsPrefabAsset(mageGo, MagePath);
        Object.DestroyImmediate(mageGo);

        // ── 收集者 ──
        var colGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Scavenger.prefab"));
        PrefabUtility.UnpackPrefabInstance(colGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        colGo.name = "Collector";
        var scav = colGo.GetComponent<Scavenger>();
        var col = colGo.AddComponent<Collector>();
        if (scav != null)
        {
            col.maxHealth = scav.maxHealth;
            col.reach = scav.reach;
            col.grabTime = scav.grabTime;
            col.pickUpLength = scav.pickUpLength;
            Object.DestroyImmediate(scav);
        }
        WearOnly(colGo, "cowboy hat");
        PrefabUtility.SaveAsPrefabAsset(colGo, CollectorPath);
        Object.DestroyImmediate(colGo);
        // ── 冲锋手 ──（从飞毛腿改：留着跑鞋，戴消防帽）
        var chGo = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Minions/Prefabs/Sprinter.prefab"));
        PrefabUtility.UnpackPrefabInstance(chGo, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
        chGo.name = "Charger";
        var sprinter = chGo.GetComponent<Thief>();
        var charger = chGo.AddComponent<Charger>();
        if (sprinter != null)
        {
            foreach (var s in sprinter.shoes) if (s != null) s.SetActive(true);
            charger.maxHealth = sprinter.maxHealth;
            charger.runAnimSpeed = sprinter.runAnimSpeed;
            Object.DestroyImmediate(sprinter);
        }
        var oldFx = chGo.GetComponent<SprintFx>();
        if (oldFx != null) Object.DestroyImmediate(oldFx); // 运行时由 Charger 自己建
        WearOnly(chGo, "fireman hat");
        PrefabUtility.SaveAsPrefabAsset(chGo, ChargerPath);
        Object.DestroyImmediate(chGo);
        AssetDatabase.SaveAssets();

        var director = Object.FindFirstObjectByType<MinionDirector>(FindObjectsInactive.Include);
        if (director != null)
        {
            director.magePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(MagePath);
            director.collectorPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CollectorPath);
            director.chargerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ChargerPath);
            EditorUtility.SetDirty(director);
            EditorSceneManager.MarkSceneDirty(director.gameObject.scene);
        }
        return $"Mage.prefab、Collector.prefab、Charger.prefab 已生成{(director != null ? "，已填到 " + director.gameObject.scene.name + " 的 MinionDirector 上" : "")}";
    }

    const string MageControllerPath = "Assets/Minions/Animations/Mage.controller";

    /// <summary>
    /// 法师的动画控制器：小偷的那一套加一个 Cast 状态（素材里的投掷动作 ThrowBomb，0.6 秒，当施法的挥手）。
    /// 已经有了就只更新 Cast 状态，不重新生成（GUID 不变）。
    /// </summary>
    static RuntimeAnimatorController MageController()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(MageControllerPath);
        if (ctrl == null)
        {
            AssetDatabase.CopyAsset("Assets/Minions/Animations/Thief.controller", MageControllerPath);
            ctrl = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(MageControllerPath);
        }
        AnimationClip throwClip = null;
        var bomber = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>("Assets/Minions/Animations/Bomber.controller");
        if (bomber != null)
            foreach (var st in bomber.layers[0].stateMachine.states)
                if (st.state.name == "Throw") throwClip = st.state.motion as AnimationClip;
        if (throwClip == null)
        {
            Debug.LogWarning("[AllySetup] 没找到投掷动作（Bomber.controller 的 Throw 状态），法师没有施法动画");
            return ctrl;
        }
        var sm = ctrl.layers[0].stateMachine;
        UnityEditor.Animations.AnimatorState cast = null;
        foreach (var st in sm.states)
            if (st.state.name == "Cast") cast = st.state;
        if (cast == null) cast = sm.AddState("Cast");
        cast.motion = throwClip;
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();
        return ctrl;
    }

    /// <summary>customize_objects 下面只留这一顶帽子。</summary>
    static void WearOnly(GameObject go, string hat)
    {
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "customize_objects")
                continue;
            bool found = false;
            foreach (Transform c in t)
            {
                bool on = !found && c.name == hat;
                c.gameObject.SetActive(on);
                found |= on;
            }
            if (!found)
                Debug.LogWarning($"[AllySetup] {go.name} 里没有帽子 {hat}");
        }
    }
}
