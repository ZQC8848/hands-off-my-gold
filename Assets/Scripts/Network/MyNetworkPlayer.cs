using System.Collections.Generic;
using Fusion;
using UnityEngine;

/// <summary>联机玩家。血量、格挡、受伤这一套（原来的对战玩法）已经移除（用户 2026-11-12）：金币矿车里玩家没有血条。</summary>
public class MyNetworkPlayer : NetworkBehaviour
{
    [SerializeField] private List<Animator> animator;

    // ── 生命周期 ──────────────────────────────────────────────────────

    public override void Spawned()
    {
        base.Spawned();

        if (animator == null || animator.Count == 0) return;

        bool isLocalPlayer  = Object != null && Object.HasInputAuthority;
        bool enableAnimators = !isLocalPlayer;

        foreach (var animatorItem in animator)
        {
            if (animatorItem == null) continue;
            animatorItem.enabled = enableAnimators;
        }
    }
}
