using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// 玩家用手柄直接对付小人（每只手一个组件，读 <see cref="ControllerHand"/>）：
///  - 抓：按下握键，手边的小人（或炸药、鹅）就被拎起来，在手里蹬腿挣扎；
///  - 放：松开握键时手很慢，小人被轻轻放下，没事；
///  - 扔 / 砸：松开时手很快，小人按手的速度飞出去，落地时按落地速度受伤（往下砸最疼）；
///  - 打：手挥得够快、碰到小人，小人就被打飞。
/// 拿法杖的那只手（<see cref="wand"/> 不为空）握着杖时不抓东西，只能用杖身敲：判定点在杖身上，伤害和击飞都比空手低。
/// 松开杖（杖悬在空中）以后它就是一只空手，可以抓可以打；但手在杖旁边时握键是用来拿杖的，不抓小人。
/// 同一只手正在拿金币或对着金币时（<see cref="CoinGrabber"/>）不抓小人，但仍然可以打。
/// 抓到、打中、扔出去时手柄都会震一下。
/// </summary>
public class MinionGrabber : MonoBehaviour
{
    /// <summary>一帧的手柄数据（世界坐标）。</summary>
    public struct HandSample
    {
        public Vector3 position;
        public Quaternion rotation;
        public bool grip;
        /// <summary>判定点（由 Tick 算出来，调用的人不用填）。</summary>
        internal Vector3 palm;
    }

    public Handedness hand = Handedness.Right;
    [Tooltip("这只手拿着的法杖。不为空时这只手不抓东西，只用杖身敲。")]
    public Wand wand;

    [Header("抓")]
    [Tooltip("抓取点相对手柄的位置（手柄自己的坐标，米）。")]
    public Vector3 grabOffset = new Vector3(0f, 0f, 0.03f);
    [Tooltip("抓取点离小人身体中心多近才能抓到（米）。")]
    public float grabRadius = 0.15f;
    [Tooltip("松手时扔出速度的放大系数。")]
    public float throwScale = 1.2f;

    [Header("打")]
    [Tooltip("手速超过它、碰到小人就算打中（米/秒）。")]
    public float punchSpeed = 1.2f;
    [Tooltip("手离小人身体中心多近算碰到（米）。")]
    public float punchRadius = 0.13f;
    [Tooltip("小人飞出去的速度 = 手速 × 这个系数；伤害 = (手速 − punchSpeed) × punchDamage。")]
    public float punchGain = 1.6f, punchDamage = 6f;

    [Header("法杖近战")]
    [Tooltip("判定点在杖身上的位置：0 是握的地方，1 是杖尖。")]
    [Range(0f, 1f)] public float wandStrikePoint = 0.7f;
    [Tooltip("用杖敲时，伤害和击飞速度相对空手的比例。杖尖甩起来比手快，所以这两个数要明显小于 1。")]
    public float wandDamageScale = 0.35f, wandGainScale = 0.5f;

    [Tooltip("由外部（测试脚本）每帧调用 Tick，不读手柄。")]
    public bool driveManually;

    static readonly bool[] s_Busy = new bool[2];
    static readonly bool[] s_Holding = new bool[2];

    /// <summary>这只手抓着小人、手边有能抓的小人，或者刚打过小人。</summary>
    public static bool IsHandBusy(Handedness h) => h == Handedness.Left ? s_Busy[0] : h == Handedness.Right && s_Busy[1];
    /// <summary>这只手正抓着小人。</summary>
    public static bool IsHolding(Handedness h) => h == Handedness.Left ? s_Holding[0] : h == Handedness.Right && s_Holding[1];

    Transform _anchor;
    IHandGrabbable _held;
    bool _gripping, _hasPrev;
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

    ControllerHand Controller => ControllerHand.Get(hand == Handedness.Left);

