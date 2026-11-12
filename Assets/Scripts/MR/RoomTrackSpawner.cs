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

    bool _spawned;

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
        runner.enabled = true;
        var stations = GetComponent<TrackStations>();
        if (stations != null)
            stations.Build();
        else
            runner.Teleport(0f);
    }
}
