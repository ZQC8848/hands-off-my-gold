using UnityEditor;
using UnityEngine;

/// <summary>
/// 笨鹅的预制体：Blender 里手工建的低模（Assets/Minions/Models/Goose.fbx，单位是米，每个部件都是封闭的）加 <see cref="Goose"/> 组件。
/// 结构：Goose（组件、触发碰撞体）→ Model（飞的时候往前倾）→ 模型（身体 + 左右翅膀）和 FeetAnchor（两只脚中间，乘客抓的地方）。
/// </summary>
public static class GooseSetup
{
    const string FbxPath = "Assets/Minions/Models/Goose.fbx";
    public const string PrefabPath = "Assets/Minions/Prefabs/Goose.prefab";

    [MenuItem("Tools/Minions/Build Goose")]
    public static void Build()
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Minions/Models/MinionPropsPalette.mat");
        var mi = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
        mi.bakeAxisConversion = true;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        // 鹅是圆滚滚的有机形体：法线按 80° 重新算成平滑的（Blender 导出的是每个面独立的硬边）
        mi.importNormals = ModelImporterNormals.Calculate;
        mi.normalCalculationMode = ModelImporterNormalCalculationMode.AreaAndAngleWeighted;
        mi.normalSmoothingAngle = 80f;
        mi.weldVertices = true;
        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "MinionPropsPalette"), mat);
        mi.SaveAndReimport();

        var root = new GameObject("Goose");
        var model = new GameObject("Model").transform;
        model.SetParent(root.transform, false);
        var turn = new GameObject("Turn").transform;
        turn.SetParent(model, false);
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath), turn);
        Transform wingL = null, wingR = null;
        MeshFilter body = null;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r.name == "WingL") wingL = r.transform;
            else if (r.name == "WingR") wingR = r.transform;
            else body = r.GetComponent<MeshFilter>();
        }
        // 嘴在哪边哪边就是正面：身体上半部分里，水平方向离中轴最远的顶点就是嘴尖。嘴朝后的话把模型转 180°
        var bounds = new Bounds();
        bool any = false;
        Vector3 beak = Vector3.zero;
        float far = 0f;
        var verts = body.sharedMesh.vertices;
        var world = new Vector3[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            world[i] = body.transform.TransformPoint(verts[i]);
            if (!any) { bounds = new Bounds(world[i], Vector3.zero); any = true; }
            else bounds.Encapsulate(world[i]);
        }
        foreach (var p in world)
            if (p.y > bounds.center.y && Mathf.Abs(p.z) > far)
            {
                far = Mathf.Abs(p.z);
                beak = p;
            }
        if (beak.z < 0f)
        {
            turn.localRotation = Quaternion.Euler(0f, 180f, 0f);
            for (int i = 0; i < verts.Length; i++)
                world[i] = body.transform.TransformPoint(verts[i]);
        }
        // 两只脚中间：最低的那一层顶点的中心
        Vector3 feet = Vector3.zero;
        int n = 0;
        foreach (var p in world)
            if (p.y < bounds.min.y + 0.012f)
            {
                feet += p;
                n++;
            }
        feet /= Mathf.Max(n, 1);
        var anchor = new GameObject("FeetAnchor").transform;
        anchor.SetParent(model, false);
        anchor.position = new Vector3(0f, bounds.min.y, feet.z);

        var col = root.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = 0.16f;
        var goose = root.AddComponent<Goose>();
        goose.model = model;
        goose.feetAnchor = anchor;
        // 翅膀的名字是按 Blender 里的 X 定的，导进来可能左右互换：按现在的位置重新认
        if (wingL != null && wingR != null && wingL.position.x > wingR.position.x)
            (wingL, wingR) = (wingR, wingL);
        goose.wingLeft = wingL;
        goose.wingRight = wingR;
        // 翅膀是一片朝前的板（板面的法线是鹅的前后方向）。扇的时候要沿板面的法线拍，
        // 所以转轴是板面里垂直于翼展的那个方向，也就是鹅站着时的上下方向（换算到翅膀自己的局部坐标）。
        // 以前绕前后方向转，翅膀是在自己的平面里上下划，像切东西，不像扇。
        if (wingL != null)
            goose.wingAxis = wingL.InverseTransformDirection(Vector3.up);
        bool hasWings = wingL != null && wingR != null;   // 下面销毁之后再判就永远是"缺"了
        PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        Debug.Log($"[GooseSetup] 笨鹅预制体已生成：包围盒 {bounds.size}，嘴 {beak}，脚 {feet}，翅膀 {(hasWings ? "有" : "缺")}");
    }
}
