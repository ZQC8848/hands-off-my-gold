using System.Collections;
using UnityEngine;

/// <summary>
/// 可被法术打碎的墙（破墙原型，基于 OpenFracture）。
///
/// 血量耗尽时调用 OpenFracture 的 Fracture.CauseFracture() 把网格切成碎块，然后从命中点给碎块一个爆开的速度，
/// 碎块在 fragmentLifetime 秒后缩小消失，避免场景里一直留着一堆刚体。
///
/// OpenFracture 自带的触发方式在这里都不用：Keyboard 触发用的是旧 Input Manager，本项目只启用了 Input System，
/// 会每帧报错；Collision/Trigger 触发要求 filterCollisionsByTag 为 true 才会生效，这里保持 false，
/// 只由法术伤害通过 ISpellDamageable 驱动破碎。
/// </summary>
[RequireComponent(typeof(Fracture))]
public class BreakableWall : MonoBehaviour, ISpellDamageable
{
    [Header("血量")]
    public int maxHealth = 60;

    [Header("破碎")]
    [Tooltip("切出的碎块数量。碎块都是带凸包碰撞体的刚体，数量直接决定物理和绘制开销。")]
    public int fragmentCount = 16;
    [Tooltip("异步切割：把切割计算分摊到多帧，避免破碎那一帧卡顿。")]
    public bool asynchronous = true;
    [Tooltip("切面材质，为空时沿用墙面材质。")]
    public Material insideMaterial;

    [Header("碎块")]
    [Tooltip("碎块从命中点向外飞散的速度（米/秒）。")]
    public float burstSpeed = 3.5f;
    public float fragmentLifetime = 4f;
    public float shrinkSeconds = 0.6f;

    int _health;
    bool _broken;
    Vector3 _lastHitPoint;
    Fracture _fracture;
    float _fractureStart;

    public int Health => _health;
    public bool IsBroken => _broken;

    void Awake()
    {
        _health = maxHealth;
        _fracture = GetComponent<Fracture>();

        // 墙本身不动，碎块由 OpenFracture 生成时自带非运动学刚体
        var rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;

        _fracture.triggerOptions ??= new TriggerOptions();
        _fracture.triggerOptions.triggerType = TriggerType.Collision;
        _fracture.triggerOptions.filterCollisionsByTag = false; // 关闭碰撞自动破碎，只由法术伤害触发

        _fracture.fractureOptions ??= new FractureOptions();
        _fracture.fractureOptions.fragmentCount = fragmentCount;
        _fracture.fractureOptions.asynchronous = asynchronous;
        _fracture.fractureOptions.insideMaterial = insideMaterial != null ? insideMaterial : GetComponent<MeshRenderer>().sharedMaterial;

        _fracture.refractureOptions ??= new RefractureOptions();
        _fracture.refractureOptions.enableRefracturing = false;

        _fracture.callbackOptions ??= new CallbackOptions();
        _fracture.callbackOptions.onCompleted ??= new UnityEngine.Events.UnityEvent();
        _fracture.callbackOptions.onCompleted.AddListener(OnFractureCompleted);
    }

    public void TakeSpellDamage(int damage, Vector3 point)
    {
        if (_broken) return;
        _health -= damage;
        _lastHitPoint = point;
        Debug.Log($"[BreakableWall] {name} 受到 {damage} 伤害，剩余 {_health}/{maxHealth}");
        if (_health > 0) return;

        _broken = true;
        Debug.Log($"[BreakableWall] {name} 破碎，碎块 {fragmentCount} 个，异步={asynchronous}");
        _fractureStart = Time.realtimeSinceStartup;
        _fracture.CauseFracture();
    }

    void OnFractureCompleted()
    {
        // OpenFracture 把碎块放在与墙同级的 "<墙名>Fragments" 物体下
        var root = FindFragmentRoot();
        Debug.Log($"[BreakableWall] {name} 切割完成，用时 {(Time.realtimeSinceStartup - _fractureStart) * 1000f:F0} ms，碎块 {(root != null ? root.childCount : 0)} 个");
        if (root == null)
        {
            Debug.LogWarning($"[BreakableWall] 找不到 {name}Fragments，碎块不会被清理");
            return;
        }

        foreach (var rb in root.GetComponentsInChildren<Rigidbody>())
        {
            var dir = rb.worldCenterOfMass - _lastHitPoint;
            if (dir.sqrMagnitude < 0.0001f) dir = -transform.forward;
            rb.linearVelocity = dir.normalized * burstSpeed + Random.insideUnitSphere * (burstSpeed * 0.3f);
            rb.angularVelocity = Random.insideUnitSphere * 4f;
        }

        // 墙已经被 OpenFracture 设成 inactive，协程要挂在碎块根节点上
        root.gameObject.AddComponent<FragmentCleanup>().Begin(fragmentLifetime, shrinkSeconds);
    }

    Transform FindFragmentRoot()
    {
        string rootName = $"{name}Fragments";
        if (transform.parent != null)
            return transform.parent.Find(rootName);
        var go = GameObject.Find(rootName);
        return go != null ? go.transform : null;
    }

    /// <summary>碎块存活一段时间后缩小并销毁。</summary>
    class FragmentCleanup : MonoBehaviour
    {
        public void Begin(float lifetime, float shrink) => StartCoroutine(Run(lifetime, shrink));

        IEnumerator Run(float lifetime, float shrink)
        {
            yield return new WaitForSeconds(lifetime);
            var parts = GetComponentsInChildren<Transform>();
            var start = new Vector3[parts.Length];
            for (int i = 0; i < parts.Length; i++) start[i] = parts[i].localScale;
            for (float t = 0; t < shrink; t += Time.deltaTime)
            {
                float k = 1f - t / shrink;
                for (int i = 1; i < parts.Length; i++) // 0 是根节点自己
                    if (parts[i] != null) parts[i].localScale = start[i] * k;
                yield return null;
            }
            Destroy(gameObject);
        }
    }
}
