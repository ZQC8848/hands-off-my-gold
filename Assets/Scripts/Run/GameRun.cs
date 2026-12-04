using UnityEngine;

/// <summary>
/// 一局的总管（设计文档 §12.1，2026-11-23 做；2026-12-03 用户把一局从 5 关加到 8 关，下面注释里的"第 5 关"指最后一关）。
///   第 1–4 关结束 → 传送门、夜市 → 出来后下一关（新铁轨，车上带着剩下的金币）
///   第 5 关结束 → 没有商店，这一局结束，显示结算（<see cref="ResultPanel"/>）：车上剩下的金币就是得分
///   结算画面上点"再来一局" → 从第 1 关重新开始，金币回到开局的数目；买过的雇佣兵和法杖留着
///
/// 金币被偷光不算失败（用户 2026-11-12）：照常开到终点，一局的结果只看第 5 关结束时车上剩多少。
///
/// 这个类管三件事：
///   1. 现在是第几关、是不是最后一关（关数本身记在 <see cref="TrackRebuilder.Level"/>）
///   2. 每关的难度：逐关解锁敌人种类、小偷来得更勤（<see cref="LevelPlan"/>，第一版的数值，没调过）
///   3. 这一局的统计：被偷走多少、打倒多少敌人；历史最高分存在本机
/// 金币跟着车走是 <see cref="TrackStations.NextLevel"/> 做的。
/// </summary>
public class GameRun : MonoBehaviour
{
    public TrackStations stations;
    public TrackRebuilder rebuilder;
    public MinionDirector director;
    [Tooltip("一局几关。")]
    public int totalLevels = 8;
    [Tooltip("三档难度下每关放进来的敌人数量的倍数（用户 2026-12-03：翻倍之后的是困难，翻倍之前的是简单，普通取中间）。小偷、飞毛腿、大块头、炸药手、鹅、拾荒者都按它算：间隔除以它，上限和每群的个数乘以它。")]
    public float easyScale = 1f, normalScale = 1.5f, hardScale = 2f;
    [Tooltip("困难时场上敌人总数的上限（简单是 MinionDirector.maxActive 原来的值，普通在两者中间）。")]
    public int maxActiveCap = 40;

    public enum Difficulty { Easy, Normal, Hard }
    const string DifficultyKey = "run.difficulty";
    static bool s_DifficultyRead;
    static Difficulty s_Difficulty = Difficulty.Normal;

    /// <summary>现在的难度。开场在选择面板上选（RoomEditor），记在本机，下次启动默认是上次选的。</summary>
    public static Difficulty Current
    {
        get
        {
            if (!s_DifficultyRead)
            {
                s_DifficultyRead = true;
                s_Difficulty = (Difficulty)Mathf.Clamp(PlayerPrefs.GetInt(DifficultyKey, (int)Difficulty.Normal), 0, 2);
            }
            return s_Difficulty;
        }
    }

