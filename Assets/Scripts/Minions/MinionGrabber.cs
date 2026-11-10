using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// 玩家用手直接对付小人（每只手一个组件，直接读 XR Hands 的关节）：
///  - 抓：拇指食指捏合，或者整只手握住，附近的小人就被拎起来，在手里蹬腿挣扎；
///  - 放：松手时手很慢，小人被轻轻放下，没事；
///  - 扔 / 砸：松手时手很快，小人按手的速度飞出去，落地时按落地速度受伤（往下砸最疼）；
///  - 打：不管什么手型，手挥得够快、碰到小人，小人就被打飞。
/// 抓着小人、或者手边有能抓的小人时，这只手算"忙"（<see cref="IsHandBusy"/>），法术系统据此不触发施法。
/// 同一只手正在拿金币或对着金币时（<see cref="CoinGrabber"/>）不抓小人，但仍然可以打。
/// </summary>
public class MinionGrabber : MonoBehaviour
{
    /// <summary>一帧的手部数据（世界坐标）。</summary>
    public struct HandSample
    {
        public Vector3 palm, thumbTip, indexTip, middleTip, ringTip, littleTip;
        public Quaternion wristRotation;
    }

    public Handedness hand = Handedness.Right;

    [Header("抓")]
    [Tooltip("拇指尖和食指尖距离小于 pinchOn 算捏合，大于 pinchOff 算松开（米）。")]
    public float pinchOn = 0.025f, pinchOff = 0.045f;
    [Tooltip("四个指尖到掌心的平均距离小于 gripOn 算握住，大于 gripOff 算张开（米）。")]
    public float gripOn = 0.065f, gripOff = 0.085f;
    [Tooltip("捏合点或掌心离小人身体中心多近才能抓到（米）。")]
    public float grabRadius = 0.12f;
    [Tooltip("松手时扔出速度的放大系数。")]
    public float throwScale = 1.2f;

    [Header("打")]
    [Tooltip("手速超过它、碰到小人就算打中（米/秒）。")]
    public float punchSpeed = 1.2f;
    [Tooltip("手（掌心）离小人身体中心多近算碰到（米）。追踪在快速挥手时不准，所以放得比较宽。")]
    public float punchRadius = 0.13f;
    [Tooltip("小人飞出去的速度 = 手速 × 这个系数；伤害 = (手速 − punchSpeed) × punchDamage。")]
    public float punchGain = 1.6f, punchDamage = 6f;

    [Tooltip("由外部（测试脚本）每帧调用 Tick，不读手部追踪。")]
    public bool driveManually;

    static readonly bool[] s_Busy = new bool[2];
    static readonly bool[] s_Holding = new bool[2];

    /// <summary>这只手抓着小人、手边有能抓的小人，或者刚打过小人。</summary>
    public static bool IsHandBusy(Handedness h) => h == Handedness.Left ? s_Busy[0] : h == Handedness.Right && s_Busy[1];
    /// <summary>这只手正抓着小人。</summary>
    public static bool IsHolding(Handedness h) => h == Handedness.Left ? s_Holding[0] : h == Handedness.Right && s_Holding[1];

    XRHandSubsystem _hands;
    Transform _space, _anchor;
    IHandGrabbable _held;
    bool _pinching, _gripping, _hasPrev;
    Vector3 _prevPalm;
    float _punchCooldown;
    readonly Queue<(Vector3 p, float t)> _history = new();
    readonly Dictionary<Minion, float> _recentlyPunched = new();

    /// <summary>手里抓着的东西（小人或炸药）。</summary>
    public IHandGrabbable Held => _held;
    /// <summary>最近 0.1 秒手的平均速度（世界坐标）。</summary>
    public Vector3 Velocity { get; private set; }

    void Awake()
    {
        _anchor = new GameObject($"MinionGrabAnchor_{hand}").transform;
        _anchor.SetParent(transform, false);
    }

    void OnDisable()
    {
        Drop(Vector3.zero);
        SetBusy(false);
    }

    void Update()
    {
        if (driveManually)
            return;
        if (!TryGetHand(out HandSample s))
        {
            // 追踪丢了：手里的小人按最后的速度脱手
            Drop(Velocity * throwScale);
            _hasPrev = false;
            _history.Clear();
            SetBusy(false);
            return;
        }
        Tick(s);
    }

