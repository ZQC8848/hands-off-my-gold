using UnityEngine;

/// <summary>
/// MR 场景里：等 <see cref="RoomWalls"/> 读到房间（真机是实时数据，编辑器是快照）后，按房间生成铁轨，
/// 把火车放到起点并开始行驶。起点放在离玩家（主相机）近的那头。
/// 铁轨挂到房间根节点下，和墙、家具用同一个坐标系。生成之前火车是隐藏的。
/// </summary>
public class RoomTrackSpawner : MonoBehaviour
{
    public RoomWalls roomWalls;
    public RoomTrackGenerator track;
    public TrackRunner runner;
    [Tooltip("火车头和车厢，铁轨生成好之前隐藏。")]
    public GameObject[] cars;
    [Tooltip("轨道短于这个长度（米）就不发车（房间太小或数据不完整）。")]
    public float minLength = 2f;
    [Tooltip("每次打开游戏用当前时间做种子重新规划一条路线。关掉就用轨道生成器上设的固定种子（调试、复现问题时用）。")]
    public bool randomRouteEachLaunch = true;

    [Header("开场")]
    [Tooltip("开场先只有火车和它脚下的一小节铁轨。玩家看向火车之后铁轨才长出来、火车才发车，这一关才算开始（小人、撞墙的计时都从这时算）（用户 2026-11-12）。关掉就一加载好直接发车。")]
    public bool waitForLook = true;
    [Tooltip("看向火车的判定（用户 2026-11-12：不要太严，火车基本在视野里就算）：视线和火车方向的夹角不超过这么多度，火车在这么多米以内，连续这么久（秒）。")]
    public float lookAngle = 50f;
    public float lookDistance = 15f, lookSeconds = 0.1f;
    [Tooltip("加载完之后至少过这么久才开始判定（秒）：开场的黑幕还没拉开时不算。")]
    public float lookDelay = 2.5f;
    [Tooltip("铁轨长出来用多久（秒）。")]
    public float growSeconds = 2.4f;

    /// <summary>铁轨规划好了，火车摆好了，在等玩家看过来。开场的黑幕把这也算作"准备好了"。</summary>
    public static bool WaitingForLook { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => WaitingForLook = false;

    bool _spawned, _waiting;
    float _waitTime, _lookTime;

    void Update()
    {
        // 开场的核对房间、菜单键提示还没走完（RoomEditor）：先不算"看向火车"
        if (!_waiting || RoomEditor.Blocking)
            return;
        _waitTime += Time.unscaledDeltaTime;
        var cam = Camera.main;
        if (cam == null || cars == null || cars.Length == 0 || cars[0] == null)
            return;
        Vector3 to = cars[0].transform.position - cam.transform.position;
        bool looking = _waitTime >= lookDelay && to.magnitude <= lookDistance && Vector3.Angle(cam.transform.forward, to) <= lookAngle;
        _lookTime = looking ? _lookTime + Time.unscaledDeltaTime : 0f;
        if (_lookTime < lookSeconds)
            return;
        _waiting = false;
        WaitingForLook = false;
        Debug.Log($"[RoomTrackSpawner] 玩家看向火车了（等了 {_waitTime:F1} 秒）：铁轨长出来，然后发车");
        // 站现在就摆（先藏着），铁轨长到哪儿、那儿的金币站和终点门架就跟着弹出来；火车等铁轨长完再开
        float shown = runner.MinLead + 0.5f;
        var stations = GetComponent<TrackStations>();
        if (stations != null)
        {
            runner.enabled = false;
            stations.Build(shown, growSeconds);
            track.GrowIn(shown, growSeconds, () => runner.enabled = true);
        }
        else
            track.GrowIn(shown, growSeconds, Begin);
    }

    /// <summary>这一关真正开始：摆车站、发车。小人的寻路图和各种计时都从车站摆好之后才开始。</summary>
    void Begin()
    {
        runner.enabled = true;
        var stations = GetComponent<TrackStations>();
        if (stations != null)
            stations.Build();
        else
            runner.Teleport(0f);
    }

    /// <summary>房间检查做完时（铁轨生成之后）。界面据此显示"房间偏小"的提示或"不能进入游戏"的原因；第一版规划器传 null。</summary>
    public static event System.Action<RoomFit> RoomChecked;

    void Awake()
    {
        foreach (var c in cars)
            if (c != null)
                c.SetActive(false);
        if (runner != null)
            runner.enabled = false;
    }

    void OnEnable()
    {
        RoomWalls.RoomReady += OnRoomReady;
        if (roomWalls != null && roomWalls.IsReady)
            OnRoomReady(roomWalls.Info);
    }

    void OnDisable() => RoomWalls.RoomReady -= OnRoomReady;

    void OnRoomReady(RoomWalls.RoomInfo info)
    {
        if (_spawned || roomWalls == null || roomWalls.Snapshot == null || roomWalls.Root == null)
            return;
        _spawned = true;

        track.transform.SetParent(roomWalls.Root, false);
        track.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        Vector2? hint = null;
        var cam = Camera.main;
        if (cam != null)
            hint = RoomLayout.XZ(roomWalls.Root.InverseTransformPoint(cam.transform.position));
        if (randomRouteEachLaunch)
        {
            // 每次打开游戏换一条路线：用当前时间做随机数种子（同一个房间、同一个种子规划出来的路线是一样的）
            int seed = unchecked((int)(System.DateTime.UtcNow.Ticks / System.TimeSpan.TicksPerMillisecond)) & 0x7FFFFFFF;
            track.growSettings.seed = seed;
            Debug.Log($"[RoomTrackSpawner] 这次的路线种子 {seed}");
        }
        track.SetRoom(roomWalls.Snapshot, hint);

        var plan = track.LastPlan;
        Debug.Log($"[RoomTrackSpawner] 规划用时 {track.PlanMilliseconds:F0} ms，三角面 {track.TriangleCount}\n" +
                  (plan != null ? string.Join("\n", plan.log) : "没有规划结果"));
        var fit = track.Fit;
        if (fit != null && fit.tier != RoomFit.Tier.Ok)
            Debug.LogWarning($"[RoomTrackSpawner] 房间检查：{fit.tier}，{fit.Message}（可用 {fit.usableArea:F1} m²，离墙 {fit.wallClearance:F2} m）");
        RoomChecked?.Invoke(fit);
        if (track.Length < minLength)
        {
            Debug.LogWarning($"[RoomTrackSpawner] 轨道只有 {track.Length:F1} m，不发车");
            return;
        }
        foreach (var c in cars)
            if (c != null)
                c.SetActive(true);
        if (!waitForLook || track.SectionCount == 0)
        {
            Begin();
            return;
        }
        // 开场：火车停在起点，只有脚下的一小节铁轨；等玩家看过来
        runner.Teleport(runner.MinLead);
        track.HideBeyond(runner.MinLead + 0.5f);
        _waiting = true;
        WaitingForLook = true;
        _waitTime = _lookTime = 0f;
    }
}
