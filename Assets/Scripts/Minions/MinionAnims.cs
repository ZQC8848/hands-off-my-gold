using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 小人的待机和胜利动作有好几个版本（用户 2026-11-12：待机太单调，胜利动作太少）：
/// 状态机里的 Idle、Idle2、Idle3…… 和 Win、Win2、Win3……（MinionAnimVariety 往各个状态机里加）。
/// 这里只负责"在这个状态机有的那些里随机挑一个"。状态机里没有的名字不会被挑到，所以动作可以以后再陆续加。
/// </summary>
public static class MinionAnims
{
    public static readonly string[] IdleStates = { "Idle", "Idle2", "Idle3", "Idle4", "Idle5" };
    public static readonly string[] WinStates = { "Win", "Win2", "Win3", "Win4", "Win5", "Win6" };

    static readonly List<string> s_Tmp = new();

    /// <summary>从 names 里随机挑一个这个状态机有的状态；尽量不挑 avoid（上一次放的）。一个都没有时返回 null。</summary>
    public static string Pick(Animator anim, string[] names, string avoid)
    {
        if (anim == null || anim.runtimeAnimatorController == null)
            return null;
        s_Tmp.Clear();
        foreach (var n in names)
            if (anim.HasState(0, Animator.StringToHash(n)))
                s_Tmp.Add(n);
        if (s_Tmp.Count == 0)
            return null;
        if (s_Tmp.Count > 1 && avoid != null)
            s_Tmp.Remove(avoid);
        return s_Tmp[Random.Range(0, s_Tmp.Count)];
    }
}
