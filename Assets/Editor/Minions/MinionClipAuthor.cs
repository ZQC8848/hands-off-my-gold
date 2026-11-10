using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 直接用代码给小人写动画（美术流程文档里的"档 2 固定姿势"和"档 5 关键帧"）。
/// 姿势用"骨骼相对静止姿势（T-pose）的世界旋转增量"来描述，和 <see cref="MixamoClipBuilder"/> 同一套约定：
/// 角色朝 +Z、Y 向上，左手在 -X。没写到的骨骼保持相对父骨骼的静止姿势。
/// 生成的动画只包含 <c>bones</c> 里列出的骨骼的曲线，所以只列手臂的动画可以放在覆盖层上，下半身照常播放跑步。
/// </summary>
public static class MinionClipAuthor
{
    const string RigPrefab = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/character default.prefab";
    const string PackAnims = "Assets/Pack_PartyCharacters/Animations/";

    static readonly string[] AllBones =
    {
        "Hips", "Spine", "Spine1", "Spine2", "Head",
        "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
        "RightShoulder", "RightArm", "RightForeArm", "RightHand",
        "LeftUpLeg", "LeftLeg", "LeftFoot", "RightUpLeg", "RightLeg", "RightFoot",
    };

    static readonly string[] RightArmBones = { "RightShoulder", "RightArm", "RightForeArm", "RightHand" };
    static readonly string[] BothArmBones =
    {
        "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand", "RightShoulder", "RightArm", "RightForeArm", "RightHand",
    };

    /// <summary>一个关键姿势。</summary>
    public class Pose
    {
        public float time;
        public Vector3 hipsOffset;
        /// <summary>骨骼名 → 世界旋转增量。</summary>
        public readonly Dictionary<string, Quaternion> delta = new();
        /// <summary>骨骼名 → 希望这根骨骼指向的世界方向（从它指向子骨骼）。</summary>
        public readonly Dictionary<string, Vector3> aim = new();

        public Pose At(float t) { time = t; return this; }
        public Pose Hips(float x, float y, float z) { hipsOffset = new Vector3(x, y, z); return this; }
        public Pose Rot(string bone, Quaternion q) { delta[bone] = q; return this; }
        public Pose Aim(string bone, float x, float y, float z) { aim[bone] = new Vector3(x, y, z).normalized; return this; }
        /// <summary>"Left"/"Right" → 让这只手的指尖够到 target（角色根坐标），hint 是手肘偏向的方向。</summary>
        public readonly Dictionary<string, (Vector3 target, Vector3 hint, float tipScale)> reach = new();
        /// <param name="tipScale">
        /// 第二段（前臂）按几倍长度算。1 = 手真的碰到 target；
        /// 2 = 手停在 target 前面一个前臂的长度（举金币用：手举不到那么高，金币略微浮在手的上方）。
        /// </param>
        public Pose Reach(string side, Vector3 target, Vector3 hint, float tipScale = 1f) { reach[side] = (target, hint, tipScale); return this; }
    }

    /// <summary>手臂自然下垂、略微外撑（胶囊身体很粗，垂直下垂会埋进身体）。</summary>
    static Pose ArmsDown(Pose p)
    {
        return p.Aim("LeftArm", -0.42f, -0.9f, 0.05f).Aim("LeftForeArm", -0.15f, -1f, 0.12f).Aim("LeftHand", -0.1f, -1f, 0.12f)
                .Aim("RightArm", 0.42f, -0.9f, 0.05f).Aim("RightForeArm", 0.15f, -1f, 0.12f).Aim("RightHand", 0.1f, -1f, 0.12f);
    }

    /// <summary>胯部下沉 drop 米时两条腿的弯曲（脚留在原地）。</summary>
    static Pose Squat(Pose p, float drop, float thigh = 0.34f, float shin = 0.315f)
    {
        float full = thigh + shin, d = Mathf.Clamp(full - drop, 0.2f, full);
        float a = Mathf.Acos(Mathf.Clamp((thigh * thigh + d * d - shin * shin) / (2f * thigh * d), -1f, 1f)) * Mathf.Rad2Deg;
        float b = Mathf.Acos(Mathf.Clamp((shin * shin + d * d - thigh * thigh) / (2f * shin * d), -1f, 1f)) * Mathf.Rad2Deg;
        foreach (string side in new[] { "Left", "Right" })
        {
            p.Rot(side + "UpLeg", Quaternion.AngleAxis(-a, Vector3.right));
            p.Rot(side + "Leg", Quaternion.AngleAxis(b, Vector3.right));
            p.Rot(side + "Foot", Quaternion.identity);
        }
        return p.Hips(p.hipsOffset.x, -drop, p.hipsOffset.z);
    }

    /// <summary>上身整体前倾 deg 度（脊柱三节平分，头跟着上胸，不单独转）。</summary>
    static Pose Lean(Pose p, float deg)
    {
        for (int i = 0; i < 3; i++)
            p.Rot(i == 0 ? "Spine" : "Spine" + i, Quaternion.AngleAxis(deg * (i + 1) / 3f, Vector3.right));
        return p;
    }

    // ---------------------------------------------------------------- 具体动画

    /// <summary>麻袋袋口（手抓的位置）在角色根坐标里的位置，和麻袋从袋口垂下去的方向。</summary>
    public static readonly Vector3 SackGrip = new Vector3(0.40f, 1.80f, -0.42f);
    public static readonly Vector3 SackHang = new Vector3(0.10f, -0.90f, -0.48f);
    public const float SackYaw = 0f;

