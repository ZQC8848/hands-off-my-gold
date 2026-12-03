using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// 玩家用手柄拿金币：按下握键时，拿起手边的一枚金币——车里金币堆最上层的（上面没压着别的），
/// 或者地上散落的。松开时按手最近几帧的速度扔出去：落回车斗就在堆上弹几下被吸收，落在地上就是散落金币。
///
/// 悬停提示：手靠近车里的一枚时，金币堆里那一枚藏起来，原处变出一枚浮起、放大的替身（<see cref="WagonCoins.ShowProxy"/>），
/// 捏住就直接拿走这枚替身，所以拿到的正是手指对着的那枚。靠近地上的金币时它直接放大。
///
/// 两只手各一个组件（左右手功能一样，用户 2026-11-12），读手柄（<see cref="ControllerHand"/>）。手里拿着金币、或者正对着一枚可拿的金币时，
/// 这只手算"忙"（<see cref="IsHandBusy"/>），抓小人的组件据此让金币优先。
/// </summary>
public class CoinGrabber : MonoBehaviour
{
    public Handedness hand = Handedness.Right;
    [Tooltip("抓取点相对手柄的位置（手柄自己的坐标，米）：在手柄的前端。" +
             "以前只往前 5 厘米（握把中间靠前一点），玩家是拿手柄的前端去够金币的，前端碰到金币时抓取点还差着十厘米左右，够不着（2026-11-12 真机）。")]
    public Vector3 grabOffset = new Vector3(0f, 0f, 0.10f);
    [Tooltip("抓取点离金币多近才能抓到（米）。")]
    public float grabRadius = 0.16f;
    [Tooltip("悬停时替身浮起的高度（米）和放大倍数。")]
    public float hoverLift = 0.025f, hoverScale = 1.3f;
    [Tooltip("悬停替身上下浮动的幅度（米）和自转速度（度/秒）。")]
    public float hoverBob = 0.006f, hoverSpin = 90f;
    [Tooltip("扔出时速度的放大系数。")]
    public float throwScale = 1.1f;
    [Tooltip("由外部（测试脚本）每帧调用 Tick，不读手柄。")]
    public bool driveManually;

    static readonly bool[] s_Busy = new bool[2], s_Holding = new bool[2];

    /// <summary>这只手现在拿着一枚金币（这时不去握法杖）。</summary>
    public static bool IsHolding(Handedness h) => h == Handedness.Left ? s_Holding[0] : h == Handedness.Right && s_Holding[1];

    /// <summary>这只手现在拿着金币，或者正对着一枚可拿的金币（法术系统据此不触发施法）。</summary>
    public static bool IsHandBusy(Handedness h) => h == Handedness.Left ? s_Busy[0] : h == Handedness.Right && s_Busy[1];

    Transform _anchor;
    bool _pinching;
    readonly Queue<(Vector3 p, float t)> _history = new();
    Quaternion _lastRot = Quaternion.identity;
    Vector3 _angVel;

    // 悬停目标：车里的一枚（wagon + uid，显示成替身 proxy），或地上的一枚（loose）
    WagonCoins _hoverWagon;
    int _hoverUid = -1;
    Pose _hoverBase;
    float _hoverTime;
    Coin _proxy, _hoverLoose;
    Coin _held;

    public Coin Held => _held;

    void Awake()
    {
        _anchor = new GameObject($"CoinGrabAnchor_{hand}").transform;
        _anchor.SetParent(transform, false);
    }

    void OnDisable()
    {
        if (_held != null)
            ReleaseHeld();
        ClearHover();
        SetBusy(false);
    }

    void Update()
    {
        if (driveManually)
            return;
        var s = ControllerHand.Get(hand == Handedness.Left).Read();
        if (!s.tracked)
        {
            if (_held != null)
                ReleaseHeld();
            ClearHover();
            SetBusy(false);
            return;
        }
        // 握键或扳机都能拿（空着的那只手扳机没有别的用处；真机上玩家不一定想到要按握键）
        Tick(s.position + s.rotation * grabOffset, s.gripDown || s.triggerDown, s.rotation);
    }