    public static void SetDifficulty(Difficulty d)
    {
        s_DifficultyRead = true;
        s_Difficulty = d;
        PlayerPrefs.SetInt(DifficultyKey, (int)d);
        PlayerPrefs.Save();
        Debug.Log($"[GameRun] 难度：{d}");
        if (Instance != null)
        {
            Instance._appliedLevel = -1;   // 下一帧按新的难度重新设这一关
            Instance.Best = PlayerPrefs.GetInt(BestKey, 0);
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_DifficultyRead = false;

    public float SpawnScale => Current == Difficulty.Easy ? easyScale : Current == Difficulty.Hard ? hardScale : normalScale;
    [Tooltip("测试用：列车行驶快进的倍数（用户 2026-11-23 要 10 倍，方便测五关流程）。提交前改回 1。停站倒金币的时间不变。")]
    public float testSpeed = 1f;

    [System.Serializable]
    public struct LevelPlan
    {
        [Tooltip("这一关有没有飞毛腿、大块头、炸药手、笨鹅。普通小偷和拾荒者每一关都有。")]
        public bool sprinters, brutes, bombers, geese;
        [Tooltip("小偷的间隔乘以这个数（越小来得越勤），同时在场的小偷上限加这么多。")]
        public float thiefIntervalScale;
        public int extraThieves;
    }

    [Tooltip("每一关的难度（第 1 关在最前面）。关数比这里多时，多出来的关用最后一项。")]
    public LevelPlan[] plans =
    {
        new LevelPlan { thiefIntervalScale = 1f },
        new LevelPlan { sprinters = true, geese = true, thiefIntervalScale = 0.9f },   // 笨鹅从第 2 关起（用户 2026-12-03；原来第 5 关）
        new LevelPlan { sprinters = true, brutes = true, geese = true, thiefIntervalScale = 0.8f, extraThieves = 1 },
        new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 0.7f, extraThieves = 1 },
        new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 0.6f, extraThieves = 2 },
        new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 0.55f, extraThieves = 2 },
        new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 0.5f, extraThieves = 3 },
        new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 0.45f, extraThieves = 3 },
    };

    public static GameRun Instance { get; private set; }

    /// <summary>现在是第几关（1 起）。</summary>
    public int Level => rebuilder != null ? Mathf.Clamp(rebuilder.Level, 1, totalLevels) : 1;
    public bool IsFinalLevel => rebuilder != null && rebuilder.Level >= totalLevels;
    /// <summary>这一局结束了（第 5 关打完，结算画面开着）。</summary>
    public bool Over { get; private set; }
    /// <summary>结束时车上的金币数（得分）。</summary>
    public int Score { get; private set; }
    /// <summary>这一局之前的历史最高分，和这一局是不是破了纪录。</summary>
    public int Best { get; private set; }
    public bool NewBest { get; private set; }
    /// <summary>
    /// 这一局里被偷走的金币、打倒的敌人。MinionDirector 的这两个数每关清零，这里每帧把涨出来的部分加进总数
    /// （到终点之后等敌人离场的那一段打倒的也算）。
    /// </summary>
    public int Stolen => _stolen;
    public int Beaten => _beaten;
    /// <summary>打了几局（测试用）。</summary>
    public int Runs { get; private set; } = 1;

    /// <summary>一局结束时。</summary>
    public event System.Action Ended;
    /// <summary>新的一局开始时。</summary>
    public event System.Action Started;

    // 最高分按难度分开记；简单沿用原来的键（以前的记录都是在翻倍之前打的）
    static string BestKey => Current == Difficulty.Easy ? "run.best" : "run.best." + Current.ToString().ToLowerInvariant();
    int _stolen, _beaten, _lastStolen, _lastBeaten, _appliedLevel = -1, _appliedVersion = -1;
    float _baseThiefInterval, _baseBomberDelay, _baseBomberInterval, _baseGooseInterval;
    int _baseMaxThieves, _basePack, _baseGeese, _baseScavengers, _baseActive;
    bool _baseRead;

    void Awake()
    {
        Instance = this;
        if (stations == null) stations = FindFirstObjectByType<TrackStations>();
        if (rebuilder == null) rebuilder = FindFirstObjectByType<TrackRebuilder>();
        if (director == null) director = FindFirstObjectByType<MinionDirector>();
        Best = PlayerPrefs.GetInt(BestKey, 0);
        TrackRunner.TestSpeed = Mathf.Max(1f, testSpeed);
    }

    void OnDisable()
    {
        if (Instance == this)
            Instance = null;
        TrackRunner.TestSpeed = 1f;
    }

    void Update()
    {
        // 每关开始（车站重新摆好）时按关数设难度。重新开始这一关也会走到这里，数值不变
        if (stations == null || director == null)
            return;
        if (!Over)
        {
            if (director.Stolen > _lastStolen) _stolen += director.Stolen - _lastStolen;
            if (director.Killed > _lastBeaten) _beaten += director.Killed - _lastBeaten;
        }
        _lastStolen = director.Stolen;
        _lastBeaten = director.Killed;
        if (stations.BuildVersion != _appliedVersion || Level != _appliedLevel)
        {
            _appliedVersion = stations.BuildVersion;
            _appliedLevel = Level;
            Apply(Level);
        }
    }

    public LevelPlan PlanFor(int level)
    {
        if (plans == null || plans.Length == 0)
            return new LevelPlan { sprinters = true, brutes = true, bombers = true, geese = true, thiefIntervalScale = 1f };
        return plans[Mathf.Clamp(level - 1, 0, plans.Length - 1)];
    }

    void Apply(int level)
    {
        if (!_baseRead)
        {
            _baseRead = true;
            _baseThiefInterval = director.thiefInterval;
            _baseMaxThieves = director.maxThieves;
            _basePack = director.sprinterPackSize;
            _baseBomberDelay = director.bomberDelay;
            _baseBomberInterval = director.bomberInterval;
            _baseGooseInterval = director.gooseInterval;
            _baseGeese = director.maxGeese;
            _baseScavengers = director.maxScavengers;
            _baseActive = director.maxActive;
        }
        float k = Mathf.Max(0.1f, SpawnScale);
        var p = PlanFor(level);
        director.allowSprinter = p.sprinters;
        director.allowBrute = p.brutes;
        director.allowBomber = p.bombers;
        director.allowGoose = p.geese;
        director.thiefInterval = _baseThiefInterval * (p.thiefIntervalScale > 0f ? p.thiefIntervalScale : 1f) / k;
        director.maxThieves = Mathf.RoundToInt((_baseMaxThieves + Mathf.Max(0, p.extraThieves)) * k);
        director.sprinterPackSize = Mathf.Max(1, Mathf.RoundToInt(_basePack * k));
        director.brutesPerStation = Mathf.Max(1, Mathf.RoundToInt(k));
        director.bomberDelay = _baseBomberDelay / k;
        director.bomberInterval = _baseBomberInterval / k;
        director.gooseInterval = _baseGooseInterval / k;
        director.maxGeese = Mathf.Max(1, Mathf.RoundToInt(_baseGeese * k));
        director.maxScavengers = Mathf.Max(1, Mathf.RoundToInt(_baseScavengers * k));
        director.maxActive = Mathf.RoundToInt(Mathf.Lerp(_baseActive, Mathf.Max(_baseActive, maxActiveCap),
            Mathf.InverseLerp(easyScale, Mathf.Max(easyScale + 0.01f, hardScale), k)));
        Debug.Log($"[GameRun] 第 {level}/{totalLevels} 关：飞毛腿 {p.sprinters}，大块头 {p.brutes}，炸药手 {p.bombers}，笨鹅 {p.geese}，" +
                  $"小偷每 {director.thiefInterval:F1} 秒一个、最多 {director.maxThieves} 个，飞毛腿一群 {director.sprinterPackSize} 个，大块头每站 {director.brutesPerStation} 个，鹅最多 {director.maxGeese} 只，场上总数上限 {director.maxActive}（难度 {Current}，数量倍数 {k:F1}）；车上 {stations.Loaded} 枚金币");
    }

    /// <summary>最后一关结束：这一局结束，记下得分。由 ShopPortal 在敌人走完、雇佣兵欢呼时调用。</summary>
    public void EndRun()
    {
        if (Over)
            return;
        Over = true;
        Sfx.Play2D("run_complete");
        Score = stations != null ? stations.Loaded : 0;
        int old = PlayerPrefs.GetInt(BestKey, 0);
        Best = old;
        NewBest = Score > old;
        if (NewBest)
        {
            PlayerPrefs.SetInt(BestKey, Score);
            PlayerPrefs.Save();
        }
        Debug.Log($"[GameRun] 这一局结束：得分 {Score}（之前最高 {old}{(NewBest ? "，新纪录" : "")}），被偷走 {RunStolen}，打倒 {RunBeaten}");
        Ended?.Invoke();
    }

    /// <summary>结算用的数字：只在一局结束后读（这时每一关的数都已经加进总数了）。</summary>
    public int RunStolen => _stolen;
    public int RunBeaten => _beaten;

    /// <summary>再来一局：从第 1 关开始，金币回到开局的数目。买过的雇佣兵和法杖留着。</summary>
    public void NewRun()
    {
        if (!Over)
            return;
        Over = false;
        NewBest = false;
        Best = PlayerPrefs.GetInt(BestKey, 0);
        _stolen = _beaten = 0;
        Runs++;
        if (stations != null)
        {
            stations.NewRunNext();
            stations.holdRestart = false;
        }
        Debug.Log($"[GameRun] 第 {Runs} 局开始");
        Started?.Invoke();
        if (rebuilder != null)
        {
            rebuilder.ResetLevels();
            rebuilder.StartNextLevel();
        }
        else if (stations != null)
            stations.NextLevel();
    }
}
