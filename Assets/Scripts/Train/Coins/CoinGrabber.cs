using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// 玩家用手捏金币：拇指尖和食指尖靠近（捏合）时，拿起捏合点附近的一枚金币——车里金币堆最上层的（上面没压着别的），
/// 或者地上散落的。松开时按手最近几帧的速度扔出去：落回车斗就在堆上弹几下被吸收，落在地上就是散落金币。
///
/// 悬停提示：手靠近车里的一枚时，金币堆里那一枚藏起来，原处变出一枚浮起、放大的替身（<see cref="WagonCoins.ShowProxy"/>），
/// 捏住就直接拿走这枚替身，所以拿到的正是手指对着的那枚。靠近地上的金币时它直接放大。
///
/// 每只手一个组件，直接读 XR Hands 的关节。手里拿着金币、或者正对着一枚可拿的金币时，这只手算"忙"（<see cref="IsHandBusy"/>），
/// 法术系统据此不触发施法，免得捏金币时误放法术。
/// </summary>
public class CoinGrabber : MonoBehaviour
{
    public Handedness hand = Handedness.Right;
    [Tooltip("拇指尖和食指尖距离小于它算捏合（米）。")]
    public float pinchOn = 0.022f;
    [Tooltip("距离大于它算松开（米），和 pinchOn 之间留滞后，避免抖动。")]
    public float pinchOff = 0.04f;
    [Tooltip("捏合点离金币多近才能抓到（米）。")]
    public float grabRadius = 0.07f;
    [Tooltip("悬停时替身浮起的高度（米）和放大倍数。")]
    public float hoverLift = 0.025f, hoverScale = 1.3f;
    [Tooltip("悬停替身上下浮动的幅度（米）和自转速度（度/秒）。")]
    public float hoverBob = 0.006f, hoverSpin = 90f;
    [Tooltip("扔出时速度的放大系数。")]
    public float throwScale = 1.1f;
    [Tooltip("由外部（测试脚本）每帧调用 Tick，不读手部追踪。")]
    public bool driveManually;

    static readonly bool[] s_Busy = new bool[2];

    /// <summary>这只手现在拿着金币，或者正对着一枚可拿的金币（法术系统据此不触发施法）。</summary>
    public static bool IsHandBusy(Handedness h) => h == Handedness.Left ? s_Busy[0] : h == Handedness.Right && s_Busy[1];

    XRHandSubsystem _hands;
    Transform _space;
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
        if (!TryGetPinch(out Vector3 pinchPoint, out float gap, out Quaternion wristRot))
        {
            if (_held != null)
                ReleaseHeld();
            ClearHover();
            SetBusy(false);
            return;
        }
        Tick(pinchPoint, gap, wristRot);
    }

    /// <summary>每帧逻辑（编辑器里没有手部追踪时，测试可以直接喂捏合点和间距）。</summary>
    public void Tick(Vector3 pinchPoint, float gap, Quaternion wristRot)
    {
        bool wasPinching = _pinching;
        _pinching = _pinching ? gap < pinchOff : gap < pinchOn;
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
        if (MinionGrabber.IsHolding(hand) || bombNear)
        {
            ClearHover();
            SetBusy(false);
            return;
        }

        UpdateHover(pinchPoint);
        if (_pinching && !wasPinching)
            TryGrab();
        SetBusy(_held != null || _hoverUid >= 0 || _hoverLoose != null);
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
            if (d < bestD && c.ReservedBy == null)
            {
                bestD = d;
                bestLoose = c;
            }
        }
        if (bestLoose != null)
        {
            _hoverLoose = bestLoose;
            _hoverLoose.transform.localScale = Vector3.one * hoverScale;
        }
        else if (bestW != null)
        {
            _hoverWagon = bestW;
            _hoverUid = bestUid;
            _proxy = bestW.ShowProxy(bestUid, this, hoverLift, hoverScale);
            _hoverBase = bestW.CoinPose(bestUid);
            _hoverTime = 0f;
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
        // 金币吸到捏合点上
        c.transform.position = _anchor.position;
        _held = c;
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
        c.Release(v * throwScale, _angVel);
    }

    void SetBusy(bool busy)
    {
        if (hand == Handedness.Left) s_Busy[0] = busy;
        else if (hand == Handedness.Right) s_Busy[1] = busy;
    }

    // ---------------------------------------------------------------- XR Hands

    bool TryGetPinch(out Vector3 point, out float gap, out Quaternion wristRot)
    {
        point = default;
        gap = float.MaxValue;
        wristRot = Quaternion.identity;
        if (_hands == null || !_hands.running)
        {
            var list = new List<XRHandSubsystem>();
            SubsystemManager.GetSubsystems(list);
            _hands = list.Find(s => s.running);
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
        if (!h.GetJoint(XRHandJointID.ThumbTip).TryGetPose(out var thumb) ||
            !h.GetJoint(XRHandJointID.IndexTip).TryGetPose(out var index) ||
            !h.GetJoint(XRHandJointID.Wrist).TryGetPose(out var wrist))
            return false;
        Vector3 t = _space.TransformPoint(thumb.position), i = _space.TransformPoint(index.position);
        point = (t + i) * 0.5f;
        gap = Vector3.Distance(t, i);
        wristRot = _space.rotation * wrist.rotation;
        return true;
    }
}
