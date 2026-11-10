#if UNITY_EDITOR
using UnityEngine;

/// <summary>
/// 只在编辑器里用：没有手柄时，用脚本模拟一只手柄去抓、轻放、往上抛、往下砸、挥拳打一个小人，
/// 验证 <see cref="MinionGrabber"/> 和小人的反应。调用 Run("gentle" / "toss" / "slam" / "punch")，结果打在 Console 里。
/// </summary>
public class MinionGrabTest : MonoBehaviour
{
    MinionGrabber _grabber;
    Minion _target;
    string _scenario;
    float _t, _hp0;
    Vector3 _start, _hand;
    bool _released, _reported;
    public string LastResult { get; private set; } = "";
    public bool Busy => _scenario != null;

    /// <summary>scenario 前面加 "wand-"（只对 punch 有意义）表示用法杖敲。</summary>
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
        if (_grabber == null)
        {
            _grabber = gameObject.AddComponent<MinionGrabber>();
            _grabber.driveManually = true;
        }
        _scenario = scenario;
        _t = 0f;
        _hp0 = _target.Health;
        _released = _reported = false;
        _start = _target.BodyCenter;
        _hand = scenario == "punch" ? _start + new Vector3(-0.45f, 0f, 0f) : _start;
        LastResult = "";
        return true;
    }

    void Update()
    {
        if (_scenario == null)
            return;
        float dt = Time.deltaTime;
        _t += dt;
        bool closed = false;
        if (_scenario == "punch")
        {
            // 没按握键的手从侧面以 3 米/秒扫过小人
            if (_t < 0.3f)
                _hand = _target.BodyCenter + Vector3.right * (-0.45f + 3f * _t);   // 小人在走，手相对它扫过去
        }
        else
        {
            if (_t < 0.2f) { _hand = _target.BodyCenter; _start = _hand; }   // 手跟着小人，没按握键
            else if (_t < 1.0f)
            {
                closed = true;                                             // 按住握键，慢慢举到 1 米高
                if (_t > 0.3f)
                    _hand = Vector3.MoveTowards(_hand, _start + Vector3.up * 0.9f, 1.4f * dt);
            }
            else if (_t < 1.14f)
            {
                closed = true;
                if (_scenario == "slam") _hand += Vector3.down * (5.5f * dt);
                else if (_scenario == "toss") _hand += (Vector3.up + Vector3.forward * 0.3f) * (3.5f * dt);
                else _hand += Vector3.down * (0.2f * dt);                  // gentle：几乎不动
            }
            else
            {
                closed = false;                                            // 松手
                _released = true;
            }
        }
        var s = new MinionGrabber.HandSample { position = _hand, rotation = Quaternion.identity, grip = closed };
        _grabber.Tick(s);

        if (_scenario != "punch" && !_reported && _t > 0.6f && _t < 0.7f)
        {
            _reported = true;
            LastResult += $"held={_target.Held} face={(_target.Face != null ? _target.Face.Current.ToString() : "?")} y={_target.transform.position.y - MinionDirector.Instance.FloorWorld(Vector2.zero).y:F2}; ";
        }
        float wait = _scenario == "punch" ? 0.3f : 1.14f;
        if (_t > wait + 0.05f && !_target.Held && !_target.Thrown || _t > 8f)
        {
            LastResult += $"{_scenario}: hp {_hp0:F0}->{_target.Health:F0} dead={_target.Dead} landed after {_t - wait:F2}s offGrid={_target.OffGrid} active={_target.gameObject.activeSelf} " +
                          $"moved={Vector3.Distance(_start, _target.BodyCenter):F2}m handSpeed={_grabber.Velocity.magnitude:F1}";
            Debug.Log("[MinionGrabTest] " + LastResult);
            _scenario = null;
        }
    }
}
#endif