    /// <summary>右手过肩拽着背上的麻袋（覆盖层用，只有右臂的曲线）。</summary>
    public static AnimationClip BuildCarrySackPose()
    {
        Pose P(float t) => new Pose().At(t)
            .Aim("RightShoulder", 1f, 0.1f, 0f)
            .Reach("Right", SackGrip, new Vector3(0.9f, -0.25f, 0.45f));
        return Build("Pose_CarrySack", new[] { P(0f), P(0.5f) }, RightArmBones, true);
    }

    /// <summary>
    /// 小偷举着金币时金币的位置（角色根坐标）：头顶前上方，戴高帽子也不会挡住。
    /// 手臂只有 0.85 长，其实够不到这么高，所以金币略微浮在手的上方（用户 2026-11-09 选的就是这个样子）。
    /// </summary>
    public static readonly Vector3 CoinCarry = new Vector3(0f, 2.62f, 0.55f);

    /// <summary>双手把金币举在头顶前上方（覆盖层用，只有两条手臂的曲线）。</summary>
    public static AnimationClip BuildCarryOverheadPose()
    {
        Pose P(float t) => new Pose().At(t)
            .Reach("Left", CoinCarry + new Vector3(-0.24f, -0.06f, 0f), new Vector3(-1f, -0.3f, 0.2f), 2f)
            .Reach("Right", CoinCarry + new Vector3(0.24f, -0.06f, 0f), new Vector3(1f, -0.3f, 0.2f), 2f);
        return Build("Pose_CarryOverhead", new[] { P(0f), P(0.5f) }, BothArmBones, true);
    }

    /// <summary>下蹲，右手往前下方够一下，再站起来（约 0.6 秒）。</summary>
    public static AnimationClip BuildPickUp()
    {
        var stand = ArmsDown(new Pose().At(0f));
        var down = Squat(Lean(ArmsDown(new Pose().At(0.25f)), 38f), 0.36f)
            .Aim("RightArm", 0.2f, -0.9f, 0.45f).Aim("RightForeArm", 0f, -0.95f, 0.35f).Aim("RightHand", 0f, -0.95f, 0.35f)
            .Aim("LeftArm", -0.6f, -0.6f, -0.3f).Aim("LeftForeArm", -0.4f, -0.8f, -0.3f).Aim("LeftHand", -0.4f, -0.8f, -0.3f);
        var hold = Squat(Lean(ArmsDown(new Pose().At(0.35f)), 40f), 0.38f);
        foreach (var kv in down.aim)
            hold.aim[kv.Key] = kv.Value;
        var up = ArmsDown(new Pose().At(0.62f));
        return Build("PickUp", new[] { stand, down, hold, up }, AllBones, false);
    }

    // ---------------------------------------------------------------- 写入

