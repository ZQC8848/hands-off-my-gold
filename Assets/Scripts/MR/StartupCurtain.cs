using System.Collections;
using Fusion.XR.Shared.Locomotion;
using UnityEngine;

/// <summary>
/// 开场的黑幕：从第一帧起画面就是黑的，等房间搭好、铁轨和车站布置完、法术特效预热做完，再淡入。
///
/// 以前的顺序是：场景先露出来几秒（墙、铁轨陆续冒出来）→ 联机角色生成后法术特效预热把画面遮黑 → 再淡入。
/// 玩家看到的是"出现一下、黑屏、再出现"（用户 2026-11-12）。现在黑幕从头挡到尾。
///
/// 挂在相机的 Fader（Fusion XR 自带的遮罩）旁边。Fader 的 startFadeLevel 要设成 1，这样它自己 Start 时就是全黑；
/// 这里在 Awake 再设一次，并且在等的过程中每帧保持，别的脚本中途动了它也会被盖回去。
/// </summary>
public class StartupCurtain : MonoBehaviour
{
    public Fader fader;
    [Tooltip("都准备好之后再多等这么久（秒），让最后几帧的卡顿过去。")]
    public float settleSeconds = 0.4f;
    public float fadeInSeconds = 0.6f;
    [Tooltip("最多等这么久（秒）。到时间还没准备好（比如房间没扫描、联机角色没生成）也拉开，不让玩家一直对着黑屏。")]
    public float timeout = 20f;

    /// <summary>黑幕还挡着（别的脚本这时候不要自己淡入）。</summary>
    public static bool Holding { get; private set; }

    bool _roomChecked;

    void Awake()
    {
        if (fader == null)
            fader = GetComponent<Fader>();
        if (fader == null)
            fader = FindFirstObjectByType<Fader>();
        Holding = fader != null;
        RoomTrackSpawner.RoomChecked += OnRoomChecked;
    }

    void OnDestroy()
    {
        RoomTrackSpawner.RoomChecked -= OnRoomChecked;
        Holding = false;
    }

    void OnRoomChecked(RoomFit fit) => _roomChecked = true;

    IEnumerator Start()
    {
        if (fader == null)
            yield break;
        fader.SetFade(1f);
        // 计时按帧累加，一帧最多算 0.1 秒：加载时一帧可能卡好几秒，不能让这种卡顿把等待时间一下子耗光
        float t0 = Time.realtimeSinceStartup, waited = 0f, readyFor = 0f;
        string why = "都准备好了";
        while (true)
        {
            fader.SetFade(1f);
            float step = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            waited += step;
            // 铁轨规划完（成功或者房间被拒绝都算）、车站布置过、特效预热做完
            var stations = FindFirstObjectByType<TrackStations>();
            bool trackDone = _roomChecked && (stations == null || stations.BuildVersion > 0 || stations.track == null || stations.track.Length <= 0f
                                              || RoomTrackSpawner.WaitingForLook);   // 铁轨规划好了，在等玩家看向火车：也算准备好了
            bool ready = trackDone && SpellVfxWarmup.Finished;
            readyFor = ready ? readyFor + step : 0f;
            if (readyFor >= settleSeconds)
                break;
            if (waited > timeout)
            {
                why = $"等了 {timeout:F0} 秒还没准备好（铁轨 {trackDone}，特效预热 {SpellVfxWarmup.Finished}）";
                break;
            }
            yield return null;
        }
        Debug.Log($"[StartupCurtain] {why}，黑幕挡了 {Time.realtimeSinceStartup - t0:F1} 秒，开始淡入");
        Holding = false;
        Sfx.Play2D("startup");
        yield return fader.Fade(fadeInSeconds, 1f, 0f);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Holding = false;
}
