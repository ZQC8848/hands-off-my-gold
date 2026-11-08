using ByteDance.PICO.XR;
using UnityEngine;

/// <summary>
/// 运行时关闭 PICO 的 VR 安全边界（护栏），MR 里玩家可以在整个房间里走动。
/// 主要靠项目设置里的 MR Safeguard（manifest 里的 enable_mr_safeguard = 1，系统改用 MR 安全策略：不显示边界，
/// 只在视线被虚拟物体挡住、又靠近真实障碍物时提醒，依赖 Spatial Mesh）；这里再调一次 SetGuardianSystemDisable 兜底。
/// 应用退到后台或退出时把边界恢复，避免影响系统里的其他应用。
/// </summary>
public class GuardianOff : MonoBehaviour
{
    void Start() => Apply(true);
    void OnApplicationPause(bool paused) => Apply(!paused);
    void OnApplicationQuit() => Apply(false);
    void OnDestroy() => Apply(false);

    static void Apply(bool disable)
    {
        if (Application.isEditor)
            return;
        PXR_Boundary.SetGuardianSystemDisable(disable);
        Debug.Log($"[GuardianOff] SetGuardianSystemDisable({disable})");
    }
}
