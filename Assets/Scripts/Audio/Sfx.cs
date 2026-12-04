using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 全游戏的音效入口（2026-11-24）。音效表见 Docs/audio/SFX-List.md。
///
/// 用法：
///   Sfx.Play("coin_into_wagon", 位置);            // 3D 单发，从那个位置发出
///   Sfx.Play2D("ui_click");                        // 贴在耳边，游戏暂停时也响
///   var loop = Sfx.Loop("magnet_loop", transform); // 循环声，跟着物体走；loop.Volume / loop.Pitch 每帧可改；loop.Stop()
///
/// 文件放在 Assets/Resources/Sfx 下，按名字找：coin_into_wagon_01.wav、_02.wav… 是同一个声音的几个变体，播放时随机挑一个。
/// 没有这个名字的文件时不报错、不出声（只在第一次打一行日志），所以触发点可以先接上、文件后补。
///
/// 同一个声音同时最多几份、两次之间最少隔多久，在 <see cref="s_Defs"/> 里按名字配：金币、受击、墙块这些一帧能触发几十次的，
/// 不限制的话会又吵又糊。
/// 游戏时间停住（暂停菜单、房间检查）时 3D 声音和循环声一起暂停，2D 的界面声照常响。
/// 播放器不随场景销毁：调整房间、重新扫描会重新载入场景，"保存"那一声要能播完。
/// </summary>
public static class Sfx
{
    internal class Def
    {
        public float volume = 1f;
        /// <summary>音高随机范围（±）。</summary>
        public float pitchVar = 0.05f;
        /// <summary>同一个声音两次之间最少隔多久（秒）。</summary>
        public float gap = 0.03f;
        /// <summary>同时最多几份。</summary>
        public int voices = 3;
        /// <summary>多远以内是满音量、多远以外听不见（米）。</summary>
        public float near = 0.6f, far = 12f;
    }

    static Def D(float volume = 1f, float pitchVar = 0.05f, float gap = 0.03f, int voices = 3, float near = 0.6f, float far = 12f) =>
        new Def { volume = volume, pitchVar = pitchVar, gap = gap, voices = voices, near = near, far = far };

    static readonly Def s_Default = new();

