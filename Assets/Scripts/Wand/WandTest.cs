#if UNITY_EDITOR
using UnityEngine;

/// <summary>
/// 只在编辑器里用：没有手柄时，用假数据驱动右手的法杖，验证发射、瞄准吸附和杖身近战。
/// Run("fire")：把杖对准一个小人旁边几度的方向，扣一下扳机，看火球有没有打中它。
/// Run("melee")：拿着杖以 3 米/秒扫过一个小人。
/// 结果打在 Console 里，也留在 <see cref="LastResult"/>。
/// </summary>
public class WandTest : MonoBehaviour
{
    public float aimErrorDegrees = 0f;
    Wand _wand;
    MinionGrabber _melee;
    Minion _target;
    string _scenario;
    float _t, _hp0;
    Vector3 _hand, _start;
    int _shots0;
    float _assisted = -1f;
    bool _wasHit;
    public string LastResult { get; private set; } = "";
    public bool Busy => _scenario != null;

    public bool Run(string scenario)
    {
        var d = MinionDirector.Instance;
        if (d == null || Busy)
            return false;
        _target = null;
        foreach (var m in d.Active)
            if (m.CanBeGrabbed && !m.OffGrid && m.Height < 0.05f)
                _target = m;
        if (_target == null)
            return false;
        if (_wand == null)
        {
            _wand = FindFirstObjectByType<Wand>();
            if (_wand == null)
                _wand = gameObject.AddComponent<Wand>();
            foreach (var g in FindObjectsByType<MinionGrabber>(FindObjectsSortMode.None))
                if (g.wand == _wand)
                    _melee = g;
            if (_melee == null)
            {
                _melee = gameObject.AddComponent<MinionGrabber>();
                _melee.hand = _wand.leftHand ? UnityEngine.XR.Hands.Handedness.Left : UnityEngine.XR.Hands.Handedness.Right;
                _melee.wand = _wand;
            }
        }
        _scenario = scenario;
        _t = 0f;
        _hp0 = _target.Health;
        _shots0 = _wand.ShotsFired;
        _assisted = -1f;
        _wasHit = false;
        _start = _target.BodyCenter;
        // fire：手在小人斜上方 1.5 米外；melee：手在小人侧面半米、比它高一个杖长
        _hand = scenario == "fire" ? _start + new Vector3(-1.2f, 0.9f, 0f) : _start + new Vector3(-0.5f, 0f, -0.3f);
        LastResult = "";
        return true;
    }

    void Update()
    {
        if (_scenario == null)
            return;
        _t += Time.deltaTime;
        var hand = ControllerHand.Get(_wand.leftHand);
        var s = new ControllerHand.State { tracked = true, position = _hand, grip = 1f };   // 一直按着握键：握着杖
        Quaternion grip = Quaternion.Euler(_wand.gripEuler);
        if (_scenario == "fire")
        {
            // 让杖指向小人（吸附默认关着，偏开的角度不会被拉回去）
            Vector3 to = _target.BodyCenter - _hand;
            Quaternion want = Quaternion.LookRotation(to) * Quaternion.Euler(0f, aimErrorDegrees, 0f);
            s.rotation = want * Quaternion.Inverse(grip);
            s.trigger = _t > 0.3f && _t < 0.5f ? 1f : 0f;
            if (_t > 0.25f && _assisted < 0f)
                _assisted = Vector3.Angle(_wand.AimDirection, _target.BodyCenter - _wand.Tip);
        }
        else
        {
            // 杖指向前方（+Z），手沿 +X 扫过去，杖身扫过小人
            // 小人在走，所以手相对它扫过去；判定点在杖身 70% 处，手要往后退这么多
            if (_t < 0.35f)
                _hand = _target.BodyCenter + new Vector3(-0.5f + 3f * _t, 0.02f, -0.26f);
            s.position = _hand;
            s.rotation = Quaternion.Inverse(grip);
        }
        hand.Override = s;
        if (_target.Thrown)
            _wasHit = true;

        bool done = _scenario == "fire" ? _t > 2.5f : _t > 1.5f && !_target.Thrown;
        if (done || _t > 8f)
        {
            LastResult = _scenario == "fire"
                ? $"fire: shots={_wand.ShotsFired - _shots0} aimErrorAfterAssist={_assisted:F1}deg (given {aimErrorDegrees}) hp {_hp0:F0}->{_target.Health:F0} dead={_target.Dead} haptic={(hand.LastHaptic > 0f)}"
                : $"melee: hit={_wasHit} hp {_hp0:F0}->{_target.Health:F0} dead={_target.Dead} moved={Vector3.Distance(_start, _target.BodyCenter):F2}m haptic={(hand.LastHaptic > 0f)}";
            Debug.Log("[WandTest] " + LastResult);
            hand.Override = null;
            _scenario = null;
        }
    }
}
#endif