    /// <summary>每帧逻辑（编辑器里没有手柄时，测试可以直接喂抓取点和握键状态）。</summary>
    public void Tick(Vector3 pinchPoint, bool gripDown, Quaternion wristRot)
    {
        bool wasPinching = _pinching;
        _pinching = gripDown;
        _anchor.SetPositionAndRotation(pinchPoint, wristRot);

        // 速度历史（最近 0.1 秒），用来算扔出速度
        _history.Enqueue((pinchPoint, Time.time));
        while (_history.Count > 2 && Time.time - _history.Peek().t > 0.1f)
            _history.Dequeue();
        if (Time.deltaTime > 0f)
        {
            (Quaternion.Inverse(_lastRot) * wristRot).ToAngleAxis(out float ang, out Vector3 axis);
            if (ang > 180f) ang -= 360f;
            _angVel = float.IsFinite(axis.x) ? _lastRot * axis * (ang * Mathf.Deg2Rad / Time.deltaTime) : Vector3.zero;
        }
        _lastRot = wristRot;

        if (_held != null)
        {
            if (!_pinching || _held.State != CoinState.Held || _held.Holder != (object)this)
                ReleaseHeld();
            SetBusy(_held != null);
            return;
        }
        // 这只手正抓着小人或炸药，或者手边就有一枚炸药（车斗里的炸药埋在金币中间，先让手去拿炸药）：不碰金币
        bool bombNear = false;
        foreach (var b in Bomb.Live)
            if (b.CanBeGrabbed && Vector3.Distance(b.GrabCenter, pinchPoint) < grabRadius * 1.5f)
                bombNear = true;
        // 这只手握着法杖（握键和扳机都归法杖用），或者手边悬着一根按握键就能握住的法杖：不碰金币
        bool wandBusy = Wand.HeldIn(hand == Handedness.Left) != null || Wand.AnyNear(hand == Handedness.Left)
                        || HandTools.Holding(hand == Handedness.Left);
        if (MinionGrabber.IsHolding(hand) || bombNear || wandBusy)
        {
            ClearHover();
            SetBusy(false);
            return;
        }

        UpdateHover(pinchPoint);
        if (_pinching && !wasPinching)
        {
            TryGrab();
            if (_held == null)
                LogMiss(pinchPoint);
        }
        SetBusy(_held != null || _hoverUid >= 0 || _hoverLoose != null);
    }

    /// <summary>按了键却没拿到：记一下最近的金币有多远，真机上拿不起来时从日志里能看出是够不着还是别的原因。</summary>
    void LogMiss(Vector3 point)
    {
        float loose = float.MaxValue, wagon = float.MaxValue;
        foreach (var c in Coin.LooseCoins)
            loose = Mathf.Min(loose, Vector3.Distance(point, c.transform.position));
        foreach (var w in WagonCoins.All)
            if (w.TryGetTop(out Vector3 top))
                wagon = Mathf.Min(wagon, Vector3.Distance(point, top));
        if (loose > 0.6f && wagon > 0.6f)
            return;   // 附近根本没有金币，不是想拿金币
        Debug.Log($"[CoinGrabber] {hand} 手按了键没拿到：最近的地上金币 {(loose < 99f ? loose.ToString("F2") + " m" : "没有")}，" +
                  $"车里最上面的金币 {(wagon < 99f ? wagon.ToString("F2") + " m" : "没有")}（要 {grabRadius:F2} m 以内）");
    }

    // ---------------------------------------------------------------- 悬停