    void Update()
    {
        if (driveManually)
            return;
        var c = Controller.Read();
        if (!c.tracked)
        {
            // 手柄丢了：手里的小人按最后的速度脱手
            Drop(Velocity * throwScale);
            _hasPrev = false;
            _history.Clear();
            SetBusy(false);
            return;
        }
        // 握着修复枪的手：握键归枪用，不抓小人
        bool gunBusy = HandTools.Holding(hand == Handedness.Left);
        Tick(new HandSample { position = c.position, rotation = c.rotation, grip = c.gripDown && !gunBusy });
    }

    /// <summary>每帧逻辑（编辑器里没有手柄时，测试可以直接喂数据）。</summary>
    public void Tick(HandSample sample)
    {
        float now = Time.time;
        // 空手：判定点在手上。拿杖：判定点在杖身上（杖是上一帧的位置，差一帧没关系）
        // 这只手现在握着哪根杖（场景里可以有好几根，握着哪根算哪根）
        Wand held = Wand.HeldIn(hand == Handedness.Left);
        bool armed = held != null;
        HandSample s = sample;
        s.palm = armed
            ? Vector3.Lerp(held.Grip, held.Tip, wandStrikePoint)
            : sample.position + sample.rotation * grabOffset;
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
        float gain = punchGain * (armed ? wandGainScale : 1f), damageScale = punchDamage * (armed ? wandDamageScale : 1f);

        bool wasGripping = _gripping;
        _gripping = sample.grip && !armed;

        var director = MinionDirector.Instance;
        if (director == null || director.Grid == null)
        {
            Drop(Vector3.zero);
            _prevPalm = s.palm;
            _hasPrev = true;
            SetBusy(false);
            return;
        }

        // 手里有小人：跟着手走；松开握键就放手
        if (_held != null)
        {
            if (!_held.Held)
                _held = null;                       // 被另一只手打飞了，或者被回收了
            else if (!_gripping)
            {
                if (speed > 1f)
                {
                    Controller.Haptic(0.3f, 0.04f);
                    Sfx.Play("hand_throw", _anchor.position, Mathf.Clamp01(speed / 4f) * 0.6f + 0.4f);
                }
                Drop(Velocity * throwScale);
            }
            else
                _anchor.SetPositionAndRotation(s.palm, s.rotation);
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
                    m.Punch(Velocity * gain, (speed - punchSpeed) * damageScale);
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
                        g.Kill(Velocity * gain);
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
                        b.Knock(Velocity * gain);
                        _punchCooldown = 0.35f;
                        break;
                    }
                if (_punchCooldown >= 0.35f)
                {
                    Controller.Haptic(Mathf.Clamp01(speed / 4f), 0.08f);
                    Sfx.Play(armed ? Sfx.Or("wand_bonk", "hand_punch") : "hand_punch", _anchor.position, Mathf.Clamp01(speed / 4f) * 0.5f + 0.5f);
                }
            }
            // 抓：这一帧刚按下握键，而且这只手没在拿金币，也没拿法杖
            else if (!armed && !Wand.AnyNear(hand == Handedness.Left) && !CoinGrabber.IsHandBusy(hand))
            {
                bool gripStart = _gripping && !wasGripping;
                IHandGrabbable best = null;
                float bestD = grabRadius * 1.3f;
                void Consider(IHandGrabbable g)
                {
                    if (!g.CanBeGrabbed)
                        return;
                    float d = Vector3.Distance(g.GrabCenter, s.palm);
                    if (d < bestD)
                    {
                        bestD = d;
                        best = g;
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
                if (best != null && bestD <= grabRadius && gripStart)
                {
                    _anchor.SetPositionAndRotation(s.palm, s.rotation);
                    best.Grab(_anchor);
                    if (best.Held)
                    {
                        _held = best;
                        Controller.Haptic(0.5f, 0.05f);
                        Sfx.Play("hand_grab", _anchor.position);
                    }
                }
            }
        }

        _prevPalm = s.palm;
        _hasPrev = true;
        if (hand == Handedness.Left) s_Holding[0] = _held != null;
        else if (hand == Handedness.Right) s_Holding[1] = _held != null;
        SetBusy(_held != null || nearGrabbable || _punchCooldown > 0f);
    }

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
}