    /// <summary>没列在这里的声音用默认值。</summary>
    static readonly Dictionary<string, Def> s_Defs = new()
    {
        // 金币：最常响，变体多，音高再随机一点
        ["coin_into_wagon"] = D(0.8f, 0.06f, 0.04f, 4),
        ["coin_hit_floor"] = D(0.55f, 0.1f, 0.06f, 3),
        ["coin_pickup"] = D(0.8f, 0.06f),
        ["coin_spill"] = D(0.9f, 0.05f, 0.15f, 2),
        ["coin_pour"] = D(0.9f, 0f, 0.5f, 1),
        ["thief_take_coin"] = D(0.9f),
        ["magnet_coin_snap"] = D(0.7f, 0f, 0.035f, 4),
        ["magnet_drop"] = D(0.8f, 0.05f, 0.1f, 1),
        // 火车
        ["train_chuff"] = D(0.35f, 0.04f, 0.12f, 2),
        ["train_wheel_clack"] = D(0.3f, 0.05f, 0.08f, 2),
        ["train_depart"] = D(0.7f, 0f, 1f, 1),
        ["train_brake"] = D(0.6f, 0f, 1f, 1),
        ["train_arrive_finish"] = D(0.8f, 0f, 1f, 1),
        ["track_piece_pop"] = D(0.45f, 0f, 0.07f, 4),
        ["bucket_tip"] = D(0.8f, 0f, 0.5f, 1),
        // 墙
        ["wall_pound"] = D(1f, 0.04f, 0.1f, 3, 1.5f, 16f),
        ["wall_breach"] = D(1f, 0.04f, 0.2f, 3, 1.5f, 16f),
        ["wall_crack"] = D(0.7f, 0.08f, 0.08f, 3),
        ["wall_chunk_break"] = D(0.8f, 0.08f, 0.12f, 2),
        ["brick_seat"] = D(0.6f, 0.08f, 0.06f, 3),
        // 小人
        ["minion_hit"] = D(0.8f, 0.1f, 0.05f, 4),
        ["minion_death"] = D(0.85f, 0.08f, 0.08f, 3),
        ["minion_land_hard"] = D(0.9f, 0.06f, 0.08f, 2),
        ["vox_gloat"] = D(0.75f, 0.08f, 0.4f, 2),
        ["vox_yelp"] = D(0.8f, 0.08f, 0.2f, 2),
        ["brute_slam"] = D(1f, 0f, 0.2f, 1),
        ["explosion"] = D(1f, 0.05f, 0.1f, 2, 1.5f, 16f),
        ["bomb_warning"] = D(0.8f, 0f, 0.5f, 1),
        ["goose_honk"] = D(0.85f, 0.06f, 0.5f, 2, 1f, 14f),
        ["goose_hit"] = D(0.9f, 0.05f, 0.2f, 2),
        // 手和道具
        ["hand_grab"] = D(0.7f),
        ["hand_throw"] = D(0.6f, 0.08f, 0.1f, 2),
        ["hand_punch"] = D(0.9f, 0.08f, 0.08f, 2),
        ["tool_grab"] = D(0.7f),
        ["fire_shoot"] = D(0.7f, 0.06f, 0.05f, 4),
        ["fire_impact"] = D(0.8f, 0.08f, 0.05f, 4),
        ["hammer_hit"] = D(1f, 0.06f, 0.08f, 2),
        ["hammer_slam"] = D(1f, 0.05f, 0.15f, 2),
        ["stone_blast"] = D(0.9f, 0.04f, 0.3f, 1),
        ["bow_draw_click"] = D(0.5f, 0f, 0.02f, 3),
        ["arrow_hit"] = D(0.85f, 0.08f, 0.04f, 3),
        ["chain_zap"] = D(0.8f, 0.1f, 0.02f, 4),
        ["thunder_orb"] = D(0.9f, 0.05f, 0.1f, 2),
        // 夜市的点状环境声：轻
        ["night_cricket"] = D(0.3f, 0.06f, 0.5f, 3, 1.5f, 14f),
        ["night_owl"] = D(0.3f, 0.04f, 3f, 1, 2f, 18f),
        ["night_wind_chime"] = D(0.5f, 0.05f, 2f, 1, 1.5f, 14f),
        ["night_lantern_creak"] = D(0.4f, 0.06f, 2f, 1, 1f, 10f),
        // 界面
        ["ui_click"] = D(0.7f, 0f, 0.02f, 2),
        ["count_tick"] = D(0.35f, 0f, 0.045f, 2),
        ["coin_stolen"] = D(0.7f, 0f, 0.6f, 1),
        ["hint_done"] = D(0.7f, 0f, 0.3f, 1),
        ["level_banner"] = D(0.8f, 0f, 1f, 1),
        ["level_complete"] = D(0.9f, 0f, 1f, 1),
        ["run_complete"] = D(0.9f, 0f, 2f, 1),
        ["enemies_vanish"] = D(0.8f, 0f, 1f, 1),
        // 第二批（P1、P2）
        ["wagon_rattle"] = D(0.8f, 0.05f, 0.2f, 1),
        ["track_piece_remove"] = D(0.4f, 0f, 0.07f, 4),
        ["track_complete"] = D(0.6f, 0f, 1f, 1),
        ["station_pop_in"] = D(0.7f, 0.05f, 0.1f, 3),
        ["station_shrink"] = D(0.5f, 0.05f, 0.1f, 2),
        ["driver_cheer"] = D(0.6f, 0.06f, 1.5f, 1),
        ["driver_gasp"] = D(0.6f, 0.06f, 2f, 1),
        ["driver_sad"] = D(0.6f, 0.06f, 3f, 1),
        ["coin_hit_rim"] = D(0.35f, 0.1f, 0.09f, 2),
        ["coin_throw"] = D(0.4f, 0.08f),
        ["coin_vanish"] = D(0.35f, 0.08f, 0.1f, 2),
        ["coin_hover"] = D(0.25f, 0.05f, 0.12f, 1),
        ["rubble_land"] = D(0.6f, 0.1f, 0.06f, 3),
        ["brick_fly"] = D(0.35f, 0.1f, 0.06f, 3),
        ["minion_leap"] = D(0.4f, 0.1f, 0.06f, 3),
        ["minion_land"] = D(0.4f, 0.1f, 0.06f, 3),
        ["minion_poof"] = D(0.5f, 0.1f, 0.05f, 3),
        ["minion_knockdown"] = D(0.7f, 0.08f, 0.06f, 3),
        ["minion_bounce"] = D(0.7f, 0.08f, 0.08f, 2),
        ["minion_burn"] = D(0.4f, 0.1f, 0.15f, 2),
        ["vox_sneaky"] = D(0.45f, 0.08f, 2.5f, 1),
        ["vox_sad"] = D(0.5f, 0.08f, 1.5f, 1),
        ["vox_cheer"] = D(0.7f, 0.05f, 2f, 1),
        ["vox_brute_grunt"] = D(0.8f, 0.06f, 0.5f, 1),
        ["vox_struggle"] = D(0.6f),
        ["sack_coin_in"] = D(0.6f, 0.08f),
        ["mage_cast"] = D(0.5f, 0.08f, 0.1f, 3),
        ["mage_hit_fire"] = D(0.55f, 0.08f, 0.08f, 2),
        ["mage_hit_wind"] = D(0.55f, 0.08f, 0.08f, 2),
        ["mage_hit_water"] = D(0.55f, 0.08f, 0.08f, 2),
        ["mage_hit_earth"] = D(0.55f, 0.08f, 0.08f, 2),
        ["charger_charge"] = D(0.6f, 0.06f, 1f, 1),
        ["collector_toss"] = D(0.35f, 0.08f),
        ["tool_release"] = D(0.4f),
        ["tool_appear"] = D(0.6f, 0f, 0.2f, 2),
        ["beam_sizzle"] = D(0.45f, 0.1f, 0.1f, 2),
        ["hammer_swing"] = D(0.5f, 0.08f, 0.25f, 1),
        ["hammer_shockwave"] = D(0.7f, 0.04f, 0.15f, 1),
        ["hammer_ready"] = D(0.3f, 0f, 0.3f, 1),
        ["laser_lock"] = D(0.3f, 0f, 0.25f, 1),
        ["laser_ready"] = D(0.5f, 0f, 0.5f, 1),
        ["visor_near_face"] = D(0.4f, 0f, 0.3f, 1),
        ["repair_blocked"] = D(0.4f, 0f, 1.2f, 1),
        ["repair_low_energy"] = D(0.45f, 0f, 0.5f, 1),
        ["repair_done"] = D(0.6f, 0f, 1f, 1),
        ["item_hover"] = D(0.35f, 0.05f, 0.25f, 1),
        ["item_card"] = D(0.25f, 0f, 0.3f, 1),
        ["pay_coin_land"] = D(0.6f, 0.08f, 0.03f, 4),
        ["merchant_happy"] = D(0.7f, 0.05f, 1f, 1),
        ["merchant_sad"] = D(0.7f, 0.05f, 1f, 1),
        ["ally_spawn"] = D(0.6f, 0f, 0.3f, 1),
        ["ui_hover"] = D(0.3f, 0f, 0.04f, 1),
        ["ui_panel_open"] = D(0.5f, 0f, 0.1f, 1),
        ["ui_panel_close"] = D(0.5f, 0f, 0.1f, 1),
        ["ui_confirm_arm"] = D(0.6f, 0f, 0.2f, 1),
        ["ui_error"] = D(0.6f, 0f, 0.5f, 1),
        ["hint_show"] = D(0.4f, 0f, 0.3f, 1),
        ["count_done"] = D(0.5f, 0f, 0.5f, 1),
        ["game_start"] = D(0.7f, 0f, 1f, 1),
        ["final_level"] = D(0.8f, 0f, 1f, 1),
        ["new_best"] = D(0.8f, 0f, 1f, 1),
        ["startup"] = D(0.6f, 0f, 2f, 1),
        ["town_reveal"] = D(0.6f, 0f, 2f, 1),
        ["wagon_empty"] = D(0.7f, 0f, 2f, 1),
        ["edit_tick"] = D(0.3f, 0f, 0.03f, 2),
        ["edit_select"] = D(0.5f, 0f),
        ["edit_snap"] = D(0.6f, 0f, 0.15f, 1),
        ["edit_invalid"] = D(0.5f, 0f, 0.4f, 1),
        // 循环
        ["amb_torch"] = D(0.3f, 0f, 0f, 3, 0.5f, 6f),
        ["amb_portal_hum"] = D(0.3f, 0f, 0f, 1, 0.6f, 6f),
        ["minion_dizzy"] = D(0.3f),
        ["minion_patter"] = D(0.4f),
        ["sprint_loop"] = D(0.4f),
        ["goose_flap"] = D(0.4f, 0f, 0f, 3, 0.6f, 10f),
        ["goose_panic"] = D(0.6f),
        ["wind_charge_loop"] = D(0.45f),
        ["repair_scan_loop"] = D(0.25f),
        ["fuse_loop"] = D(0.5f),
        ["fire_charge_loop"] = D(0.45f),
        ["fire_beam_loop"] = D(0.7f),
        ["bow_charge_loop"] = D(0.45f),
        ["laser_loop"] = D(0.45f),
        ["repair_work_loop"] = D(0.5f),
        ["magnet_loop"] = D(0.4f),
    };