    /// <summary>每帧逻辑（编辑器里没有手部追踪时，测试可以直接喂手的数据）。</summary>
    public void Tick(HandSample s)
    {
        float now = Time.time;
        _history.Enqueue((s.palm, now));
        while (_history.Count > 2 && now - _history.Peek().t > 0.1f)
            _history.Dequeue();
        Velocity = Vector3.zero;
        if (_history.Count >= 2)
        {
            var first = _history.Peek();
            if (now > first.t)
                Velocity = (s.palm - first.p) / (now - first.t);
        }
        float speed = Velocity.magnitude;

        float pinchGap = Vector3.Distance(s.thumbTip, s.indexTip);
        float curl = (Vector3.Distance(s.indexTip, s.palm) + Vector3.Distance(s.middleTip, s.palm) +
                      Vector3.Distance(s.ringTip, s.palm) + Vector3.Distance(s.littleTip, s.palm)) * 0.25f;
        bool wasPinching = _pinching, wasGripping = _gripping;
        _pinching = _pinching ? pinchGap < pinchOff : pinchGap < pinchOn;
        _gripping = _gripping ? curl < gripOff : curl < gripOn;
        Vector3 pinchPoint = (s.thumbTip + s.indexTip) * 0.5f;

        var director = MinionDirector.Instance;
        if (director == null || director.Grid == null)
        {
            Drop(Vector3.zero);
            _prevPalm = s.palm;
            _hasPrev = true;
            SetBusy(false);
            return;
        }

        // 手里有小人：跟着手走；两种抓法都松开了就放手
        if (_held != null)
        {
            if (!_held.Held)
                _held = null;                       // 被另一只手打飞了，或者被回收了
            else if (!_pinching && !_gripping)
                Drop(Velocity * throwScale);
            else
                _anchor.SetPositionAndRotation(_heldByPinch ? pinchPoint : s.palm, s.wristRotation);
        }

        _punchCooldown -= Time.deltaTime;
        bool nearGrabbable = false;
        if (_held == null)
        {
            // 打：手挥得够快，这一帧扫过的线段碰到小人
            if (speed >= punchSpeed && _hasPrev)
            {
                foreach (var m in director.Active)
                {
                    if (m.Dead || m.Thrown)
                        continue;
                    if (_recentlyPunched.TryGetValue(m, out float until) && now < until)
                        continue;
                    Vector3 c = m.BodyCenter;
                    if (DistanceToSegment(c, _prevPalm, s.palm) > punchRadius || Vector3.Dot(Velocity, c - _prevPalm) <= 0f)
                        continue;
                    _recentlyPunched[m] = now + 0.5f;
                    m.Punch(Velocity * punchGain, (speed - punchSpeed) * punchDamage);
                    _punchCooldown = 0.35f;
                    break;   // Punch 会改 Active 之外的状态，但不增删列表；一拳只打一个
                }
                // 鹅也能一巴掌打下来
                if (_punchCooldown <= 0f)
                    foreach (var g in Goose.Live)
                    {
                        if (!g.CanBeGrabbed)
                            continue;
                        Vector3 c = g.GrabCenter;
                        if (DistanceToSegment(c, _prevPalm, s.palm) > punchRadius || Vector3.Dot(Velocity, c - _prevPalm) <= 0f)
                            continue;
                        g.Kill(Velocity * punchGain);
                        _punchCooldown = 0.35f;
                        break;
                    }
                // 炸药也能一巴掌扇飞
                if (_punchCooldown <= 0f)
                    foreach (var b in Bomb.Live)
                    {
                        if (!b.CanBeGrabbed)
                            continue;
                        Vector3 c = b.GrabCenter;
                        if (DistanceToSegment(c, _prevPalm, s.palm) > punchRadius || Vector3.Dot(Velocity, c - _prevPalm) <= 0f)
                            continue;
                        b.Knock(Velocity * punchGain);
                        _punchCooldown = 0.35f;
                        break;
                    }
            }
            // 抓：这一帧刚捏合或刚握住，而且这只手没在拿金币
            else if (!CoinGrabber.IsHandBusy(hand))
            {
                bool pinchStart = _pinching && !wasPinching, gripStart = _gripping && !wasGripping;
                IHandGrabbable best = null;
                float bestD = grabRadius * 1.3f;
                bool byPinch = true;
                void Consider(IHandGrabbable g)
                {
                    if (!g.CanBeGrabbed)
                        return;
                    Vector3 c = g.GrabCenter;
                    float dp = Vector3.Distance(c, pinchPoint), dg = Vector3.Distance(c, s.palm);
                    float d = Mathf.Min(dp, dg);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = g;
                        byPinch = dp <= dg;
                    }
                }
                foreach (var m in director.Active)
                    Consider(m);
                // 炸药排在小人后面比较，所以一样近时优先抓炸药
                foreach (var b in Bomb.Live)
                    Consider(b);
                foreach (var g in Goose.Live)
                    Consider(g);
                nearGrabbable = best != null;
                if (best != null && bestD <= grabRadius && (pinchStart || gripStart))
                {
                    _heldByPinch = pinchStart && (byPinch || !gripStart);
                    _anchor.SetPositionAndRotation(_heldByPinch ? pinchPoint : s.palm, s.wristRotation);
                    best.Grab(_anchor);
                    if (best.Held)
                        _held = best;
                }
            }
        }

