using System.Threading.Tasks;
using UnityEngine;

/// <summary>
/// 关和关之间换铁轨（用户 2026-11-12）：
///   火车到终点 → 旧铁轨从起点开始一节一节拆掉，只留终点附近、火车停着的那一小节（装金币站跟着拆）；
///                 同时在后台线程里规划下一关的路线：从火车现在的位置出发，每关一条新路线。
///   玩家从夜市出来（或者没进去）→ 换上新铁轨，从火车脚下开始一节一节长出来，长完摆站、发车。
///
/// 为什么在后台线程规划：规划一条路线在 Swan 上要 515 ms，放在主线程会把画面卡住半秒（一帧只有 11 ms）。
/// 到终点时下一关的起点就定了，玩家逛夜市至少十几秒，后台算绰绰有余。不在开场一次算完五关：开场会多等两三秒，
/// 中途退出就白算了。换上新铁轨时主线程还要做两件事：生成模型（切成一节一节）和重建小人的寻路图（约 31 ms）。
///
/// 规划失败时的退路：先不固定起点再规划一次（火车会挪到新的起点）；还不行就沿用旧路线。
/// </summary>
public class TrackRebuilder : MonoBehaviour
{
    public RoomTrackGenerator track;
    public TrackRunner runner;
    public TrackStations stations;
    public MinionDirector director;
    [Tooltip("拆轨：从第一节到最后一节开始拆的时间（秒）。")]
    public float dismantleSeconds = 2.4f;
    [Tooltip("长轨：从第一节到最后一节开始长的时间（秒）。")]
    public float growSeconds = 2.4f;
    [Tooltip("火车后面多留这么长的铁轨（米）。")]
    public float keepBehind = 0.2f;

    /// <summary>旧铁轨从这里往后的部分留着（弧长）。没拆过是 0。</summary>
    public float KeptFromS { get; private set; }
    /// <summary>旧铁轨已经拆了（只剩终点那一小节）。</summary>
    public bool Dismantled { get; private set; }
    /// <summary>正在换铁轨（等规划、长轨）。</summary>
    public bool Building { get; private set; }
    public int Level { get; private set; } = 1;

    Task<TrackPlanner.Result> _next;
    TrackGrowPlanner.StartPose _start;
    bool _waiting, _retried;
    readonly System.Collections.Generic.List<Vector3> _stubPoints = new();
    readonly System.Collections.Generic.List<float> _stubHeights = new();
    float _stubLength;

    /// <summary>把留着的那一小节旧铁轨接在新路线前面（新路线是从它的末端出发规划的）。</summary>
    void PrependStub(TrackPlanner.Result plan)
    {
        if (_stubLength <= 0f || _stubPoints.Count == 0)
            return;
        var points = new System.Collections.Generic.List<Vector3>(_stubPoints);
        points.AddRange(plan.path.Points);
        var heights = new System.Collections.Generic.List<float>(_stubHeights);
        heights.AddRange(plan.heights);
        plan.path = new TrackPath(points);
        plan.heights = heights;
        // 按弧长记的东西都往后挪
        for (int i = 0; i < plan.slots.Count; i++) { var x = plan.slots[i]; x.s += _stubLength; plan.slots[i] = x; }
        for (int i = 0; i < plan.crossings.Count; i++) plan.crossings[i] += _stubLength;
        for (int i = 0; i < plan.bridges.Count; i++) { var x = plan.bridges[i]; x.startS += _stubLength; x.endS += _stubLength; plan.bridges[i] = x; }
    }

    /// <summary>火车到终点了：拆旧铁轨，同时开始规划下一关。done 在拆完时调用。</summary>
    public void FinishLevel(System.Action done)
    {
        if (track == null || runner == null || track.LastPlan?.path == null)
        {
            done?.Invoke();
            return;
        }
        // 火车现在占着的那一段：车头在 Position，整列车长约等于发车时车头的位置（MinLead）
        float tail = Mathf.Max(0f, runner.Position - runner.MinLead);
        KeptFromS = Mathf.Max(0f, tail - keepBehind);
        // 下一关的铁轨 = 火车现在压着的这一小节旧铁轨（原样留着）+ 从车头那里接着规划出来的新路线。
        // 这样火车在新铁轨上的发车位置和它现在停的地方完全重合，换铁轨时火车不会跳。
        // 火车压着的这一段不在地面上（在桌面上、在坡上）时接不上（规划从地面出发），只能从车尾的位置重新规划，火车会挪一下。
        var old = track.LastPlan;
        float lead = Mathf.Min(runner.Position, track.Length);
        _stubPoints.Clear();
        _stubHeights.Clear();
        _stubLength = 0f;
        bool flat = true;
        int i0 = old.path.IndexAt(tail), i1 = old.path.IndexAt(lead);
        for (int i = i0; i <= i1 && flat; i++)
            flat = i >= old.heights.Count || old.heights[i] <= 0.02f;
        float from = tail;
        if (flat && lead - tail > 0.3f)
        {
            _stubPoints.Add(old.path.PositionAt(tail));
            _stubHeights.Add(0f);
            for (int i = i0 + 1; i <= i1; i++)
                if (old.path.CumulativeAt(i) > tail + 0.005f && old.path.CumulativeAt(i) < lead - 0.005f)
                {
                    _stubPoints.Add(old.path.Points[i]);
                    _stubHeights.Add(0f);
                }
            _stubLength = lead - tail;
            from = lead;
        }
        var pose = track.PoseAt(from);
        Vector3 f = pose.forward;
        _start = new TrackGrowPlanner.StartPose { position = RoomLayout.XZ(pose.position), heading = Mathf.Atan2(f.z, f.x) };
        _retried = false;
        _next = track.PlanNextAsync(_start, null, NewSeed());
        Dismantled = true;
        if (stations != null)
            stations.RemoveStations();
        Debug.Log($"[TrackRebuilder] 第 {Level} 关结束：拆铁轨，留 s ≥ {KeptFromS:F1}（全长 {track.Length:F1}），后台开始规划下一关");
        track.Dismantle(KeptFromS, dismantleSeconds, done);
    }

