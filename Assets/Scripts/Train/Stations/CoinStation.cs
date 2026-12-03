using System.Collections;
using UnityEngine;

/// <summary>
/// 装金币站的动作：矿车停到桶下后调用 <see cref="Pour"/>，桶和拉杆一起翻过去，金币从桶口一枚枚抛进车斗，再翻回来。
/// 模型来自 Assets/Train/Models/CoinStation.fbx：Bucket 的原点在转轴上（绕局部 X 轴转），
/// Bucket/CoinSpawn 是桶口中心，Lever 的原点在拉杆转轴上。
///
/// 金币是单独的实例（<see cref="Coin"/>，从对象池取）。每枚按抛物线瞄准车斗开口里的一个随机点；
/// 有 missChance 的概率瞄到车沿附近，会被车沿弹出去或者直接落到地上，所以大部分能装上、少数撒在外面。
/// </summary>
public class CoinStation : MonoBehaviour
{
    public Transform bucket, lever, spawn;
    public Material coinMaterial;

    [Header("倒金币")]
    [Min(1)] public int coinsPerPour = 20;
    [Tooltip("瞄到车沿附近（可能撒出去）的比例。")]
    [Range(0f, 1f)] public float missChance = 0.15f;
    [Tooltip("桶翻过去的角度（度，绕转轴）。超过约 115° 会碰到横梁。")]
    public float tipAngle = -110f;
    public float leverAngle = -50f;
    public float tipTime = 0.7f, pourTime = 1.6f, returnTime = 0.9f;

    Quaternion _bucketRest, _leverRest;
    // 最近抛出的几枚金币：新金币和它们互相不碰撞（刚生成时挨得很近，碰撞会把金币炸飞）
    readonly System.Collections.Generic.Queue<Collider> _recent = new();
    bool _busy;

    /// <summary>一次倒金币从开始到桶回正的总时长（秒）。</summary>
    public float Duration => tipTime + pourTime + returnTime;
    public bool Busy => _busy;

    /// <summary>从实例化的模型里找到各个部件。</summary>
    public void Bind(Material material)
    {
        bucket = FindDeep(transform, "Bucket");
        lever = FindDeep(transform, "Lever");
        spawn = FindDeep(transform, "CoinSpawn");
        coinMaterial = material;
        if (bucket != null) _bucketRest = bucket.localRotation;
        if (lever != null) _leverRest = lever.localRotation;
        BuildFill();
    }

    Transform _fill;

    /// <summary>
    /// 桶里的金币（用户 2026-11-12）：装金币之前能看到桶里堆满了金币，倒的时候跟着变少，倒完就没了。
    /// 一块垫底的金色圆饼加上面散着的十几枚金币，挂在桶上跟着桶翻。大小按桶的包围盒估。
    /// </summary>
    void BuildFill()
    {
        if (bucket == null || coinMaterial == null)
            return;
        var bounds = new Bounds(bucket.position, Vector3.zero);
        bool any = false;
        foreach (var r in bucket.GetComponentsInChildren<Renderer>())
        {
            if (any) bounds.Encapsulate(r.bounds); else bounds = r.bounds;
            any = true;
        }
        if (!any)
            return;
        float radius = Mathf.Min(bounds.size.x, bounds.size.z) * 0.5f * 0.6f;   // 包围盒带着提手和转轴，桶口比它小
        Vector3 mouth = spawn != null ? spawn.position : new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        mouth.x = bounds.center.x;
        mouth.z = bounds.center.z;
        mouth.y = Mathf.Min(mouth.y, bounds.max.y) - 0.035f;
        var b = new MeshBuilder();
        b.AddCylinder(Vector3.zero, Vector3.up, radius, 0.03f, 12, TrainColor.DarkGold);
        var rng = new System.Random(GetInstanceID());
        float R() => (float)rng.NextDouble();
        const float coinRadius = 0.042f, coinThickness = 0.016f;
        for (int i = 0; i < 16; i++)
        {
            float a = R() * Mathf.PI * 2f, d = Mathf.Sqrt(R()) * Mathf.Max(0.01f, radius - coinRadius * 0.8f);
            // 中间高、边上低，堆成一个小丘
            float h = 0.02f + (1f - d / radius) * 0.05f + R() * 0.01f;
            Vector3 axis = (Vector3.up + new Vector3(R() - 0.5f, 0f, R() - 0.5f) * 0.9f).normalized;
            b.AddCylinder(new Vector3(Mathf.Cos(a) * d, h, Mathf.Sin(a) * d), axis, coinRadius, coinThickness, 10, i % 3 == 0 ? TrainColor.DarkGold : TrainColor.Gold);
        }
        var mesh = new Mesh { name = "BucketCoins" };
        b.WriteTo(mesh);
        var go = new GameObject("BucketCoins");
        _fill = go.transform;
        _fill.SetParent(bucket, true);
        _fill.SetPositionAndRotation(mouth, Quaternion.identity);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = coinMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        _fillScale = _fill.localScale;
    }

    Vector3 _fillScale;

