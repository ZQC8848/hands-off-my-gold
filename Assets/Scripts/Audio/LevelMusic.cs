using UnityEngine;

/// <summary>
/// 关卡里的背景音乐（用户 2026-12-03）：火车在跑的时候很轻地循环 Resources/Music/music_level
/// （Gone Fishin'，Memoraphile @ You're Perfect Studio，CC0，出处见 Docs/audio/SFX-List.md §21）。
/// 到终点、拆铁轨、传送门、夜市（夜市有自己的音乐，见 <see cref="NightAmbience"/>）、结算、开场等玩家看火车时不响。
/// 暂停菜单和调整房间打开时不停，只压低（全停听起来像卡住）。
/// 自己建、跨场景重载存活，不用挂到场景里。
/// </summary>
public class LevelMusic : MonoBehaviour
{
    /// <summary>
    /// 音量。文件已经压到和夜市那段一样响（约 -26 LUFS），这里比夜市的 0.35 再低一点：
    /// 用户 2026-12-03 要求背景音乐不要太大，不能盖住小偷上车、破墙这些提示声。
    /// </summary>
    public static float Volume = 0.7f;   // 0.28 在真机上被音效盖住，完全听不到（2026-12-03 实测）
    /// <summary>游戏时间停住（暂停、调整房间）时再乘的系数。</summary>
    public static float PausedScale = 0.45f;
    public const float FadeIn = 1.5f, FadeOut = 1.0f;

    /// <summary>现在的响度（0–1，测试用）。</summary>
    public static float Level { get; private set; }

    AudioSource _music;
    float _duck = 1f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        Level = 0f;
        var go = new GameObject("LevelMusic");
        DontDestroyOnLoad(go);
        go.AddComponent<LevelMusic>();
    }

    void Awake()
    {
        _music = gameObject.AddComponent<AudioSource>();
        _music.clip = Resources.Load<AudioClip>("Music/music_level");
        _music.loop = true;
        _music.spatialBlend = 0f;
        _music.playOnAwake = false;
        _music.ignoreListenerPause = true;
        _music.volume = 0f;
    }

    /// <summary>这一关正在进行（和暂停菜单里"重新开始这一关"能点的条件相同）。</summary>
    static bool Wanted
    {
        get
        {
            var ui = GameUi.Instance;
            return ui != null && ui.Pause != null && ui.Pause.CanRestart && !StartupCurtain.Holding && !NightAmbience.On;
        }
    }

    void Update()
    {
        if (_music.clip == null)
            return;
        float dt = Time.unscaledDeltaTime;
        bool on = Wanted;
        Level = Mathf.MoveTowards(Level, on ? 1f : 0f, dt / (on ? FadeIn : FadeOut));
        _duck = Mathf.MoveTowards(_duck, Time.timeScale == 0f ? PausedScale : 1f, dt / 0.3f);
        if (Level > 0f && !_music.isPlaying)
            _music.Play();
        else if (Level <= 0f && _music.isPlaying)
            _music.Stop();
        _music.volume = Level * _duck * Volume * Sfx.Master;
    }
}
