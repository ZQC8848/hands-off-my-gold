using UnityEngine;

/// <summary>
/// 等 delay 秒后从 0 弹到正常大小（略带过冲），和铁轨一节节长出来是同一种弹法（用户 2026-11-23：
/// 铁轨长到金币站、终点门架的位置时，它们也跟着弹出来）。弹完自己删掉这个组件。
/// </summary>
public class PopIn : MonoBehaviour
{
    public float delay, seconds = 0.4f;
    float _start;
    Vector3 _scale;

    public static void Add(GameObject go, float delay)
    {
        var p = go.AddComponent<PopIn>();
        p.delay = delay;
        p._scale = go.transform.localScale;
        p._start = Time.time + delay;
        go.transform.localScale = Vector3.zero;
    }

    bool _sounded;

    void Update()
    {
        float tau = Time.time - _start;
        if (tau < 0f)
            return;
        if (!_sounded)
        {
            _sounded = true;
            Sfx.Play("station_pop_in", transform.position);
        }
        float k = Mathf.Clamp01(tau / Mathf.Max(0.01f, seconds));
        float e = 1f - (1f - k) * (1f - k);
        transform.localScale = _scale * (e + Mathf.Sin(k * Mathf.PI) * 0.18f);
        if (k >= 1f)
        {
            transform.localScale = _scale;
            Destroy(this);
        }
    }
}
