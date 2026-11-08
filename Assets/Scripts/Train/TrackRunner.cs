using UnityEngine;

/// <summary>
/// 让一列车（火车头 + 车厢）沿一条轨道（<see cref="ITrackPath"/>：直轨段或房间轨道）匀速行驶。
/// 每节车按前后两根轴放：两根轴各取轨道上对应弧长处的轨顶点，车身朝向就是两点连线，所以弯道上车轮压在轨道上、坡道上车身跟着俯仰。
/// 车与车之间的间距取开始时场景里摆好的距离（挂钩对齐后的距离）。
/// 跑到头时 Loop 模式整列瞬移回起点，PingPong 模式掉头倒车。车轮转动由每节车上的 <see cref="WheelSpin"/> 按位移自己算。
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
        _s = MinS;
        Place();
    }

    void Update() => Step(Time.deltaTime);

    /// <summary>推进 dt 秒。编辑器里预览、测试时也可以直接调。</summary>
    public void Step(float dt)
    {
        if (Path == null || cars == null || cars.Length == 0)
            return;
        if (_axles == null || _axles.Length != cars.Length)
            Init();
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

    /// <summary>把车头放到弧长 s 处（编辑器里预览用）。</summary>
    public void Teleport(float s)
    {
        if (_axles == null || _axles.Length != cars.Length)
            Init();
        _s = Mathf.Clamp(s, MinS, MaxS);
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
