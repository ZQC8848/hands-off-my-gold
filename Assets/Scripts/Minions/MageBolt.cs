using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 法师发出的法术弹：一颗不透明的小球，追着目标飞过去，碰到就结算、崩出几块同色的小碎屑。
/// 不用粒子特效（法杖的火球特效在近处会铺满画面），不带刚体和碰撞体，用对象池。
/// </summary>
public class MageBolt : MonoBehaviour
{
    static readonly Stack<MageBolt> Pool = new();
    static Mesh s_Sphere;

    Minion _target;
    Vector3 _aim, _dir;
    float _speed, _life;
    System.Action<Minion, Vector3> _onHit;
    MeshRenderer _renderer;

    public static void Fire(Vector3 from, Minion target, Material material, float speed, System.Action<Minion, Vector3> onHit)
    {
        MageBolt b = null;
        while (Pool.Count > 0 && b == null)
            b = Pool.Pop();
        if (b == null)
        {
            if (s_Sphere == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                s_Sphere = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
            }
            var go = new GameObject("MageBolt");
            go.AddComponent<MeshFilter>().sharedMesh = s_Sphere;
            b = go.AddComponent<MageBolt>();
            b._renderer = go.AddComponent<MeshRenderer>();
            b._renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            b._renderer.receiveShadows = false;
        }
        if (material != null)
            b._renderer.sharedMaterial = material;
        b.transform.position = from;
        b.transform.localScale = Vector3.one * 0.05f;
        b._target = target;
        b._aim = Chest(target);
        b._dir = (b._aim - from).normalized;
        b._speed = speed;
        b._life = 0f;
        b._onHit = onHit;
        b.gameObject.SetActive(true);
    }

    static Vector3 Chest(Minion m) => m.transform.position + Vector3.up * (1.2f * m.transform.localScale.y);

    void Update()
    {
        float dt = Time.deltaTime;
        _life += dt;
        if (_target != null && _target.gameObject.activeInHierarchy && !_target.Dead)
            _aim = Chest(_target);   // 目标在动就一直追
        Vector3 to = _aim - transform.position;
        float dist = to.magnitude, step = _speed * dt;
        if (dist > 1e-4f)
            _dir = to / dist;
        // 一边飞一边忽大忽小，像一团能量
        transform.localScale = Vector3.one * (0.05f + 0.012f * Mathf.Sin(_life * 30f));
        if (dist <= step || _life > 3f)
        {
            transform.position = _aim;
            if (_life <= 3f)
            {
                WallChips.Burst(_aim, -_dir, _renderer.sharedMaterial, 5);
                _onHit?.Invoke(_target, _dir);
            }
            _onHit = null;
            _target = null;
            gameObject.SetActive(false);
            Pool.Push(this);
            return;
        }
        transform.position += _dir * step;
    }
}