        _prevPalm = s.palm;
        _hasPrev = true;
        if (hand == Handedness.Left) s_Holding[0] = _held != null;
        else if (hand == Handedness.Right) s_Holding[1] = _held != null;
        SetBusy(_held != null || nearGrabbable || _punchCooldown > 0f);
    }

    bool _heldByPinch;

    void Drop(Vector3 velocity)
    {
        if (_held != null && _held.Held)
            _held.Release(velocity);
        _held = null;
    }

    static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
    {
        Vector3 ab = b - a;
        float t = ab.sqrMagnitude > 1e-9f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
        return Vector3.Distance(p, a + ab * t);
    }

    void SetBusy(bool busy)
    {
        if (hand == Handedness.Left) s_Busy[0] = busy;
        else if (hand == Handedness.Right) s_Busy[1] = busy;
        if (!busy)
        {
            if (hand == Handedness.Left) s_Holding[0] = _held != null;
            else if (hand == Handedness.Right) s_Holding[1] = _held != null;
        }
    }

    // ---------------------------------------------------------------- XR Hands

    bool TryGetHand(out HandSample s)
    {
        s = default;
        if (_hands == null || !_hands.running)
        {
            var list = new List<XRHandSubsystem>();
            SubsystemManager.GetSubsystems(list);
            _hands = list.Find(x => x.running);
            if (_hands == null)
                return false;
        }
        if (_space == null)
        {
            // XR Hands 的关节位姿在 XR Origin 的"相机地面偏移"空间里
            var origin = FindFirstObjectByType<XROrigin>();
            if (origin == null)
                return false;
            _space = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : origin.transform;
        }
        var h = hand == Handedness.Left ? _hands.leftHand : _hands.rightHand;
        if (!h.isTracked)
            return false;
        if (!Joint(h, XRHandJointID.Palm, out s.palm, out _) ||
            !Joint(h, XRHandJointID.ThumbTip, out s.thumbTip, out _) ||
            !Joint(h, XRHandJointID.IndexTip, out s.indexTip, out _) ||
            !Joint(h, XRHandJointID.MiddleTip, out s.middleTip, out _) ||
            !Joint(h, XRHandJointID.RingTip, out s.ringTip, out _) ||
            !Joint(h, XRHandJointID.LittleTip, out s.littleTip, out _) ||
            !Joint(h, XRHandJointID.Wrist, out _, out s.wristRotation))
            return false;
        return true;
    }

    bool Joint(XRHand h, XRHandJointID id, out Vector3 position, out Quaternion rotation)
    {
        position = default;
        rotation = Quaternion.identity;
        if (!h.GetJoint(id).TryGetPose(out Pose pose))
            return false;
        position = _space.TransformPoint(pose.position);
        rotation = _space.rotation * pose.rotation;
        return true;
    }
}
