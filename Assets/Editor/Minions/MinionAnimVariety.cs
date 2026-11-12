using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 给小人的状态机加上几个版本的待机和胜利动作（用户 2026-11-12：待机太单调，胜利动作太少）。
/// 运行时 Minion / TrainDriver 在状态机有的那些里随机挑（见 MinionAnims）。
///
/// 动作从哪来：
///   Win —— 素材包自带的胜利动作（司机的状态机里本来就有，这里给其他小人也加上）；
///   Idle2…、Win2… —— Assets/Minions/Animations/ 下面叫这些名字的 .anim。
///     它们是 Mixamo 的动作重定向来的：FBX 放在 ~/Assets/CallMeMerlin/Mixamo/raw/，
///     用 retarget.py（Blender）导出 JSON 到 retargeted/，再用 <see cref="BuildFromMixamo"/> 做成 .anim。
/// 别的搭建脚本（MinionSetup、AllySetup）重新生成状态机之后要再跑一次这个。
/// </summary>
public static class MinionAnimVariety
{
    const string Dir = "Assets/Minions/Animations";
    const string Retargeted = "/Users/qinchuanzhang/Assets/CallMeMerlin/Mixamo/retargeted";

    [MenuItem("CallMeMerlin/Add Idle And Win Variants")]
    public static string Apply()
    {
        // 素材包自带的 Win：从司机的状态机里拿
        AnimationClip packWin = null;
        var driver = AssetDatabase.LoadAssetAtPath<AnimatorController>(Dir + "/Driver.controller");
        if (driver != null)
            foreach (var st in driver.layers[0].stateMachine.states)
                if (st.state.name == "Win")
                    packWin = st.state.motion as AnimationClip;
        var clips = new Dictionary<string, AnimationClip>();
        if (packWin != null)
            clips["Win"] = packWin;
        foreach (var name in MinionAnims.IdleStates.Concat(MinionAnims.WinStates))
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{Dir}/{name}.anim");
            if (clip != null)
                clips[name] = clip;
        }
        var log = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:AnimatorController", new[] { Dir }))
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(AssetDatabase.GUIDToAssetPath(guid));
            var sm = controller.layers[0].stateMachine;
            int added = 0;
            foreach (var kv in clips)
            {
                var existing = sm.states.FirstOrDefault(s => s.state.name == kv.Key).state;
                if (existing == null)
                {
                    existing = sm.AddState(kv.Key);
                    added++;
                }
                else if (kv.Key == "Idle" || (kv.Key == "Win" && existing.motion != null))
                    continue;   // 原来就有的不动
                existing.motion = kv.Value;
            }
            EditorUtility.SetDirty(controller);
            log.Add($"{controller.name}+{added}");
        }
        AssetDatabase.SaveAssets();
        return $"动作 {string.Join(", ", clips.Keys)}；状态机 {string.Join(" ", log)}";
    }

    /// <summary>
    /// 把 retargeted/ 里的 JSON 做成 .anim。names 是"JSON 文件名（不带扩展名）=动画名"，例如 "HappyIdle=Idle2"。
    /// 待机是循环的，胜利动作也循环（欢呼期间一直放）。
    /// </summary>
    public static string BuildFromMixamo(params string[] names)
    {
        var done = new List<string>();
        foreach (var pair in names)
        {
            var parts = pair.Split('=');
            string json = $"{Retargeted}/{parts[0]}.json";
            if (!File.Exists(json))
            {
                done.Add(parts[0] + "(没有 JSON)");
                continue;
            }
            var clip = MixamoClipBuilder.Build(json, true);
            if (clip == null)
            {
                done.Add(parts[0] + "(失败)");
                continue;
            }
            // MixamoClipBuilder 按 JSON 里的名字存了一个 .anim：改名成我们要的名字（已经有同名的就覆盖它的内容）
            string built = AssetDatabase.GetAssetPath(clip), path = $"{Dir}/{parts[1]}.anim";
            if (built != path)
            {
                var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                if (old != null)
                {
                    EditorUtility.CopySerialized(clip, old);
                    old.name = parts[1];
                    AssetDatabase.DeleteAsset(built);
                }
                else
                    AssetDatabase.MoveAsset(built, path);
            }
            done.Add(parts[1]);
        }
        AssetDatabase.SaveAssets();
        return string.Join(", ", done);
    }
}
