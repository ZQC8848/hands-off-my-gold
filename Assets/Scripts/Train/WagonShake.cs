using UnityEngine;

/// <summary>
/// 矿车被砸得一晃（大块头落在车上时）：在列车把车厢摆到轨道上之后，再叠加一个很快衰减的左右摇晃。
/// 执行顺序排在最后，所以不会被 TrackRunner 覆盖；每帧先撤掉上一帧加的摇晃再加新的，不会累积。
/// </summary>
[DefaultExecutionOrder(10000)]
public class WagonShake : MonoBehaviour
{
    [Tooltip("最大摇晃角度（度）、摇晃的频率（次/秒）和持续时间（秒）。")]
    public float angle = 9f, frequency = 9f, duration = 0.5f;

    float _t = -1f;
    Quaternion _applied = Quaternion.identity, _lastSet = Quaternion.identity;

    public void Kick()
    {
        _t = 0f;
        Sfx.Play("wagon_rattle", transform.position);
    }

    void LateUpdate()
    {
        // 车厢如果还是上一帧我们摆的朝向（没被列车重新摆过，比如停站时），先把上一帧加的摇晃撤掉
        if (Quaternion.Angle(transform.localRotation, _lastSet) < 0.01f)
            transform.localRotation = transform.localRotation * Quaternion.Inverse(_applied);
        _applied = Quaternion.identity;
        if (_t < 0f)
            return;
        _t += Time.deltaTime;
        if (_t >= duration)
        {
            _t = -1f;
            return;
        }
        float k = 1f - _t / duration;
        _applied = Quaternion.Euler(0f, 0f, Mathf.Sin(_t * frequency * Mathf.PI * 2f) * angle * k * k);
        transform.localRotation = transform.localRotation * _applied;
        _lastSet = transform.localRotation;
    }
}
