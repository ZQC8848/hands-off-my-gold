using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 让一列车（火车头 + 车厢）沿一条轨道（<see cref="ITrackPath"/>：直轨段或房间轨道）匀速行驶。
/// 每节车按前后两根轴放：两根轴各取轨道上对应弧长处的轨顶点，车身朝向就是两点连线，所以弯道上车轮压在轨道上、坡道上车身跟着俯仰。
/// 车与车之间的间距取开始时场景里摆好的距离（挂钩对齐后的距离）。
/// 跑到头时 Loop 模式整列瞬移回起点，PingPong 模式掉头倒车。车轮转动由每节车上的 <see cref="WheelSpin"/> 按位移自己算。
///
/// 停靠站（<see cref="SetStops"/>）：设了停靠站后，列车按 accel 加减速，在每个站的车头位置精确停下，
/// 停 dwell 秒（期间调用 onArrive），再起步开往下一站。最后一站停完后调用 onFinished，然后原地不动，
/// 直到 <see cref="Restart"/>。没有停靠站时保持原来的匀速 + Loop/PingPong 行为（测试轨道用）。
/// </summary>
public class TrackRunner : MonoBehaviour
{
    public enum EndMode { Loop, PingPong }

    [Tooltip("实现了 ITrackPath 的组件：TrackSegmentGenerator 或 RoomTrackGenerator。")]
    public MonoBehaviour track;
    [Tooltip("第一个是车头，后面依次是挂在后面的车厢。")]
    public Transform[] cars;
    [Tooltip("速度（米/秒）。")]
    public float speed = 0.25f;
    public EndMode endMode = EndMode.Loop;
    [Tooltip("车头最前端到前轴、车尾到后轴的余量（米），车不会伸出轨道两端。")]
    public float overhang = 0.3f;

    [SerializeField, HideInInspector]
    float[] _offsets;      // 每节车原点在车头原点后面多远（沿轨道）。第一次初始化时按车摆成直线的样子量，之后存进场景
    Vector2[] _axles;      // 每节车前、后轴的局部 Z
    float _s;              // 车头原点沿轨道的弧长
    float _dir = 1f;
    bool _placed;          // 已经被 Teleport 放过位置，Start 不再重置到起点

    [Tooltip("有停靠站时的加速度和减速度（米/秒²）。")]
    public float accel = 0.12f;

    public class Stop
    {
        /// <summary>停下时车头原点的弧长。</summary>
        public float leadS;
        public float dwell;
        public System.Action onArrive;
        public bool done;
    }

    readonly List<Stop> _stops = new();
    float _v, _dwellLeft;
    bool _finished;
    System.Action _onFinished;

    /// <summary>当前速度（米/秒）。</summary>
    public float Velocity => _v;
    public bool Finished => _finished;
    /// <summary>第 i 节车原点在车头原点后面多远（沿轨道，米）。</summary>
    public float OffsetOf(int i) => _offsets != null && i < _offsets.Length ? _offsets[i] : 0f;
    /// <summary>车头最小、最大可用位置（车不伸出轨道两端）。</summary>
    public float MinLead { get { EnsureInit(); return MinS; } }
    public float MaxLead { get { EnsureInit(); return MaxS; } }

    /// <summary>设置停靠站（按 leadS 从小到大），列车从当前位置出发依次停靠。</summary>
    public void SetStops(IEnumerable<Stop> stops, System.Action onFinished)
    {
        _stops.Clear();
        _stops.AddRange(stops);
        _stops.Sort((a, b) => a.leadS.CompareTo(b.leadS));
        _onFinished = onFinished;
        Restart(_s);
    }

    /// <summary>回到 startLead 重新出发，所有停靠站重新生效。</summary>
    public void Restart(float startLead)
    {
        foreach (var st in _stops)
            st.done = false;
        _v = 0f;
        _dwellLeft = 0f;
        _finished = false;
        Teleport(startLead);
    }

    ITrackPath Path => track as ITrackPath;
    float MinS => _offsets[^1] - _axles[^1].y + overhang;
    float MaxS => Path.Length - _axles[0].x - overhang;

    /// <summary>当前车头位置（弧长，米）。</summary>
    public float Position => _s;

    void Start() => Init();

    /// <summary>按车现在的摆放（沿车头前方排成一条直线、挂钩对齐）量车距并存下来。轨道还没生成时（MR 场景）在编辑器里调用。</summary>
    public void MeasureSpacing()
    {
        _offsets = new float[cars.Length];
        for (int i = 0; i < cars.Length; i++)
            _offsets[i] = Vector3.Dot(cars[0].position - cars[i].position, cars[0].forward);
    }