    void UpdateHover(Vector3 point)
    {
        // 当前悬停的还有效（还在范围内、还能拿）就保持，免得在两枚之间来回跳
        if (_hoverUid >= 0)
        {
            if (_hoverWagon != null && _hoverWagon.CanTake(_hoverUid) &&
                Vector3.Distance(point, _hoverWagon.CoinPose(_hoverUid).position) < grabRadius * 1.2f)
            {
                AnimateProxy();
                return;
            }
            ClearHover();
        }
        else if (_hoverLoose != null)
        {
            if (_hoverLoose.State == CoinState.Loose && Vector3.Distance(point, _hoverLoose.transform.position) < grabRadius * 1.2f)
                return;
            ClearHover();
        }

        // 车里的
        float bestD = grabRadius;
        WagonCoins bestW = null;
        int bestUid = -1;
        foreach (var w in WagonCoins.All)
        {
            int uid = w.FindFree(point, bestD);
            if (uid < 0)
                continue;
            float d = Vector3.Distance(point, w.CoinPose(uid).position);
            if (d < bestD)
            {
                bestD = d;
                bestW = w;
                bestUid = uid;
            }
        }
        // 地上的
        Coin bestLoose = null;
        foreach (var c in Coin.LooseCoins)
        {
            float d = Vector3.Distance(point, c.transform.position);
            // 被小人"预订"的也能拿（玩家优先）：以前跳过被预订的，场上有收集者或拾荒者时地上的金币一落地就被订走，
            // 玩家伸手过去没有任何反应（2026-11-12 真机）。拿起来时预订自动取消，那个小人会改找别的。
            if (d < bestD)
            {
                bestD = d;
                bestLoose = c;
            }
        }
        if (bestLoose != null)
        {
            _hoverLoose = bestLoose;
            _hoverLoose.transform.localScale = Vector3.one * hoverScale;
            Sfx.Play("coin_hover", bestLoose.transform.position);
        }
        else if (bestW != null)
        {
            _hoverWagon = bestW;
            _hoverUid = bestUid;
            _proxy = bestW.ShowProxy(bestUid, this, hoverLift, hoverScale);
            _hoverBase = bestW.CoinPose(bestUid);
            _hoverTime = 0f;
            Sfx.Play("coin_hover", _hoverBase.position);
            AnimateProxy();
        }
    }

    /// <summary>替身浮在原位上方，轻轻上下浮动、绕自己的法线慢慢转。</summary>
    void AnimateProxy()
    {
        if (_proxy == null)
            return;
        _hoverTime += Time.unscaledDeltaTime;
        Vector3 n = _hoverBase.rotation * Vector3.up;
        float bob = Mathf.Sin(_hoverTime * 5f) * hoverBob;
        _proxy.transform.SetPositionAndRotation(
            _hoverBase.position + Vector3.up * (hoverLift + bob),
            Quaternion.AngleAxis(_hoverTime * hoverSpin, n) * _hoverBase.rotation);
    }

    void ClearHover()
    {
        if (_hoverUid >= 0 && _hoverWagon != null)
            _hoverWagon.HideProxy(_hoverUid, _proxy);
        if (_hoverLoose != null && _hoverLoose.State != CoinState.Pooled)
            _hoverLoose.transform.localScale = Vector3.one;
        _hoverWagon = null;
        _hoverUid = -1;
        _proxy = null;
        _hoverLoose = null;
    }

    // ---------------------------------------------------------------- 拿和放

    void TryGrab()
    {
        Coin c = null;
        if (_hoverUid >= 0 && _hoverWagon != null && _proxy != null)
        {
            if (_hoverWagon.TakeProxy(_hoverUid, _proxy, this, _anchor))
                c = _proxy;
            _hoverWagon = null;
            _hoverUid = -1;
            _proxy = null;
        }
        else if (_hoverLoose != null)
        {
            c = _hoverLoose;
            _hoverLoose = null;
            c.transform.localScale = Vector3.one;
            c.Hold(this, _anchor);
        }
        if (c == null)
            return;
        // 金币吸到抓取点上
        c.transform.position = _anchor.position;
        _held = c;
        ControllerHand.Get(hand == Handedness.Left).Haptic(0.35f, 0.04f);
        Sfx.Play("coin_pickup", _anchor.position);
        Debug.Log($"[CoinGrabber] {hand} 手拿起一枚金币");
    }

    void ReleaseHeld()
    {
        var c = _held;
        _held = null;
        if (c == null || c.State != CoinState.Held || c.Holder != (object)this)
            return;
        Vector3 v = Vector3.zero;
        if (_history.Count >= 2)
        {
            var arr = _history.ToArray();
            if (arr[^1].t > arr[0].t)
                v = (arr[^1].p - arr[0].p) / (arr[^1].t - arr[0].t);
        }
        Sfx.Play("coin_throw", c.transform.position, Mathf.Clamp01(v.magnitude / 3f) * 0.7f + 0.3f);
        c.Release(v * throwScale, _angVel);
    }

    void SetBusy(bool busy)
    {
        int i = hand == Handedness.Left ? 0 : hand == Handedness.Right ? 1 : -1;
        if (i < 0)
            return;
        s_Busy[i] = busy;
        s_Holding[i] = _held != null;
    }
}