    /// <summary>新的一局：下一次 StartNextLevel 之后是第 1 关。</summary>
    public void ResetLevels() => Level = 0;

    int NewSeed() => unchecked((int)(System.DateTime.UtcNow.Ticks / System.TimeSpan.TicksPerMillisecond) + Level * 7919) & 0x7FFFFFFF;

    /// <summary>开始下一关：等规划好，换上新铁轨，长出来，摆站、发车。</summary>
    public void StartNextLevel()
    {
        if (Building)
            return;
        if (_next == null)
        {
            // 没拆过（没有铁轨可换）：沿用现在的铁轨开下一关
            Level = Mathf.Max(1, Level + 1);
            if (stations != null) stations.NextLevel();
            return;
        }
        Building = true;
        _waiting = true;
        // 换铁轨期间不放新的敌人
        if (director != null)
            director.ShopPaused = true;
    }

    void Update()
    {
        // 拆轨、长轨时每开始动一节，两只手柄轻轻震一下
        if (track != null && track.SectionsStartedThisFrame > 0)
        {
            ControllerHand.Get(true).Haptic(0.12f, 0.015f);
            ControllerHand.Get(false).Haptic(0.12f, 0.015f);
        }
        if (!_waiting || _next == null || !_next.IsCompleted)
            return;
        TrackPlanner.Result plan = null;
        if (_next.Status == TaskStatus.RanToCompletion)
            plan = _next.Result;
        else
            Debug.LogWarning("[TrackRebuilder] 后台规划出错：" + (_next.Exception != null ? _next.Exception.GetBaseException().Message : _next.Status.ToString()));
        if ((plan == null || plan.path == null) && !_retried)
        {
            // 从火车这里出发规划不出来：不固定起点再来一次（起点尽量靠近火车）
            _retried = true;
            _stubLength = 0f;   // 不固定起点：留着的那一小节接不上了
            Debug.LogWarning("[TrackRebuilder] 从火车的位置规划不出下一关的路线，改成不固定起点再规划一次");
            _next = track.PlanNextAsync(null, _start.position, NewSeed());
            return;
        }
        _waiting = false;
        _next = null;
        float t0 = Time.realtimeSinceStartup;
        bool fresh = plan != null && plan.path != null;
        if (fresh)
        {
            PrependStub(plan);
            track.ApplyPlan(plan);
        }
        else
            Debug.LogWarning("[TrackRebuilder] 下一关的路线规划不出来，沿用旧路线");
        Level++;
        Dismantled = false;
        KeptFromS = 0f;
        // 火车放到新铁轨的起点，先不动；旧的终点门架收掉
        runner.enabled = false;
        runner.Restart(runner.MinLead);
        float shown = runner.MinLead + 0.5f;
        foreach (Transform child in track.transform)
            if (child.name == "FinishGate" && child.GetComponent<ShrinkAway>() == null)
                child.gameObject.AddComponent<ShrinkAway>();
        Debug.Log($"[TrackRebuilder] 第 {Level} 关：{(fresh ? "换上新铁轨" : "沿用旧铁轨")}，全长 {track.Length:F1} m，{track.SectionCount} 节，" +
                  $"生成模型用时 {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms" + (fresh && plan.log.Count > 0 ? "；" + plan.log[^1] : ""));
        // 站现在就摆（先藏着），铁轨长到哪儿、那儿的金币站和终点门架就跟着弹出来；火车等铁轨长完再开
        if (stations != null)
            stations.NextLevel(shown, growSeconds);
        runner.enabled = false;
        track.GrowIn(shown, growSeconds, () =>
        {
            Building = false;
            runner.enabled = true;
            if (director != null)
                director.ShopPaused = false;
        });
    }
}