    void Init()
    {
        bool measure = _offsets == null || _offsets.Length != cars.Length;
        if (measure)
            _offsets = new float[cars.Length];
        _axles = new Vector2[cars.Length];
        for (int i = 0; i < cars.Length; i++)
        {
            if (measure)
                _offsets[i] = Vector3.Dot(cars[0].position - cars[i].position, cars[0].forward);
            var spin = cars[i].GetComponent<WheelSpin>();
            float front = float.MinValue, rear = float.MaxValue;
            if (spin != null)
                foreach (var w in spin.wheelsets)
                    if (w.axle != null)
                    {
                        front = Mathf.Max(front, w.axle.localPosition.z);
                        rear = Mathf.Min(rear, w.axle.localPosition.z);
                    }
            _axles[i] = front > rear ? new Vector2(front, rear) : new Vector2(0.1f, -0.1f);
        }
        if (!_placed)
            _s = MinS;
        Place();
    }

    void EnsureInit()
    {
        if (_axles == null || _axles.Length != cars.Length)
            Init();
    }

    /// <summary>测试用（用户 2026-11-23）：列车行驶的快进倍数，1 是正常。只加快行驶，停站时间不变（金币要倒完）。GameRun.testSpeed 设。</summary>
    public static float TestSpeed = 1f;

    void Update() => Step(Time.deltaTime);

    /// <summary>推进 dt 秒。编辑器里预览、测试时也可以直接调。</summary>
    public void Step(float dt)
    {
        if (Path == null || cars == null || cars.Length == 0)
            return;
        EnsureInit();
        if (_stops.Count > 0)
        {
            StepWithStops(dt);
            Place();
            return;
        }
        _s += _dir * speed * dt;
        if (_s > MaxS)
        {
            if (endMode == EndMode.Loop)
                _s = MinS;
            else
            {
                _s = MaxS;
                _dir = -1f;
            }
        }
        else if (_s < MinS && endMode == EndMode.PingPong)
        {
            _s = MinS;
            _dir = 1f;
        }
        Place();
    }

    void StepWithStops(float dt)
    {
        if (_finished)
            return;
        if (_dwellLeft > 0f)
        {
            _dwellLeft -= dt;
            if (_dwellLeft <= 0f && _stops.TrueForAll(st => st.done))
            {
                _finished = true;
                _onFinished?.Invoke();
            }
            return;
        }
        Stop next = _stops.Find(st => !st.done);
        if (next == null)
            return;
        // 快进：一帧里多走几小步，加减速曲线不变，等于行驶这段时间过得快
        int steps = Mathf.Max(1, Mathf.RoundToInt(TestSpeed));
        for (int i = 1; i < steps && next != null; i++)
        {
            Travel(next, dt);
            if (next.done)
                return;
        }
        Travel(next, dt);
    }

    Stop _brakeFor;

    void Travel(Stop next, float dt)
    {
        float dist = next.leadS - _s;
        // 刹车曲线：v² = 2·a·剩余距离；起步按 accel 加速
        float target = Mathf.Min(speed, Mathf.Sqrt(2f * accel * Mathf.Max(dist, 0f)));
        // 音效：从静止起步是汽笛；开始为进站减速是刹车（终点那一站不刹车，到了由 TrackStations 鸣长笛）
        if (_v <= 0f && dist > 0.05f)
            Sfx.Play("train_depart", cars[0].position);
        if (target < speed - 0.001f && target < _v && _brakeFor != next && dist > 0.02f)
        {
            _brakeFor = next;
            if (next != _stops[_stops.Count - 1])
                Sfx.Play("train_brake", cars[0].position);
        }
        _v = Mathf.MoveTowards(_v, target, accel * dt);
        _v = Mathf.Max(_v, 0.01f); // 最后几毫米不要卡住
        if (dist <= _v * dt || dist <= 0.001f)
        {
            _s = next.leadS;
            _v = 0f;
            next.done = true;
            _dwellLeft = Mathf.Max(next.dwell, 0.0001f);
            next.onArrive?.Invoke();
        }
        else
            _s += _v * dt;
    }

    /// <summary>把车头放到弧长 s 处（编辑器里预览用）。</summary>
    public void Teleport(float s)
    {
        EnsureInit();
        _s = Mathf.Clamp(s, MinS, MaxS);
        _placed = true;
        Place();
    }

    void Place()
    {
        var path = Path;
        float railTop = path.Rail != null ? path.Rail.RailTop : 0f;
        var t = track.transform;
        for (int i = 0; i < cars.Length; i++)
        {
            float sc = _s - _offsets[i];
            var pf = path.PoseAt(sc + _axles[i].x);
            var pr = path.PoseAt(sc + _axles[i].y);
            Vector3 af = pf.position + pf.up * railTop, ar = pr.position + pr.up * railTop;
            Vector3 dir = af - ar;
            dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : pf.forward;
            Vector3 up = (pf.up + pr.up).normalized;
            Vector3 origin = ar - dir * _axles[i].y;
            cars[i].SetPositionAndRotation(t.TransformPoint(origin), t.rotation * Quaternion.LookRotation(dir, up));
        }
    }
}