    /// <summary>桶里还剩多少金币（0–1）：跟着倒出去的数量变少，倒完就不显示了。</summary>
    void SetFill(float left)
    {
        if (_fill == null)
            return;
        bool on = left > 0.02f;
        if (_fill.gameObject.activeSelf != on)
            _fill.gameObject.SetActive(on);
        if (on)
            _fill.localScale = new Vector3(_fillScale.x * (0.55f + 0.45f * left), _fillScale.y * left, _fillScale.z * (0.55f + 0.45f * left));
    }

    static Transform FindDeep(Transform t, string name)
    {
        foreach (var c in t.GetComponentsInChildren<Transform>(true))
            if (c.name == name)
                return c;
        return null;
    }

    public void Pour(MineWagonGenerator wagon, float floorY)
    {
        if (!_busy && bucket != null)
            StartCoroutine(PourRoutine(wagon, floorY));
    }

    IEnumerator PourRoutine(MineWagonGenerator wagon, float floorY)
    {
        _busy = true;
        // 1. 翻过去
        Sfx.Play("bucket_tip", bucket.position);
        for (float t = 0f; t < tipTime; t += Time.deltaTime)
        {
            SetTip(Ease(t / tipTime), 0f);
            yield return null;
        }
        SetTip(1f, 0f);

        // 2. 倒：均匀地一枚枚抛出，桶轻轻晃
        float interval = pourTime / coinsPerPour, next = 0f;
        int thrown = 0;
        Sfx.Play("coin_pour", bucket.position);
        for (float t = 0f; t < pourTime; t += Time.deltaTime)
        {
            SetTip(1f, Mathf.Sin(t * 18f) * 3f);
            while (thrown < coinsPerPour && t >= next)
            {
                Throw(wagon, floorY);
                thrown++;
                next += interval;
            }
            SetFill(1f - (float)thrown / coinsPerPour);
            yield return null;
        }
        while (thrown < coinsPerPour)
        {
            Throw(wagon, floorY);
            thrown++;
        }
        SetFill(0f);

        // 3. 翻回来
        Sfx.Play("bucket_return", bucket.position);
        for (float t = 0f; t < returnTime; t += Time.deltaTime)
        {
            SetTip(1f - Ease(t / returnTime), 0f);
            yield return null;
        }
        SetTip(0f, 0f);
        _busy = false;
    }

    void SetTip(float k, float wobble)
    {
        bucket.localRotation = _bucketRest * Quaternion.Euler(tipAngle * k + wobble, 0f, 0f);
        if (lever != null)
            lever.localRotation = _leverRest * Quaternion.Euler(leverAngle * k, 0f, 0f);
    }

    static float Ease(float x) => x * x * (3f - 2f * x);

    void Throw(MineWagonGenerator wagon, float floorY)
    {
        Vector3 p0 = (spawn != null ? spawn.position : bucket.position) + Random.insideUnitSphere * 0.03f;
        bool miss = Random.value < missChance;
        float u, v;
        if (miss)
        {
            // 瞄到车沿上或稍外一点
            u = Random.Range(0.85f, 1.5f) * (Random.value < 0.5f ? -1f : 1f);
            v = Random.Range(-1.3f, 1.3f);
            if (Random.value < 0.5f) { float tmp = u; u = v * 0.8f; v = tmp; }
        }
        else
        {
            u = Random.Range(-0.75f, 0.75f);
            v = Random.Range(-0.75f, 0.75f);
        }
        Vector3 target = wagon.BinOpeningPoint(Mathf.Clamp(u, -1f, 1f), Mathf.Clamp(v, -1f, 1f), wagon.wallHeight * 0.4f);
        if (Mathf.Abs(u) > 1f || Mathf.Abs(v) > 1f)
            target += wagon.transform.right * (Mathf.Max(Mathf.Abs(u) - 1f, 0f) * Mathf.Sign(u) * 0.3f)
                    + wagon.transform.forward * (Mathf.Max(Mathf.Abs(v) - 1f, 0f) * Mathf.Sign(v) * 0.3f);

        // 抛物线：按落差算飞行时间，再反推初速度
        Vector3 g = Physics.gravity;
        float drop = Mathf.Max(p0.y - target.y, 0.05f);
        // 飞行时间比自由落体短，金币带着向下的初速度离开桶口，前后两枚之间自然拉开距离
        float T = Mathf.Sqrt(2f * drop / -g.y) * 0.6f;
        Vector3 vel = (target - p0) / T - 0.5f * g * T;
        var rot = Random.rotation;
        var spin = Random.insideUnitSphere * 12f;
        var coin = Coin.Get(coinMaterial);
        coin.AimedAtRim = miss;
        coin.Launch(p0, rot, vel, spin, floorY - 1.5f);
        var col = coin.GetComponent<Collider>();
        foreach (var other in _recent)
            if (other != null)
                Physics.IgnoreCollision(col, other);
        _recent.Enqueue(col);
        while (_recent.Count > 4)
            _recent.Dequeue();
    }
}
