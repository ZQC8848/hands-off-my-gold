using System.Linq;
using ByteDance.PICO.XR;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 把按房间生成的铁轨和火车放进 MR 场景 WallBreak_MR（它的 RoomWalls 负责读房间数据）。可以重复运行。
///  - RoomTrack（RoomTrackGenerator，运行时由 RoomTrackSpawner 用实时房间数据生成）
///  - 火车头（带司机）+ 金币车厢、TrackRunner；生成好之前隐藏
///  - GuardianOff：运行时关闭 VR 安全边界
///  - 项目设置：MR Safeguard + Spatial Mesh（MR 安全策略，不显示边界）
/// </summary>
static class MRTrainSetup
{
    const string ScenePath = "Assets/Scenes/WallBreak_MR.unity";
    const string RootName = "RoomTrain";
    const string PxrSettingsPath = "Assets/Resources/PXR_ProjectSetting.asset";

    [MenuItem("Tools/Train/Add Room Train To MR Scene")]
    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        // OpenScene 会卸载没被引用的资源，所以材质和 RailSpec 要在打开场景之后再加载
        var (material, spec) = TrainLabSetup.EnsureAssets();
        EnableMRSafeguard();
        foreach (var old in scene.GetRootGameObjects().Where(g => g.name == RootName).ToList())
            Object.DestroyImmediate(old);
        var roomWalls = Object.FindFirstObjectByType<RoomWalls>();
        if (roomWalls == null)
        {
            Debug.LogError("[MRTrainSetup] 场景里没有 RoomWalls，先运行 Tools/PicoSwan/Setup MR Wall Break");
            return;
        }

        var root = new GameObject(RootName);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);

        var trackGo = new GameObject("RoomTrack", typeof(MeshFilter), typeof(MeshRenderer));
        trackGo.transform.SetParent(root.transform, false);
        var track = trackGo.AddComponent<RoomTrackGenerator>();
        track.rail = spec;
        track.paletteMaterial = material;
        track.snapshot = null; // 运行时用 RoomWalls 的实时数据

        var cars = TrainLabSetup.BuildConsist(scene, material, spec, new Vector3(0f, spec.RailTop, 0f));
        foreach (var c in cars)
            c.SetParent(root.transform, true);

        var runner = root.AddComponent<TrackRunner>();
        runner.track = track;
        runner.cars = cars;
        runner.speed = 0.15f;
        runner.MeasureSpacing();

        var spawner = root.AddComponent<RoomTrackSpawner>();
        spawner.roomWalls = roomWalls;
        spawner.track = track;
        spawner.runner = runner;
        spawner.cars = cars.Select(c => c.gameObject).ToArray();

        TrainLabSetup.AddStations(root, track, runner, cars, material);
        // 测试阶段：真机上只有站点撒出的几枚金币，拾荒者太少不好测法术，所以地上每 2 秒随机掉一枚金币引它们出来。
        // 正式玩法做好（小偷从车上偷金币）之后把 debugCoinInterval 改回 0。
        var director = MinionSetup.AddDirector(root, track, material);
        director.debugCoinInterval = 0f;   // 小偷做好了：地上的金币来自被打掉的赃物和站点撒出的，不再随机掉
        director.debugMaxLooseCoins = 10;
        director.scavengerDelay = 0.5f;
        // 玩家双手捏金币
        foreach (var h in new[] { UnityEngine.XR.Hands.Handedness.Left, UnityEngine.XR.Hands.Handedness.Right })
        {
            root.AddComponent<CoinGrabber>().hand = h;
            root.AddComponent<MinionGrabber>().hand = h;   // 抓小人、扔小人、打小人
        }

        root.AddComponent<GuardianOff>();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Debug.Log("[MRTrainSetup] done");
    }

    /// <summary>MR Safeguard 需要 Spatial Mesh（系统用它判断真实障碍物）。</summary>
    static void EnableMRSafeguard()
    {
        var config = AssetDatabase.LoadAssetAtPath<PXR_ProjectSetting>(PxrSettingsPath);
        if (config == null)
        {
            Debug.LogWarning("[MRTrainSetup] 找不到 " + PxrSettingsPath);
            return;
        }
        config.mrSafeguard = true;
        config.spatialMesh = true;
        EditorUtility.SetDirty(config);
        AssetDatabase.SaveAssets();
    }
}
