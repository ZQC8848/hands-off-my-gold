using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 生成 Assets/Scenes/RoomTrackLab.unity：用房间快照（<see cref="TrackPlannerDebug.SnapshotPath"/>）还原地板、矮墙和家具，
/// 按房间生成整条铁轨，火车头 + 金币车厢放在起点。进入 Play 模式后列车沿铁轨从起点开到终点，再瞬移回起点循环。
/// 可以重复运行。
/// </summary>
static class RoomTrackLabSetup
{
    const string ScenePath = "Assets/Scenes/RoomTrackLab.unity";

    [MenuItem("Tools/Train/Setup Room Track Lab")]
    public static void Run()
    {
        var (material, spec) = TrainLabSetup.EnsureAssets();
        var snapshot = AssetDatabase.LoadAssetAtPath<TextAsset>(TrackPlannerDebug.SnapshotPath);
        var active = SceneManager.GetActiveScene();
        Scene scene = File.Exists(ScenePath)
            ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive)
            : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        foreach (var go in scene.GetRootGameObjects())
            Object.DestroyImmediate(go);

        var light = new GameObject("Directional Light").AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 1.2f;
        light.shadows = LightShadows.Soft;
        light.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
        SceneManager.MoveGameObjectToScene(light.gameObject, scene);

        var preview = new GameObject("RoomPreview (editor only)", typeof(MeshFilter), typeof(MeshRenderer));
        preview.tag = "EditorOnly";
        SceneManager.MoveGameObjectToScene(preview, scene);
        var rp = preview.AddComponent<RoomPreview>();
        rp.snapshot = snapshot;
        rp.paletteMaterial = material;
        rp.Rebuild();

        var trackGo = new GameObject("RoomTrack", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(trackGo, scene);
        var track = trackGo.AddComponent<RoomTrackGenerator>();
        track.rail = spec;
        track.snapshot = snapshot;
        track.paletteMaterial = material;
        track.Rebuild();
        Debug.Log("[RoomTrackLab] " + string.Join("\n", track.LastPlan.log));

        // 列车先沿 +Z 摆直、挂钩对齐（TrackRunner 从这里量车距），再放到起点
        var cars = TrainLabSetup.BuildConsist(scene, material, spec, new Vector3(0f, spec.RailTop, 0f));
        var runner = new GameObject("TrackRunner").AddComponent<TrackRunner>();
        SceneManager.MoveGameObjectToScene(runner.gameObject, scene);
        runner.track = track;
        runner.cars = cars;
        runner.speed = 0.3f;
        runner.Teleport(0f);
        var stations = TrainLabSetup.AddStations(runner.gameObject, track, runner, cars, material);
        stations.buildOnStart = true;
        // 测试场景里地上不停掉金币，一次能看到很多拾荒者
        MinionSetup.AddDirector(runner.gameObject, track, material).debugCoinInterval = 1.2f;

        // 地板碰撞体（RoomFloor 层）：没倒进车里的金币落在地上。真机上由 RoomWalls 按扫描的地板生成。
        var floor = new GameObject("FloorCollider").AddComponent<BoxCollider>();
        SceneManager.MoveGameObjectToScene(floor.gameObject, scene);
        int roomFloor = LayerMask.NameToLayer("RoomFloor");
        if (roomFloor >= 0)
            floor.gameObject.layer = roomFloor;
        float floorY = track.Room != null ? track.Room.floorY : 0f;
        floor.center = new Vector3(-2.7f, floorY - 0.1f, 4f);
        floor.size = new Vector3(20f, 0.2f, 20f);

        var cam = new GameObject("Camera").AddComponent<Camera>();
        cam.nearClipPlane = 0.02f;
        var start = track.PoseAt(0f).position;
        cam.transform.position = start + new Vector3(1.5f, 1.4f, -1.5f);
        cam.transform.LookAt(start + Vector3.up * 0.2f);
        SceneManager.MoveGameObjectToScene(cam.gameObject, scene);

        EditorSceneManager.SaveScene(scene, ScenePath);
        if (scene != active)
            EditorSceneManager.CloseScene(scene, true);
    }
}