    public static AnimationClip Build(string name, Pose[] poses, string[] bones, bool loop, float fps = 30f)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefab);
        var go = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var tf = new Dictionary<string, Transform>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (!tf.ContainsKey(t.name))
                    tf[t.name] = t;
            int n = AllBones.Length;
            var bone = new Transform[n];
            var restLocal = new Quaternion[n];
            var restWorld = new Quaternion[n];
            var restDir = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                bone[i] = tf[AllBones[i]];
                restLocal[i] = bone[i].localRotation;
                restWorld[i] = bone[i].rotation;
                // 指向第一个子骨骼（叶子骨骼用自己的 _end）
                Transform child = null;
                foreach (Transform c in bone[i])
                    if (Array.IndexOf(AllBones, c.name) >= 0 || c.name.EndsWith("_end"))
                    {
                        child = c;
                        if (c.name != "LeftShoulder" && c.name != "RightShoulder" && !c.name.EndsWith("UpLeg"))
                            break;
                    }
                // 没有子骨骼的（手、头、脚）：沿父骨骼的方向延伸
                restDir[i] = child != null ? (child.position - bone[i].position).normalized : (bone[i].position - bone[i].parent.position).normalized;
            }
            var hips = tf["Hips"];
            Vector3 hipsRestWorld = hips.position;
            Transform footL = tf["LeftFoot"], footR = tf["RightFoot"];
            float footRestL = footL.position.y, footRestR = footR.position.y;

            // 每个关键姿势 → 每根骨骼的局部旋转 + Hips 局部位置
            var keyLocal = new Quaternion[poses.Length][];
            var keyHips = new Vector3[poses.Length];
            for (int k = 0; k < poses.Length; k++)
            {
                for (int i = 0; i < n; i++)
                    bone[i].localRotation = restLocal[i];
                hips.position = hipsRestWorld + poses[k].hipsOffset;
                foreach (var kv in poses[k].reach)
                {
                    // 两段 IK：上臂一段，前臂和手当成一段直的
                    Transform arm = tf[kv.Key + "Arm"], fore = tf[kv.Key + "ForeArm"], hand = tf[kv.Key + "Hand"];
                    Vector3 s = arm.position, target = kv.Value.target;
                    // 手臂的网格到手骨骼的位置就结束了（量过：手部顶点没有超出手骨骼），所以第二段就是前臂的长度
                    float a = Vector3.Distance(arm.position, fore.position), b = Vector3.Distance(fore.position, hand.position) * kv.Value.tipScale;
                    Vector3 st = target - s;
                    float d = Mathf.Clamp(st.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.01f);
                    Vector3 u = st.normalized;
                    Vector3 w = Vector3.ProjectOnPlane(kv.Value.hint, u).normalized;
                    float cos = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
                    Vector3 elbow = s + a * (cos * u + Mathf.Sqrt(1f - cos * cos) * w);
                    Vector3 endPoint = s + u * d;
                    poses[k].aim[kv.Key + "Arm"] = (elbow - s).normalized;
                    poses[k].aim[kv.Key + "ForeArm"] = (endPoint - elbow).normalized;
                    poses[k].aim[kv.Key + "Hand"] = (endPoint - elbow).normalized;
                }
                for (int i = 0; i < n; i++)   // AllBones 是父在前的顺序
                {
                    if (poses[k].delta.TryGetValue(AllBones[i], out var q))
                        bone[i].rotation = q * restWorld[i];
                    else if (poses[k].aim.TryGetValue(AllBones[i], out var dir))
                        bone[i].rotation = Quaternion.FromToRotation(restDir[i], dir) * restWorld[i];
                }
                keyLocal[k] = new Quaternion[n];
                for (int i = 0; i < n; i++)
                    keyLocal[k][i] = bone[i].localRotation;
                keyHips[k] = hips.localPosition;
            }

            float length = poses[^1].time;
            int frames = Mathf.Max(2, Mathf.RoundToInt(length * fps) + 1);
            var clip = new AnimationClip { name = name, frameRate = fps };
            string[] props = { "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
            foreach (string bn in bones)
            {
                int i = Array.IndexOf(AllBones, bn);
                var c = new AnimationCurve[4];
                for (int j = 0; j < 4; j++)
                    c[j] = new AnimationCurve();
                Quaternion prev = Quaternion.identity;
                for (int f = 0; f < frames; f++)
                {
                    float t = f / fps;
                    Segment(poses, t, out int a, out int b, out float u);
                    Quaternion q = Quaternion.Slerp(keyLocal[a][i], keyLocal[b][i], u);
                    if (f > 0 && Quaternion.Dot(prev, q) < 0f)
                        q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                    prev = q;
                    c[0].AddKey(t, q.x); c[1].AddKey(t, q.y); c[2].AddKey(t, q.z); c[3].AddKey(t, q.w);
                }
                string path = AnimationUtility.CalculateTransformPath(bone[i], go.transform);
                for (int j = 0; j < 4; j++)
                    clip.SetCurve(path, typeof(Transform), props[j], c[j]);
            }
            if (Array.IndexOf(bones, "Hips") >= 0)
            {
                var px = new AnimationCurve(); var py = new AnimationCurve(); var pz = new AnimationCurve();
                for (int f = 0; f < frames; f++)
                {
                    float t = f / fps;
                    Segment(poses, t, out int a, out int b, out float u);
                    // 把这一帧的姿势摆出来，量脚的高度，再把胯部上下挪到"较低的那只脚正好踩在地上"。
                    // 腿的弯曲是按角度插值的、胯部是按位置插值的，两者中间对不上，不这样修脚会离地或者陷进地里。
                    for (int i = 0; i < n; i++)
                        bone[i].localRotation = Quaternion.Slerp(keyLocal[a][i], keyLocal[b][i], u);
                    hips.localPosition = Vector3.Lerp(keyHips[a], keyHips[b], u);
                    float lift = Mathf.Min(footL.position.y - footRestL, footR.position.y - footRestR);
                    hips.position -= Vector3.up * lift;
                    Vector3 p = hips.localPosition;
                    px.AddKey(t, p.x); py.AddKey(t, p.y); pz.AddKey(t, p.z);
                }
                string path = AnimationUtility.CalculateTransformPath(hips, go.transform);
                clip.SetCurve(path, typeof(Transform), "localPosition.x", px);
                clip.SetCurve(path, typeof(Transform), "localPosition.y", py);
                clip.SetCurve(path, typeof(Transform), "localPosition.z", pz);
                MixamoClipBuilder.PinArmature(clip, hips.parent, go.transform, length);
            }
            clip.EnsureQuaternionContinuity();
            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            return Save(clip);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static void Segment(Pose[] poses, float t, out int a, out int b, out float u)
    {
        a = 0;
        while (a < poses.Length - 2 && t > poses[a + 1].time)
            a++;
        b = Mathf.Min(a + 1, poses.Length - 1);
        float span = poses[b].time - poses[a].time;
        u = span > 1e-5f ? Mathf.Clamp01((t - poses[a].time) / span) : 0f;
        u = u * u * (3f - 2f * u);
    }

    static AnimationClip Save(AnimationClip clip)
    {
        Directory.CreateDirectory(MixamoClipBuilder.OutDir);
        string path = $"{MixamoClipBuilder.OutDir}/{clip.name}.anim";
        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(clip, existing);
            UnityEngine.Object.DestroyImmediate(clip);
            EditorUtility.SetDirty(existing);
            AssetDatabase.SaveAssets();
            return existing;
        }
        AssetDatabase.CreateAsset(clip, path);
        AssetDatabase.SaveAssets();
        return clip;
    }

    /// <summary>把麻袋挂到上胸骨骼（Spine2）下：手的姿势相对上胸是固定的，所以麻袋跟着上胸走就一直在手里。</summary>
    static void AttachSack(GameObject root)
    {
        const string sackPath = "Assets/Minions/Models/Sack.fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(sackPath);
        var palette = AssetDatabase.LoadAssetAtPath<Material>("Assets/Train/TrainPalette.mat");
        if (!importer.bakeAxisConversion || importer.importAnimation)
        {
            importer.bakeAxisConversion = true;
            importer.importAnimation = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "TrainPalette"), palette);
            importer.SaveAndReimport();
        }
        Transform spine2 = null;
        Transform oldSack = null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Spine2") spine2 = t;
            if (t.name == "Sack") oldSack = t;
        }
        if (oldSack != null)
            UnityEngine.Object.DestroyImmediate(oldSack.gameObject);
        // 外面套一个空物体定位（原点在袋口，-Y 是袋身垂下的方向），模型自己的导入缩放和旋转留在里面不动
        var sack = new GameObject("Sack");
        sack.transform.SetParent(spine2, false);
        sack.transform.position = root.transform.TransformPoint(SackGrip);
        sack.transform.rotation = root.transform.rotation * Quaternion.FromToRotation(Vector3.down, SackHang.normalized) * Quaternion.AngleAxis(SackYaw, Vector3.up);
        // 小人的骨架根节点缩放是 0.01，换算回来让麻袋保持模型里的大小
        Vector3 ls = sack.transform.lossyScale;
        sack.transform.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(sackPath), sack.transform);
        model.name = "SackModel";
        foreach (var r in sack.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterial = palette;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    // ---------------------------------------------------------------- 普通小偷

    static readonly string[] ThiefHats = { "party hat", "hat", "hair", "egg", "pineapple" };
    // 不用蓝色系：蓝色留给友军。也不用红色：红色留给炸药手（用户 2026-11-09 定）
    static readonly string[] ThiefColors = { "Cream", "Brown", "Green", "Yellow", "Orange", "Pink", "Grey" };

    /// <summary>
    /// 普通小偷的预制体和 Animator：身体用素材包的默认小人，头上挂 5 顶可选的帽子（进场时随机开一顶或都不开），
    /// 上胸下面有一个 CoinAnchor 放举着的金币；第二层 Carry 是"双手举过头"的覆盖层。
    /// </summary>
    [MenuItem("Tools/Minions/Build Thief")]
    public static void BuildThief()
    {
        BuildThiefLike("Thief", ThiefHats, ThiefColors, null, BuildCarryOverheadPose(), CoinCarry, t =>
        {
            t.maxHealth = 20f;
        });
        // 大块头：维京头盔，深色身体，体型 1.4 倍；慢、血厚、一次抱走 3 枚、占两个站位、落车时晃车、有血条、很重
        BuildThiefLike("Brute", new[] { "viking helmet" }, new[] { "Brown", "Grey" }, "2", BuildCarryHugPose(), CoinHug, t =>
        {
            t.maxHealth = 60f;
            t.sizeMultiplier = 1.4f;
            t.approachSpeed = 0.5f;
            t.fleeSpeed = 0.7f;
            t.stealCount = 3;
            t.seatsNeeded = 2;
            t.landShakeSpill = 3;
            t.noHatChance = 0f;
            t.jumpTime = 0.8f;
            t.jumpApex = 0.22f;
            t.cartTime = 1.4f;
            t.stealDelay = 0.8f;
            t.showHealthBar = true;
            t.throwFactor = 0.5f;
            t.knockbackPerDamage = 0.004f;
            t.staggerTime = 0.2f;
            t.runAnimSpeed = 1.1f;
        });
        // 飞毛腿：交通锥，体型略小，脚上一双大红跑鞋；快。第一下把鞋打掉（变慢），第二下才倒，所以血量是 20
        BuildThiefLike("Sprinter", new[] { "traffic cone" }, new[] { "Yellow", "Orange", "Green", "Pink" }, "0", BuildCarryOverheadPose(), CoinCarry, t =>
        {
            t.maxHealth = 20f;
            t.sizeMultiplier = 0.88f;
            t.approachSpeed = 1.8f;
            t.fleeSpeed = 2.2f;
            t.noHatChance = 0f;
            t.jumpTime = 0.4f;
            t.cartTime = 0.7f;
            t.stealDelay = 0.4f;
            t.runAnimSpeed = 2.2f;
        });
        AttachShoes("Assets/Minions/Prefabs/Sprinter.prefab");
    }

    /// <summary>
    /// 给小人穿上跑鞋（Assets/Minions/Models/Sneaker.fbx，Tripo 生成、Blender 整理）：左右脚的骨骼下各挂一只。
    /// 鞋的原点在脚踝正下方的鞋底，鞋头朝角色的正前方。鞋是独立的物体，被打掉时可以整只飞出去。
    /// </summary>
    static void AttachShoes(string prefabPath)
    {
        const string shoePath = "Assets/Minions/Models/Sneaker.fbx";
        const string texPath = "Assets/Minions/Models/MinionPropsPalette.png";
        const string matPath = "Assets/Minions/Models/MinionPropsPalette.mat";
        var ti = (TextureImporter)AssetImporter.GetAtPath(texPath);
        if (ti.filterMode != FilterMode.Point || ti.mipmapEnabled)
        {
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SaveAndReimport();
        }
        var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
        if (mat == null)
        {
            mat = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Train/TrainPalette.mat")) { name = "MinionPropsPalette" };
            AssetDatabase.CreateAsset(mat, matPath);
        }
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath));
        EditorUtility.SetDirty(mat);
        var mi = (ModelImporter)AssetImporter.GetAtPath(shoePath);
        mi.bakeAxisConversion = true;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "MinionPropsPalette"), mat);
        mi.SaveAndReimport();
        AssetDatabase.SaveAssets();

        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var shoes = new List<GameObject>();
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.StartsWith("Shoe_"))
                shoes.Add(t.gameObject);
        foreach (var old in shoes)
            UnityEngine.Object.DestroyImmediate(old);
        shoes.Clear();
        foreach (string side in new[] { "Left", "Right" })
        {
            Transform foot = null;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == side + "Foot")
                    foot = t;
            var holder = new GameObject("Shoe_" + side[0]);
            holder.transform.SetParent(foot, false);
            // 脚踝正下方、踩在地上；鞋头朝正前方
            holder.transform.position = new Vector3(foot.position.x, 0f, foot.position.z);
            holder.transform.rotation = Quaternion.identity;
            Vector3 ls = holder.transform.lossyScale;
            holder.transform.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
            var turn = new GameObject("Turn").transform;
            turn.SetParent(holder.transform, false);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(shoePath), turn);
            // 模型导进来之后鞋头朝哪边不一定：原点在离鞋跟 30% 处，所以水平方向上离原点最远的那一头就是鞋头
            var mf = model.GetComponentInChildren<MeshFilter>();
            Vector3 toe = Vector3.forward;
            float far = 0f;
            foreach (var v in mf.sharedMesh.vertices)
            {
                Vector3 p = turn.InverseTransformPoint(mf.transform.TransformPoint(v));
                p.y = 0f;
                if (p.sqrMagnitude > far)
                {
                    far = p.sqrMagnitude;
                    toe = p;
                }
            }
            // 取最接近的水平坐标轴
            toe = Mathf.Abs(toe.x) > Mathf.Abs(toe.z) ? new Vector3(Mathf.Sign(toe.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(toe.z));
            turn.localRotation = Quaternion.FromToRotation(toe, Vector3.forward);
            foreach (var r in model.GetComponentsInChildren<Renderer>())
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            shoes.Add(holder);
        }
        var thief = root.GetComponent<Thief>();
        thief.shoes = shoes.ToArray();
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);
    }

    /// <summary>大块头抱着一摞金币时金币的位置（角色根坐标）：胸前。</summary>
    public static readonly Vector3 CoinHug = new Vector3(0f, 1.72f, 0.66f);

    /// <summary>双臂抱在胸前（覆盖层用，只有两条手臂的曲线）：两只手托在一摞金币两侧。</summary>
    public static AnimationClip BuildCarryHugPose()
    {
        Pose P(float t) => new Pose().At(t)
            .Reach("Left", CoinHug + new Vector3(-0.24f, 0.02f, -0.04f), new Vector3(-1f, -0.6f, 0.1f))
            .Reach("Right", CoinHug + new Vector3(0.24f, 0.02f, -0.04f), new Vector3(1f, -0.6f, 0.1f));
        return Build("Pose_CarryHug", new[] { P(0f), P(0.5f) }, BothArmBones, true);
    }

    /// <param name="shade">只用这个深浅的身体材质（素材包每种颜色有 0、1、2 三个深浅），null 表示都用。</param>
    static void BuildThiefLike(string name, string[] hatNames, string[] colorNames, string shade, AnimationClip carry, Vector3 coinAnchor, Action<Thief> configure)
    {
        string ctrlPath = $"Assets/Minions/Animations/{name}.controller";
        AssetDatabase.DeleteAsset(ctrlPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        var sm = ctrl.layers[0].stateMachine;
        void Add(string state, string clipPath)
        {
            var st = sm.AddState(state);
            st.motion = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
        }
        Add("Idle", PackAnims + "Idle.anim");
        Add("Run", PackAnims + "running default.anim");
        Add("Jump", PackAnims + "Jump.anim");
        Add("Fall", PackAnims + "fall.anim");
        Add("Dizzy", MixamoClipBuilder.OutDir + "/DizzyIdle.anim");
        var layer = new AnimatorControllerLayer
        {
            name = "Carry",
            defaultWeight = 0f,
            blendingMode = AnimatorLayerBlendingMode.Override,
            stateMachine = new AnimatorStateMachine { name = "Carry", hideFlags = HideFlags.HideInHierarchy },
        };
        AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
        layer.stateMachine.AddState("CarryOverhead").motion = carry;
        ctrl.AddLayer(layer);
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        const string packPrefabs = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/";
        string prefabPath = $"Assets/Minions/Prefabs/{name}.prefab";
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(packPrefabs + "character default.prefab"));
        inst.name = name;
        inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Transform spine2 = null, holder = null;
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Spine2") spine2 = t;
            if (t.name == "customize_objects") holder = t;
        }
        // 帽子：从各自的预制体里把帽子物体复制过来，局部位置照抄
        var hats = new List<GameObject>();
        foreach (string hat in hatNames)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>($"{packPrefabs}character ({hat}).prefab");
            Transform srcHolder = null;
            foreach (var t in src.GetComponentsInChildren<Transform>(true))
                if (t.name == "customize_objects")
                    srcHolder = t;
            foreach (Transform child in srcHolder)
            {
                var copy = UnityEngine.Object.Instantiate(child.gameObject, holder, false);
                copy.name = child.name;
                copy.transform.localPosition = child.localPosition;
                copy.transform.localRotation = child.localRotation;
                copy.transform.localScale = child.localScale;
                copy.SetActive(false);
                hats.Add(copy);
            }
        }
        var anchor = new GameObject("CoinAnchor").transform;
        anchor.SetParent(spine2, false);
        anchor.position = inst.transform.TransformPoint(coinAnchor);
        anchor.rotation = inst.transform.rotation;

        inst.GetComponent<Animator>().runtimeAnimatorController = ctrl;
        var face = inst.AddComponent<MinionFace>();
        face.faces = AssetDatabase.LoadAssetAtPath<MinionFaceSet>(MinionFaceBuilder.SetPath);
        face.startExpression = MinionExpression.Sneaky;
        var thief = inst.AddComponent<Thief>();
        thief.hats = hats.ToArray();
        thief.coinAnchor = anchor;
        var data = new SerializedObject(AssetDatabase.LoadMainAssetAtPath("Assets/Pack_PartyCharacters/Resources/Scripts/CharacterData.asset"));
        var bm = data.FindProperty("bodyMaterials");
        var bodies = new List<Material>();
        for (int i = 0; i < bm.arraySize; i++)
        {
            var m = (Material)bm.GetArrayElementAtIndex(i).objectReferenceValue;
            foreach (string c in colorNames)
                if (m != null && m.name.StartsWith(c + " ") && (shade == null || m.name.EndsWith(" " + shade)))
                    bodies.Add(m);
        }
        thief.bodyMaterials = bodies.ToArray();
        configure(thief);
        Directory.CreateDirectory("Assets/Minions/Prefabs");
        PrefabUtility.SaveAsPrefabAsset(inst, prefabPath);
        UnityEngine.Object.DestroyImmediate(inst);
        Debug.Log($"[MinionClipAuthor] {name} 已生成：{hats.Count} 顶帽子，{bodies.Count} 种身体颜色。");
    }

    // ---------------------------------------------------------------- 炸药手

    /// <summary>炸药手举着炸药时右手的位置（角色根坐标）：右肩正上方偏外一点，炸药立在手上。</summary>
    public static readonly Vector3 BombHold = new Vector3(0.66f, 2.42f, 0.08f);
    static readonly Vector3 BombElbowHint = new Vector3(1f, -0.3f, -0.15f);

    /// <summary>右手把炸药举过头（覆盖层用，只有右臂的曲线）。</summary>
    public static AnimationClip BuildHoldBombPose()
    {
        Pose P(float t) => new Pose().At(t).Aim("RightShoulder", 1f, 0.3f, 0f).Reach("Right", BombHold, BombElbowHint);
        return Build("Pose_HoldBomb", new[] { P(0f), P(0.5f) }, RightArmBones, true);
    }

    /// <summary>
    /// 投掷（全身，0.62 秒）：从举着的姿势往后一仰蓄力 → 上身前甩、手臂从后上方抡到前上方（0.28 秒出手）→ 随势下压 → 站直。
    /// 出手时刻要和 <see cref="Bomber.releaseTime"/> 一致。
    /// </summary>
    public static AnimationClip BuildThrowBomb()
    {
        Pose Arm(Pose p, Vector3 upper, Vector3 fore) =>
            p.Aim("RightShoulder", 1f, 0.3f, 0f).Aim("RightArm", upper.x, upper.y, upper.z).Aim("RightForeArm", fore.x, fore.y, fore.z).Aim("RightHand", fore.x, fore.y, fore.z);
        var hold = Lean(ArmsDown(new Pose().At(0f)), -5f).Aim("RightShoulder", 1f, 0.3f, 0f).Reach("Right", BombHold, BombElbowHint);
        var wind = Arm(Lean(ArmsDown(new Pose().At(0.16f)), -17f), new Vector3(0.35f, 0.75f, -0.55f), new Vector3(0.2f, 0.45f, -0.87f));
        var release = Arm(Lean(ArmsDown(new Pose().At(0.28f)), 12f), new Vector3(0.25f, 0.72f, 0.64f), new Vector3(0.1f, 0.55f, 0.83f));
        var follow = Arm(Lean(ArmsDown(new Pose().At(0.40f)), 24f), new Vector3(0.22f, -0.2f, 0.95f), new Vector3(0.05f, -0.55f, 0.83f));
        var stand = ArmsDown(new Pose().At(0.62f));
        return Build("ThrowBomb", new[] { hold, wind, release, follow, stand }, AllBones, false);
    }

    /// <summary>炸药的预制体：Blender 建的模型（Assets/Minions/Models/Bomb.fbx，小人的原始尺寸）加 <see cref="Bomb"/> 组件和一个触发碰撞体。</summary>
    static GameObject BuildBombPrefab()
    {
        const string fbxPath = "Assets/Minions/Models/Bomb.fbx";
        const string prefabPath = "Assets/Minions/Prefabs/Bomb.prefab";
        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Minions/Models/MinionPropsPalette.mat");
        var mi = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
        mi.bakeAxisConversion = true;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "MinionPropsPalette"), mat);
        mi.SaveAndReimport();

        var root = new GameObject("Bomb");
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath), root.transform);
        model.name = "BombModel";
        GameObject spark = null;
        var bounds = new Bounds();
        bool any = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r.name == "Spark")
                spark = r.gameObject;
            else if (!any) { bounds = r.bounds; any = true; }
            else bounds.Encapsulate(r.bounds);
        }
        // 触发碰撞体：比模型大一圈，法术好打中；不挡金币也不挡别的东西
        var col = root.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = 0.5f;
        var bomb = root.AddComponent<Bomb>();
        bomb.spark = spark;
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        UnityEngine.Object.DestroyImmediate(root);
        Debug.Log($"[MinionClipAuthor] 炸药预制体已生成：模型包围盒 {bounds.size}，中心 {bounds.center}，火花 {(spark != null ? "有" : "没找到")}。");
        return prefab;
    }

    /// <summary>安全帽的帽檐在小人根坐标里的高度。</summary>
    public const float HelmetY = 2.16f;

    /// <summary>
    /// 把一件 Blender 建的装备（小人的原始尺寸）挂到骨骼下。at 是模型原点在角色根坐标里的位置。
    /// 模型里名叫 frontMarker 的子物体在正面：导进来后如果它跑到了背面，就把整件装备转 180°。
    /// </summary>
    /// <summary>装备模型的导入设置。要在实例化角色之前做：重新导入资源会让场景里还没存成预制体的临时物体失效。</summary>
    static void ImportGear(string fbxPath, Material mat)
    {
        var mi = (ModelImporter)AssetImporter.GetAtPath(fbxPath);
        mi.bakeAxisConversion = true;
        mi.importAnimation = false;
        mi.importCameras = false;
        mi.importLights = false;
        mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "MinionPropsPalette"), mat);
        mi.SaveAndReimport();
    }

    static void AttachGear(Transform root, Transform bone, string fbxPath, string name, Vector3 at, string frontMarker, Material mat)
    {
        var holder = new GameObject(name).transform;
        holder.SetParent(bone, false);
        holder.position = root.TransformPoint(at);
        holder.rotation = root.rotation;
        Vector3 ls = holder.lossyScale;
        holder.localScale = new Vector3(1f / ls.x, 1f / ls.y, 1f / ls.z);
        var model = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath), holder);
        foreach (var r in holder.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r.name == frontMarker && root.InverseTransformPoint(r.bounds.center).z < 0f)
                holder.rotation = root.rotation * Quaternion.Euler(0f, 180f, 0f);
        }
    }

    /// <summary>
    /// 炸药手的预制体和 Animator：红色身体、矿工安全帽、斜挎弹带，右手举着炸药（炸药是运行时单独的物体，跟着右手下面的 BombAnchor 走）；
    /// 基础层多一个 Throw 状态，第二层 Carry 是"单手举过头"的覆盖层。
    /// </summary>
    [MenuItem("Tools/Minions/Build Bomber")]
    public static void BuildBomber()
    {
        var hold = BuildHoldBombPose();
        var toss = BuildThrowBomb();
        var bombPrefab = BuildBombPrefab();
        // 所有要重新导入资源的步骤都放在实例化角色之前
        var propMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/Minions/Models/MinionPropsPalette.mat");
        ImportGear("Assets/Minions/Models/MinerHelmet.fbx", propMat);
        ImportGear("Assets/Minions/Models/Bandolier.fbx", propMat);
        const string ctrlPath = "Assets/Minions/Animations/Bomber.controller";
        AssetDatabase.DeleteAsset(ctrlPath);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ctrlPath);
        var sm = ctrl.layers[0].stateMachine;
        void Add(string state, AnimationClip clip) => sm.AddState(state).motion = clip;
        Add("Idle", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "Idle.anim"));
        Add("Run", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "running default.anim"));
        Add("Jump", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "Jump.anim"));
        Add("Fall", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "fall.anim"));
        Add("Dizzy", AssetDatabase.LoadAssetAtPath<AnimationClip>(MixamoClipBuilder.OutDir + "/DizzyIdle.anim"));
        Add("Throw", toss);
        Add("PickUp", BuildPickUp());
        var layer = new AnimatorControllerLayer
        {
            name = "Carry",
            defaultWeight = 0f,
            blendingMode = AnimatorLayerBlendingMode.Override,
            stateMachine = new AnimatorStateMachine { name = "Carry", hideFlags = HideFlags.HideInHierarchy },
        };
        AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
        layer.stateMachine.AddState("HoldBomb").motion = hold;
        ctrl.AddLayer(layer);
        // 第三层：扔完炸药去捡金币时，双手把金币举过头（和普通小偷同一个姿势）
        var coinLayer = new AnimatorControllerLayer
        {
            name = "CarryCoin",
            defaultWeight = 0f,
            blendingMode = AnimatorLayerBlendingMode.Override,
            stateMachine = new AnimatorStateMachine { name = "CarryCoin", hideFlags = HideFlags.HideInHierarchy },
        };
        AssetDatabase.AddObjectToAsset(coinLayer.stateMachine, ctrl);
        coinLayer.stateMachine.AddState("CarryOverhead").motion = BuildCarryOverheadPose();
        ctrl.AddLayer(coinLayer);
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        const string packPrefabs = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/";
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(packPrefabs + "character default.prefab"));
        inst.name = "Bomber";
        inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        Transform hand = null, fore = null, holder = null, spine2 = null;
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Spine2") spine2 = t;
            if (t.name == "RightHand") hand = t;
            if (t.name == "RightForeArm") fore = t;
            if (t.name == "customize_objects") holder = t;
        }
        // 装备：矿工安全帽戴在头上（跟着 Head 骨骼），弹带斜挎在身上（跟着 Spine1，身体弯的时候会有一点穿插）
        Transform head = null, spine1 = null;
        foreach (var t in inst.GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Head") head = t;
            if (t.name == "Spine1") spine1 = t;
        }
        AttachGear(inst.transform, head, "Assets/Minions/Models/MinerHelmet.fbx", "Helmet", new Vector3(0f, HelmetY, 0f), "Lamp", propMat);
        AttachGear(inst.transform, spine1, "Assets/Minions/Models/Bandolier.fbx", "Bandolier", Vector3.zero, "Sticks", propMat);
        // 炸药的挂点：顺着前臂的方向再往外 0.3（举起来时就是手的正上方），炸药的中心放在这里
        var anchor = new GameObject("BombAnchor").transform;
        anchor.SetParent(hand, false);
        anchor.position = hand.position + (hand.position - fore.position).normalized * 0.3f;

        inst.GetComponent<Animator>().runtimeAnimatorController = ctrl;
        var face = inst.AddComponent<MinionFace>();
        face.faces = AssetDatabase.LoadAssetAtPath<MinionFaceSet>(MinionFaceBuilder.SetPath);
        face.startExpression = MinionExpression.EvilGrin;
        var bomber = inst.AddComponent<Bomber>();
        bomber.bombPrefab = bombPrefab;
        bomber.bombAnchor = anchor;
        const string lineMatPath = "Assets/Minions/Models/BombWarningLine.mat";
        var lineMat = AssetDatabase.LoadAssetAtPath<Material>(lineMatPath);
        if (lineMat == null)
        {
            lineMat = new Material(AssetDatabase.LoadAssetAtPath<Shader>("Assets/Minions/Shaders/WarningLine.shader")) { name = "BombWarningLine" };
            AssetDatabase.CreateAsset(lineMat, lineMatPath);
        }
        bomber.lineMaterial = lineMat;
        var coinAnchor = new GameObject("CoinAnchor").transform;
        coinAnchor.SetParent(spine2, false);
        coinAnchor.position = inst.transform.TransformPoint(CoinCarry);
        coinAnchor.rotation = inst.transform.rotation;
        bomber.coinAnchor = coinAnchor;
        bomber.maxHealth = 20f;
        bomber.speed = 1f;
        bomber.runAnimSpeed = 1.3f;
        var data = new SerializedObject(AssetDatabase.LoadMainAssetAtPath("Assets/Pack_PartyCharacters/Resources/Scripts/CharacterData.asset"));
        var bm = data.FindProperty("bodyMaterials");
        var bodies = new List<Material>();
        for (int i = 0; i < bm.arraySize; i++)
        {
            var m = (Material)bm.GetArrayElementAtIndex(i).objectReferenceValue;
            // 红色的身体（用户 2026-11-09 定）：红色只给炸药手用。只用最正的那一种红（Red 1），浅红和暗红都不用
            if (m != null && m.name == "Red 1")
                bodies.Add(m);
        }
        bomber.bodyMaterials = bodies.ToArray();
        // 预制体里默认的身体颜色也换成红的（运行时进场还会再随机一次深浅）
        foreach (var smr in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (smr.bones.Length > 0 && bodies.Count > 0)
            {
                var mats = smr.sharedMaterials;
                mats[0] = bodies[0];
                smr.sharedMaterials = mats;
                break;
            }
        PrefabUtility.SaveAsPrefabAsset(inst, "Assets/Minions/Prefabs/Bomber.prefab");
        UnityEngine.Object.DestroyImmediate(inst);
        Debug.Log($"[MinionClipAuthor] Bomber 已生成：{bodies.Count} 种身体颜色。");
    }

    // ---------------------------------------------------------------- 拾荒者的 Animator

    /// <summary>
    /// 拾荒者的 AnimatorController：基础层是各个状态（代码里用 CrossFade 按名字切换，不连过渡线），
    /// 第二层 Carry 是覆盖层，只有右臂的"拽麻袋"姿势，权重由代码设。
    /// </summary>
    [MenuItem("Tools/Minions/Build Scavenger Animations")]
    public static void BuildScavenger()
    {
        var carry = BuildCarrySackPose();
        var pickUp = BuildPickUp();
        const string path = "Assets/Minions/Animations/Scavenger.controller";
        AssetDatabase.DeleteAsset(path);
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(path);
        var sm = ctrl.layers[0].stateMachine;
        void Add(string state, AnimationClip clip, float speed = 1f)
        {
            var s = sm.AddState(state);
            s.motion = clip;
            s.speed = speed;
        }
        Add("Idle", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "Idle.anim"));
        Add("Run", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "running default.anim"));
        Add("Jump", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "Jump.anim"));
        Add("Fall", AssetDatabase.LoadAssetAtPath<AnimationClip>(PackAnims + "fall.anim"));
        Add("PickUp", pickUp);
        Add("Dizzy", AssetDatabase.LoadAssetAtPath<AnimationClip>(MixamoClipBuilder.OutDir + "/DizzyIdle.anim"));

        var layer = new AnimatorControllerLayer
        {
            name = "Carry",
            defaultWeight = 0f,
            blendingMode = AnimatorLayerBlendingMode.Override,
            stateMachine = new AnimatorStateMachine { name = "Carry", hideFlags = HideFlags.HideInHierarchy },
        };
        AssetDatabase.AddObjectToAsset(layer.stateMachine, ctrl);
        var cs = layer.stateMachine.AddState("CarrySack");
        cs.motion = carry;
        ctrl.AddLayer(layer);
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        const string prefabPath = "Assets/Minions/Prefabs/Scavenger.prefab";
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        root.GetComponent<Animator>().runtimeAnimatorController = ctrl;
        AttachSack(root);
        PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
        PrefabUtility.UnloadPrefabContents(root);
        Debug.Log("[MinionClipAuthor] 拾荒者动画和 Animator 已生成。");
    }
}
