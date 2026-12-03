using UnityEngine;

/// <summary>缩小到 0 然后销毁自己（拆掉的车站、门架）。碰撞体马上关掉。</summary>
public class ShrinkAway : MonoBehaviour
{
    public float seconds = 0.35f;
    float _t;
    Vector3 _scale;

    void Start()
    {
        _scale = transform.localScale;
        Sfx.Play("station_shrink", transform.position);
        foreach (var c in GetComponentsInChildren<Collider>())
            c.enabled = false;
    }

    void Update()
    {
        _t += Time.deltaTime / Mathf.Max(0.01f, seconds);
        float k = Mathf.Clamp01(_t);
        transform.localScale = _scale * (1f - k * k);
        if (k >= 1f)
            Destroy(gameObject);
    }
}
