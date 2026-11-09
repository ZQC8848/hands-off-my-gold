using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把 Blender 重定向脚本（~/Assets/CallMeMerlin/Mixamo/retarget.py）导出的 JSON 做成小人能直接播放的 Generic 动画。
/// JSON 里是每帧每根骨骼"相对静止姿势的世界旋转增量"和胯部位移（Blender 坐标：角色朝 +Y、Z 向上）。
/// 这里换算到 Unity 坐标（角色朝 +Z、Y 向上），乘到小人预制体的静止姿势上，再换成各骨骼的局部旋转写进曲线。
/// 只写 19 根骨骼的局部旋转和 Hips 的局部位置，和素材包自带的动画结构一致，所以不用改模型的导入设置。
/// </summary>
public static class MixamoClipBuilder
{
    const string RigPrefab = "Assets/Pack_PartyCharacters/Prefabs/PrefabsInAsset/character default.prefab";
    public const string OutDir = "Assets/Minions/Animations";

    [System.Serializable]
    class Data
    {
        public string name;
        public float fps;
        public int frames;
        public string[] bones;
        public float[] rot;   // frames × bones × (w,x,y,z)
        public float[] hips;  // frames × (x,y,z)
    }

    /// <summary>Blender (x,y,z) → Unity (x,z,y)。这是一次镜像，所以四元数的向量部分要取反。</summary>
    static Quaternion ToUnity(float w, float x, float y, float z) => new Quaternion(-x, -z, -y, w);
    static Vector3 ToUnity(float x, float y, float z) => new Vector3(x, z, y);


    /// <summary>
    /// 把骨架根节点（Hips 的父物体 Armature）的静止位置和旋转也写进动画。
    /// 素材包自带的动画会移动 Armature（例如 Idle 把它抬到 y=0.76），我们的动画里 Hips 的位置是按 Armature 在静止位置算的。
    /// 不写的话，Animator 会沿用"默认值"，而小人从对象池里再次启用时，默认值是上一个动画留下的姿势，整个身体就被抬高了。
    /// </summary>
    public static void PinArmature(AnimationClip clip, Transform armature, Transform root, float length)
    {
        string path = AnimationUtility.CalculateTransformPath(armature, root);
        Vector3 p = armature.localPosition;
        Quaternion q = armature.localRotation;
        void Const(string prop, float v) => clip.SetCurve(path, typeof(Transform), prop, AnimationCurve.Constant(0f, Mathf.Max(length, 1f / 30f), v));
        Const("localPosition.x", p.x); Const("localPosition.y", p.y); Const("localPosition.z", p.z);
        Const("localRotation.x", q.x); Const("localRotation.y", q.y); Const("localRotation.z", q.z); Const("localRotation.w", q.w);
    }

    public static AnimationClip Build(string jsonPath, bool loop)
    {
        var d = JsonUtility.FromJson<Data>(File.ReadAllText(jsonPath));
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPrefab);
        var go = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var byName = new Dictionary<string, Transform>();
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (!byName.ContainsKey(t.name))
                    byName[t.name] = t;

            int nb = d.bones.Length;
            var bones = new Transform[nb];
            var rest = new Quaternion[nb];
            for (int b = 0; b < nb; b++)
            {
                bones[b] = byName[d.bones[b]];
                rest[b] = bones[b].rotation;
            }
            var hips = byName["Hips"];
            Vector3 hipsRest = hips.position;
            Vector3 armaturePos = hips.parent.localPosition;
            Quaternion armatureRot = hips.parent.localRotation;

            var curves = new AnimationCurve[nb, 4];
            for (int b = 0; b < nb; b++)
                for (int k = 0; k < 4; k++)
                    curves[b, k] = new AnimationCurve();
            var px = new AnimationCurve();
            var py = new AnimationCurve();
            var pz = new AnimationCurve();

            for (int f = 0; f < d.frames; f++)
            {
                float time = f / d.fps;
                // 骨骼按层级顺序排列（父在前），依次设世界旋转，局部旋转就自然正确
                for (int b = 0; b < nb; b++)
                {
                    int i = (f * nb + b) * 4;
                    bones[b].rotation = ToUnity(d.rot[i], d.rot[i + 1], d.rot[i + 2], d.rot[i + 3]) * rest[b];
                    if (bones[b] == hips)
                    {
                        hips.position = hipsRest + ToUnity(d.hips[f * 3], d.hips[f * 3 + 1], d.hips[f * 3 + 2]);
                        Vector3 lp = hips.localPosition;
                        px.AddKey(time, lp.x);
                        py.AddKey(time, lp.y);
                        pz.AddKey(time, lp.z);
                    }
                    Quaternion q = bones[b].localRotation;
                    curves[b, 0].AddKey(time, q.x);
                    curves[b, 1].AddKey(time, q.y);
                    curves[b, 2].AddKey(time, q.z);
                    curves[b, 3].AddKey(time, q.w);
                }
            }

            var clip = new AnimationClip { name = d.name, frameRate = d.fps };
            string[] props = { "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
            for (int b = 0; b < nb; b++)
            {
                string path = AnimationUtility.CalculateTransformPath(bones[b], go.transform);
                for (int k = 0; k < 4; k++)
                    clip.SetCurve(path, typeof(Transform), props[k], curves[b, k]);
            }
            string hipsPath = AnimationUtility.CalculateTransformPath(hips, go.transform);
            clip.SetCurve(hipsPath, typeof(Transform), "localPosition.x", px);
            clip.SetCurve(hipsPath, typeof(Transform), "localPosition.y", py);
            clip.SetCurve(hipsPath, typeof(Transform), "localPosition.z", pz);
            hips.parent.localPosition = armaturePos;
            hips.parent.localRotation = armatureRot;
            PinArmature(clip, hips.parent, go.transform, (d.frames - 1) / d.fps);
            clip.EnsureQuaternionContinuity();

            var settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, settings);

            Directory.CreateDirectory(OutDir);
            string outPath = $"{OutDir}/{d.name}.anim";
            var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(outPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(clip, existing);
                Object.DestroyImmediate(clip);
                clip = existing;
                EditorUtility.SetDirty(clip);
            }
            else
            {
                AssetDatabase.CreateAsset(clip, outPath);
            }
            AssetDatabase.SaveAssets();
            return clip;
        }
        finally
        {
            Object.DestroyImmediate(go);
        }
    }
}