    static Dictionary<string, AudioClip[]> s_Clips;
    static readonly HashSet<string> s_Missing = new();
    static SfxRunner s_Runner;

    /// <summary>每个声音播了多少次（测试用；被间隔或份数限制挡掉的不算）。</summary>
    public static readonly Dictionary<string, int> Counts = new();
    /// <summary>每个声音被请求了多少次，包括被挡掉的和没有文件的（测试用）。</summary>
    public static readonly Dictionary<string, int> Requests = new();
    /// <summary>总音量（0–1）。</summary>
    public static float Master = 1f;

    static Def Of(string name) => s_Defs.TryGetValue(name, out var d) ? d : s_Default;

    internal static SfxRunner Runner
    {
        get
        {
            if (s_Runner == null && Application.isPlaying)
            {
                var go = new GameObject("Sfx");
                Object.DontDestroyOnLoad(go);
                s_Runner = go.AddComponent<SfxRunner>();
            }
            return s_Runner;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_Clips = null;
        s_Runner = null;
        s_Missing.Clear();
        Counts.Clear();
        Requests.Clear();
    }

    /// <summary>开局就把播放器和音频文件准备好，免得第一声卡一下。</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Warm()
    {
        Load();
        _ = Runner;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(UnityEngine.SceneManagement.Scene s, UnityEngine.SceneManagement.LoadSceneMode m)
    {
        if (s_Runner != null)
            s_Runner.Silence();
    }

    static void Load()
    {
        if (s_Clips != null)
            return;
        var lists = new Dictionary<string, List<AudioClip>>();
        foreach (var c in Resources.LoadAll<AudioClip>("Sfx"))
        {
            string n = c.name;
            // 去掉结尾的 _01、_02…
            if (n.Length > 3 && n[n.Length - 3] == '_' && char.IsDigit(n[n.Length - 2]) && char.IsDigit(n[n.Length - 1]))
                n = n.Substring(0, n.Length - 3);
            if (!lists.TryGetValue(n, out var l))
                lists[n] = l = new List<AudioClip>();
            l.Add(c);
        }
        s_Clips = new Dictionary<string, AudioClip[]>();
        foreach (var kv in lists)
            s_Clips[kv.Key] = kv.Value.ToArray();
    }

    /// <summary>
    /// "条件成立时一直响"的循环声，每帧调一次：on 为真时开始或保持（并更新音量、音高），为假时停。
    /// 连续 0.2 秒（游戏时间）没人调就自己停：拿着的道具脱手、物体被关掉、代码走了别的分支，都不会留下一个停不掉的声音。
    /// </summary>
    public static void Hold(ref SfxLoop loop, bool on, string name, Transform follow, float volume = 1f, float pitch = 1f)
        => Hold(ref loop, on, name, follow, volume, pitch, false);

    /// <summary>
    /// 和 <see cref="Hold"/> 一样跟着条件开始和停，但声音只播一遍、不循环（一次蓄力的"越来越强"）：
    /// 播完以后条件还成立也不再响，条件变假再变真才重新播。
    /// </summary>
    public static void HoldOnce(ref SfxLoop loop, bool on, string name, Transform follow, float volume = 1f, float pitch = 1f)
        => Hold(ref loop, on, name, follow, volume, pitch, true);

    static void Hold(ref SfxLoop loop, bool on, string name, Transform follow, float volume, float pitch, bool once)
    {
        if (!on && loop != null)
            loop.finished = false;
        if (on)
        {
            if (loop != null && loop.finished)
                return;
            if (loop == null || (!loop.Playing && !loop.missing))
            {
                loop = Loop(name, follow, volume, pitch, once);
            }
            loop.Volume = volume;
            loop.Pitch = pitch;
            loop.keepAlive = true;
            loop.lastKeep = Time.time;
        }
        else if (loop != null && loop.Playing)
            loop.Stop();
    }

    /// <summary>first 有文件就用它，没有就用 fallback（还没做的音效先借用相近的）。</summary>
    public static string Or(string first, string fallback) => Has(first) ? first : fallback;

    /// <summary>有没有这个声音的文件。</summary>
    public static bool Has(string name)
    {
        Load();
        return s_Clips.ContainsKey(name);
    }

    static AudioClip Pick(string name)
    {
        Load();
        Requests[name] = Requests.TryGetValue(name, out int r) ? r + 1 : 1;
        if (!s_Clips.TryGetValue(name, out var clips))
        {
            if (s_Missing.Add(name))
                Debug.Log($"[Sfx] 没有音效文件：{name}");
            return null;
        }
        return clips[Random.Range(0, clips.Length)];
    }

    /// <summary>在一个位置播一声。volume、pitch 是在这个声音自己的设定上再乘的。</summary>
    public static void Play(string name, Vector3 position, float volume = 1f, float pitch = 1f)
    {
        var run = Runner;
        if (run == null)
            return;
        var def = Of(name);
        var clip = Pick(name);
        if (clip == null || !run.Allow(name, def))
            return;
        run.PlayAt(name, clip, def, position, volume, pitch, false);
    }

    /// <summary>贴在耳边播一声（界面、提示）。游戏暂停时也响。</summary>
    public static void Play2D(string name, float volume = 1f, float pitch = 1f)
    {
        var run = Runner;
        if (run == null)
            return;
        var def = Of(name);
        var clip = Pick(name);
        if (clip == null || !run.Allow(name, def))
            return;
        run.PlayAt(name, clip, def, Vector3.zero, volume, pitch, true);
    }

    /// <summary>
    /// 开始一个循环声，跟着 follow 走（follow 为 null 时是 2D 的）。返回的句柄用来改音量、音高和停止；
    /// follow 被销毁或隐藏时自动停。没有文件时返回一个什么都不做的句柄，调用方不用判空。
    /// </summary>
    public static SfxLoop Loop(string name, Transform follow, float volume = 1f, float pitch = 1f, bool once = false)
    {
        var run = Runner;
        var clip = run != null ? Pick(name) : null;
        var loop = new SfxLoop { Volume = volume, Pitch = pitch, name = name, once = once };
        if (clip == null)
        {
            loop.missing = true;
            return loop;
        }
        Counts[name] = Counts.TryGetValue(name, out int c) ? c + 1 : 1;
        run.StartLoop(loop, clip, Of(name), follow);
        return loop;
    }
}

/// <summary>一个正在响的循环声。</summary>
public class SfxLoop
{
    /// <summary>每帧可改。</summary>
    public float Volume = 1f, Pitch = 1f;
    internal AudioSource source;
    internal Transform follow;
    internal bool hasFollow, stopping;
    internal float baseVolume, fade = 1f, fadeTime = 0.08f;

    public bool Playing => source != null && !stopping;
    internal bool missing, keepAlive, once, finished;
    internal string name;
    internal float lastKeep;

    /// <summary>淡出后停（秒）。停过的句柄可以放着不管，再要响就重新 Sfx.Loop。</summary>
    public void Stop(float fadeSeconds = 0.08f)
    {
        if (source == null)
            return;
        stopping = true;
        fadeTime = Mathf.Max(0.01f, fadeSeconds);
    }
}

/// <summary>音效的声源池。由 <see cref="Sfx"/> 建，不用手动挂。</summary>
public class SfxRunner : MonoBehaviour
{
    const int Voices3D = 28, Voices2D = 8;

    class Voice
    {
        public AudioSource src;
        public string name;
        public float started;
    }

    readonly List<Voice> _3d = new(), _2d = new();
    readonly List<SfxLoop> _loops = new();
    readonly Stack<AudioSource> _loopPool = new();
    readonly Dictionary<string, float> _last = new();
    AudioListener _listener;
    float _listenerCheck;

    void Awake()
    {
        for (int i = 0; i < Voices3D; i++)
            _3d.Add(new Voice { src = Make("v" + i, false) });
        for (int i = 0; i < Voices2D; i++)
            _2d.Add(new Voice { src = Make("ui" + i, true) });
    }

    AudioSource Make(string n, bool ui)
    {
        var go = new GameObject(n);
        go.transform.SetParent(transform, false);
        var s = go.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.dopplerLevel = 0f;
        s.spatialBlend = ui ? 0f : 1f;
        s.rolloffMode = AudioRolloffMode.Linear;
        s.ignoreListenerPause = ui;
        return s;
    }

    /// <summary>间隔和份数限制。</summary>
    internal bool Allow(string name, Sfx.Def def) => AllowImpl(name, def.gap, def.voices);

    bool AllowImpl(string name, float gap, int voices)
    {
        float now = Time.unscaledTime;
        if (_last.TryGetValue(name, out float t) && now - t < gap)
            return false;
        int n = 0;
        foreach (var v in _3d)
            if (v.src.isPlaying && v.name == name)
                n++;
        foreach (var v in _2d)
            if (v.src.isPlaying && v.name == name)
                n++;
        if (n >= voices)
            return false;
        _last[name] = now;
        return true;
    }

    internal void PlayAt(string name, AudioClip clip, Sfx.Def def, Vector3 pos, float volume, float pitch, bool ui)
    {
        var list = ui ? _2d : _3d;
        Voice pick = null;
        foreach (var v in list)
        {
            if (!v.src.isPlaying)
            {
                pick = v;
                break;
            }
            if (pick == null || v.started < pick.started)
                pick = v;   // 都在响：抢最早开始的那个
        }
        var s = pick.src;
        s.Stop();
        s.transform.position = pos;
        s.clip = clip;
        s.loop = false;
        s.volume = Mathf.Clamp01(def.volume * volume * Sfx.Master);
        s.pitch = pitch * (1f + Random.Range(-def.pitchVar, def.pitchVar));
        s.minDistance = def.near;
        s.maxDistance = def.far;
        s.Play();
        pick.name = name;
        pick.started = Time.unscaledTime;
        Sfx.Counts[name] = Sfx.Counts.TryGetValue(name, out int c) ? c + 1 : 1;
    }

    internal void StartLoop(SfxLoop loop, AudioClip clip, Sfx.Def def, Transform follow)
    {
        var s = _loopPool.Count > 0 ? _loopPool.Pop() : Make("loop", false);
        s.gameObject.SetActive(true);
        s.clip = clip;
        s.loop = !loop.once;
        s.spatialBlend = follow != null ? 1f : 0f;
        s.minDistance = def.near;
        s.maxDistance = def.far;
        s.volume = 0f;
        s.pitch = loop.Pitch;
        if (follow != null)
            s.transform.position = follow.position;
        // 随机起点：同一个循环声同时有两份（两只手各一根法杖）时不会叠成一个更响的
        s.time = loop.once ? 0f : Random.value * Mathf.Max(0f, clip.length - 0.05f);
        s.Play();
        loop.source = s;
        loop.follow = follow;
        loop.hasFollow = follow != null;
        loop.baseVolume = def.volume;
        loop.fade = 0f;
        loop.stopping = false;
        _loops.Add(loop);
    }

    void Update()
    {
        // 游戏时间停住时，3D 声音和循环声一起停住；界面声（ignoreListenerPause）照常
        bool frozen = Time.timeScale == 0f;
        if (AudioListener.pause != frozen)
            AudioListener.pause = frozen;
        if (frozen != _frozen)
        {
            // 2026-12-03 真机：调整房间和黑屏时一直有小人的声音在循环，全局暂停没挡住（原因没查到）。
            // 这里不只靠全局暂停：停住的那一下把每个 3D 声源和循环声逐个暂停，并把当时在响的记到日志里。
            _frozen = frozen;
            SetFrozen(frozen);
        }

        if (_listener == null && Time.unscaledTime >= _listenerCheck)
        {
            _listenerCheck = Time.unscaledTime + 0.5f;
            _listener = FindAnyObjectByType<AudioListener>();
            if (_listener == null && Camera.main != null)
                _listener = Camera.main.gameObject.AddComponent<AudioListener>();
        }

        float dt = Time.unscaledDeltaTime;
        for (int i = _loops.Count - 1; i >= 0; i--)
        {
            var l = _loops[i];
            bool gone = l.hasFollow && (l.follow == null || !l.follow.gameObject.activeInHierarchy);
            // 只播一遍的：播完了（不是被暂停）就收掉，并记下"这一次已经播完"
            if (l.once && !l.stopping && !_frozen && l.fade >= 1f && !l.source.isPlaying)
            {
                l.finished = true;
                l.stopping = true;
                l.fade = 0f;
            }
            if ((gone || (l.keepAlive && Time.time - l.lastKeep > 0.2f)) && !l.stopping)
                l.Stop(0.05f);
            l.fade = Mathf.MoveTowards(l.fade, l.stopping ? 0f : 1f, dt / l.fadeTime);
            if (l.stopping && l.fade <= 0f)
            {
                l.source.Stop();
                l.source.clip = null;
                _loopPool.Push(l.source);
                l.source = null;
                _loops.RemoveAt(i);
                continue;
            }
            if (l.hasFollow && l.follow != null)
                l.source.transform.position = l.follow.position;
            l.source.volume = Mathf.Clamp01(l.baseVolume * l.Volume * l.fade * Sfx.Master);
            l.source.pitch = Mathf.Clamp(l.Pitch, 0.1f, 3f);
        }
    }

    bool _frozen;

    void SetFrozen(bool frozen)
    {
        var names = new System.Text.StringBuilder();
        foreach (var v in _3d)
        {
            if (frozen && v.src.isPlaying)
            {
                names.Append(v.name).Append(' ');
                v.src.Pause();
            }
            else if (!frozen)
                v.src.UnPause();
        }
        foreach (var l in _loops)
        {
            if (l.source == null)
                continue;
            if (frozen)
            {
                names.Append(l.name).Append("(loop) ");
                l.source.Pause();
            }
            else
                l.source.UnPause();
        }
        if (frozen)
            Debug.Log($"[Sfx] 游戏时间停住，暂停的声音：{(names.Length > 0 ? names.ToString() : "没有")}");
    }

    /// <summary>
    /// 场景重新载入（重新扫描、调整房间后重建、再来一局）：上一个场景留下的 3D 声音和循环声全部掐掉，
    /// 黑幕期间不该有任何游戏里的声音。界面声不动。
    /// </summary>
    internal void Silence()
    {
        var names = new System.Text.StringBuilder();
        foreach (var v in _3d)
            if (v.src.isPlaying)
            {
                names.Append(v.name).Append(' ');
                v.src.Stop();
            }
        for (int i = _loops.Count - 1; i >= 0; i--)
        {
            var l = _loops[i];
            names.Append(l.name).Append("(loop) ");
            if (l.source != null)
            {
                l.source.Stop();
                l.source.clip = null;
                _loopPool.Push(l.source);
                l.source = null;
            }
            _loops.RemoveAt(i);
        }
        Debug.Log($"[Sfx] 场景载入，掐掉的声音：{(names.Length > 0 ? names.ToString() : "没有")}");
    }

    /// <summary>正在响的循环声有几个（测试用）。</summary>
    public int LoopCount => _loops.Count;
}
