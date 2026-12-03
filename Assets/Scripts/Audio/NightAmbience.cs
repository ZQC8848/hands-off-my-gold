using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 夜市的声音（用户 2026-11-24：点状环境声加音乐垫底，不铺连续的环境底噪）。
/// 音乐：Resources/Music/music_night_market，很轻地循环。
/// 点状声音：蟋蟀、猫头鹰、风铃、灯笼绳，隔几秒在玩家周围随机一个位置响一声。
/// NightMarket 进出时调 <see cref="Set"/>。
/// </summary>
public class NightAmbience : MonoBehaviour
{
    static NightAmbience s_Instance;

    /// <summary>音乐的音量。</summary>
    public static float MusicVolume = 0.35f;
    public static bool On { get; private set; }

    // 名字和相对出现的机会
    static readonly (string name, float weight)[] Spots =
    {
        ("night_cricket", 5f), ("night_wind_chime", 2f), ("night_lantern_creak", 1.5f), ("night_owl", 1f),
    };

    AudioSource _music;
    float _next, _level;

    public static void Set(bool on)
    {
        On = on;
        if (on && s_Instance == null && Application.isPlaying)
        {
            var go = new GameObject("NightAmbience");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<NightAmbience>();
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_Instance = null;
        On = false;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    // 场景重新载入（重新扫描、调整房间）后玩家回到白天
    static void OnSceneLoaded(Scene s, LoadSceneMode m) => On = false;

    void Awake()
    {
        _music = gameObject.AddComponent<AudioSource>();
        _music.clip = Resources.Load<AudioClip>("Music/music_night_market");
        _music.loop = true;
        _music.spatialBlend = 0f;
        _music.playOnAwake = false;
        _music.volume = 0f;
    }

    void Update()
    {
        _level = Mathf.MoveTowards(_level, On ? 1f : 0f, Time.unscaledDeltaTime / (On ? 1.5f : 0.6f));
        if (_music.clip != null)
        {
            if (_level > 0f && !_music.isPlaying)
                _music.Play();
            else if (_level <= 0f && _music.isPlaying)
                _music.Stop();
            _music.volume = _level * MusicVolume * Sfx.Master;
        }
        if (!On || Time.timeScale == 0f)
            return;
        _next -= Time.deltaTime;
        if (_next > 0f)
            return;
        _next = Random.Range(1.2f, 3.5f);
        var cam = Camera.main;
        if (cam == null)
            return;
        float total = 0f;
        foreach (var s in Spots)
            total += s.weight;
        float r = Random.value * total;
        string pick = Spots[0].name;
        foreach (var s in Spots)
        {
            if (r < s.weight)
            {
                pick = s.name;
                break;
            }
            r -= s.weight;
        }
        // 玩家周围 3–6 米的一圈，高度在腰到头顶以上
        float a = Random.value * Mathf.PI * 2f;
        Vector3 p = cam.transform.position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * Random.Range(3f, 6f);
        p.y = cam.transform.position.y + Random.Range(-0.8f, 1.2f);
        Sfx.Play(pick, p);
    }
}
