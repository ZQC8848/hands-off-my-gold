using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;

/// <summary>
/// 商店里的一件商品（用户 2026-11-12 定的购买方式）：
///   商品罩在一个半透明的淡红色球里，外面缠着三圈锁链，朝着玩家的一面挂一把锁，锁上是价格（一枚金币加数字）。
///   没买的商品是淡红色描边。
///   手伸进球里**长握**（握键或扳机）holdSeconds 秒尝试购买。不管买不买得起都有尝试的过程：锁链收紧、抖动，手柄震动渐强。
///   成功：链环崩开飞散、球涨开消失，金币从矿车飞向商人的钱箱，商品交到玩家手里（雇佣兵直接下地自由行动）。
///   失败：锁链弹回，锁闪红光，锁上的数字换成还差多少（红色），商人难过；要松开手再握才能再试。
/// 没有购物车，没有结算的钟。
///
/// 这个类只管一件商品的样子、手的交互和动画；价格、钱包、交货在 <see cref="ShopGoods"/>。
/// 商品是雇佣兵（<see cref="spec"/>）或者法杖（<see cref="wand"/>）。买走之后这个位置空着，这一次逛商店不再上货
/// （用户 2026-11-12）；下一次传送门立起来时由 <see cref="ShopGoods"/> 重新上货（<see cref="Restock"/>）。
///
/// 画法：球、锁链、锁用 CallMeMerlin/ShopSeal（半透明，不受光照），和夜市别的东西一样跟着夜市的层走。
/// 描边是透视的（隔着东西也看得见），只能在默认层上画，而且只在玩家进了夜市之后显示。
/// </summary>
public class ShopItem : MonoBehaviour
{
    public ShopGoods goods;
    public MinionDirector.AllySpec spec;
    [Tooltip("不为空时这件商品是一根法杖（买下后这根杖归玩家，悬在球原来的位置）；为空时是雇佣兵（spec）。")]
    public Wand wand;
    [Tooltip("不为空时这件商品是墙壁修复枪（买下后悬在球原来的位置）。")]
    public RepairGun gun;
    [Tooltip("不为空时这件商品是石之锤。")]
    public StoneHammer hammer;
    [Tooltip("不为空时这件商品是雷电弓。")]
    public ThunderBow bow;
    [Tooltip("不为空时这件商品是激光墨镜。")]
    public LaserVisor visor;
    [Tooltip("不为空时这件商品是金币磁铁。")]
    public CoinMagnet magnet;
    [Tooltip("固定价格（测试用的商品）；小于 0 表示按货架的规则定价。")]
    public int fixedPrice = -1;
    [Tooltip("球的半径（米）。")]
    public float radius = 0.2f;
    [Tooltip("长握多久算一次购买（秒）。")]
    public float holdSeconds = 0.6f;
    public enum Phase { Sealed, Bought, Failed, Restocking, Sold }
    public Phase Current { get; private set; }
    /// <summary>长握的进度 0–1。</summary>
    public float Progress { get; private set; }
    /// <summary>锁上现在显示的数字。</summary>
    public int ShownNumber { get; private set; }
    /// <summary>球心（世界坐标）。</summary>
    public Vector3 Center => transform.TransformPoint(_center);

    public static readonly Color PaleRed = new Color(1f, 0.55f, 0.55f, 1f);

    struct Chunk
    {
        public Transform t;
        public Vector3 restPosition, velocity, spin;
    }

    Vector3 _center;
    GameObject _display;
    Transform _seal, _chain, _lock, _sphere;
    MeshRenderer _digits;
    Mesh _digitMesh;
    Material _sphereMat, _chainMat, _lockMat;
    readonly List<Chunk> _chunks = new();
    float _time;
    bool _mustRelease, _hover, _delivered, _lastInside;
    int _syncOutline;
    float _shakeSeed;

    static readonly int ColorId = Shader.PropertyToID("_Color"), RimId = Shader.PropertyToID("_RimColor");
    static readonly int FlashId = Shader.PropertyToID("_Flash"), AlphaId = Shader.PropertyToID("_Alpha");

    // ---------------------------------------------------------------- 搭建

    public void Build()
    {
        _center = new Vector3(0f, radius * 0.92f, 0f);
        _shakeSeed = Random.value * 100f;
        _display = magnet != null ? goods.MakeMagnetDisplay(magnet, transform, _center)
                 : visor != null ? goods.MakeVisorDisplay(visor, transform, _center)
                 : bow != null ? goods.MakeBowDisplay(bow, transform, _center)
                 : hammer != null ? goods.MakeHammerDisplay(hammer, transform, _center)
                 : gun != null ? goods.MakeGunDisplay(gun, transform, _center)
                 : wand != null ? goods.MakeWandDisplay(wand, transform, _center) : goods.MakeDisplay(spec, transform);

        _seal = new GameObject("Seal").transform;
        _seal.SetParent(transform, false);
        _seal.localPosition = _center;

        _sphereMat = SealMaterial(new Color(1f, 0.45f, 0.45f, 0.20f), new Color(1f, 0.78f, 0.78f, 0.85f), 3000);
        _chainMat = SealMaterial(new Color(0.78f, 0.22f, 0.26f, 0.62f), new Color(1f, 0.62f, 0.62f, 0.75f), 3001);
        _lockMat = SealMaterial(new Color(0.62f, 0.15f, 0.20f, 0.78f), new Color(1f, 0.55f, 0.55f, 0.7f), 3002);

        _sphere = Add("Sphere", SphereMesh(), _sphereMat, _seal).transform;
        _sphere.localScale = Vector3.one * radius;

        BuildChain();
        BuildLock();
        Reseal(false);
    }

    Material SealMaterial(Color color, Color rim, int queue)
    {
        var m = new Material(goods.market.sealMaterial) { renderQueue = queue };
        m.SetColor(ColorId, color);
        m.SetColor(RimId, rim);
        return m;
    }

    static GameObject Add(string name, Mesh mesh, Material material, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    /// <summary>
    /// 三圈锁链：一圈横着，两圈斜着交叉。每个链环是一个小圆环，相邻的互相垂直。
    /// 每圈切成六段，每段一个物体（崩开时一段一段飞出去，不用一个环一个物体）。
    /// </summary>
    void BuildChain()
    {
        _chain = new GameObject("Chain").transform;
        _chain.SetParent(_seal, false);
        float s = radius / 0.2f;
        float major = 0.021f * s, minor = 0.006f * s, ring = radius * 1.04f;
        int links = Mathf.Max(12, Mathf.RoundToInt(2f * Mathf.PI * ring / (major * 1.55f) / 6f) * 6);
        var loops = new[] { Quaternion.identity, Quaternion.Euler(58f, 0f, 20f), Quaternion.Euler(-58f, 0f, -20f) };
        const int pieces = 6;
        foreach (var loop in loops)
        {
            for (int p = 0; p < pieces; p++)
            {
                float mid = (p + 0.5f) / pieces * Mathf.PI * 2f;
                Vector3 pivot = loop * new Vector3(Mathf.Cos(mid), 0f, Mathf.Sin(mid)) * ring;
                var b = new MeshBuilder { Transform = Matrix4x4.Translate(-pivot) };
                for (int i = p * links / pieces; i < (p + 1) * links / pieces; i++)
                {
                    float a = (i + 0.5f) / links * Mathf.PI * 2f;
                    Vector3 radial = loop * new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vector3 axis = i % 2 == 0 ? radial : loop * Vector3.up;
                    b.AddTorus(radial * ring, axis, major, minor, 6, 4, TrainColor.Iron);
                }
                var mesh = new Mesh { name = "ChainPiece" };
                b.WriteTo(mesh);
                var go = Add("ChainPiece", mesh, _chainMat, _chain);
                go.transform.localPosition = pivot;
                _chunks.Add(new Chunk { t = go.transform, restPosition = pivot });
            }
        }
    }

    /// <summary>锁：挂在球朝着玩家的一面、偏下的位置。锁身和锁梁是半透明的，上面的金币和数字是不透明的亮色。</summary>
    void BuildLock()
    {
        _lock = new GameObject("Lock").transform;
        _lock.SetParent(_seal, false);
        float s = radius / 0.2f;
        var b = new MeshBuilder();
        Vector3 at = new Vector3(0f, -radius * 0.28f, radius * 1.08f);
        b.AddBox(at, new Vector3(0.125f, 0.078f, 0.03f) * s, TrainColor.Iron);
        b.AddTorus(at + Vector3.up * 0.045f * s, Vector3.forward, 0.03f * s, 0.008f * s, 8, 4, TrainColor.Iron);
        var mesh = new Mesh { name = "Lock" };
        b.WriteTo(mesh);
        Add("Body", mesh, _lockMat, _lock);
        _digitMesh = new Mesh { name = "LockDigits" };
        _digitMesh.MarkDynamic();
        var d = Add("Digits", _digitMesh, goods.market.glowBodyMaterial, _lock);
        d.transform.localPosition = at + Vector3.forward * 0.017f * s;
        d.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // 锁的正面朝 +z，从正面看过来 x 是反的：数字转半圈才是正的
        d.transform.localScale = Vector3.one * s;
        _digits = d.GetComponent<MeshRenderer>();
    }

    /// <summary>锁上的字：一枚金币加价格；shortfall 为真时是红色的"还差多少"（前面一个减号，没有金币）。</summary>
    void SetNumber(int number, bool shortfall)
    {
        ShownNumber = number;
        var b = new MeshBuilder();
        ShopDigits.Number(b, number, !shortfall, shortfall, shortfall ? TrainColor.Cloth : TrainColor.White, 0.108f);
        b.WriteTo(_digitMesh);
    }

    static Mesh s_Sphere;

    /// <summary>半径 1 的球（经纬线，法线平滑）。</summary>
    static Mesh SphereMesh()
    {
        if (s_Sphere != null)
            return s_Sphere;
        const int lon = 20, lat = 12;
        var v = new List<Vector3>();
        var tris = new List<int>();
        for (int j = 0; j <= lat; j++)
        {
            float phi = Mathf.PI * j / lat;
            for (int i = 0; i <= lon; i++)
            {
                float th = 2f * Mathf.PI * i / lon;
                v.Add(new Vector3(Mathf.Sin(phi) * Mathf.Cos(th), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(th)));
            }
        }
        for (int j = 0; j < lat; j++)
            for (int i = 0; i < lon; i++)
            {
                int a = j * (lon + 1) + i, c = a + lon + 1;
                tris.Add(a); tris.Add(a + 1); tris.Add(c);
                tris.Add(a + 1); tris.Add(c + 1); tris.Add(c);
            }
        s_Sphere = new Mesh { name = "SealSphere" };
        s_Sphere.SetVertices(v);
        s_Sphere.SetNormals(v);
        s_Sphere.SetTriangles(tris, 0);
        return s_Sphere;
    }

    void OnDestroy()
    {
        if (_sphereMat != null) Destroy(_sphereMat);
        if (_chainMat != null) Destroy(_chainMat);
        if (_lockMat != null) Destroy(_lockMat);
        if (_digitMesh != null) Destroy(_digitMesh);
    }

    // ---------------------------------------------------------------- 状态

    /// <summary>新的一次逛商店：重新上货（价格按这一次的算）。</summary>
    public void Restock() => Reseal(false);

    /// <summary>夜市的显示方式变了（夜市会把下面所有东西的层重设一遍）：描边要重新放回默认层。</summary>
    public void OnViewChanged() => _syncOutline = 3;

    /// <summary>重新封好：锁链、球、锁回到原位，摆上新的商品。</summary>
    void Reseal(bool animate)
    {
        Current = animate ? Phase.Restocking : Phase.Sealed;
        _time = 0f;
        Progress = 0f;
        _delivered = false;
        _mustRelease = animate; // 刚买完重新上货：手还握着的话要先松开
        for (int i = 0; i < _chunks.Count; i++)
        {
            var c = _chunks[i];
            c.t.localPosition = c.restPosition;
            c.t.localRotation = Quaternion.identity;
            c.velocity = c.spin = Vector3.zero;
            _chunks[i] = c;
        }
        _chain.localScale = Vector3.one;
        _chain.localRotation = Quaternion.identity;
        _sphere.localScale = Vector3.one * radius;
        foreach (var m in new[] { _sphereMat, _chainMat, _lockMat })
        {
            m.SetFloat(AlphaId, 1f);
            m.SetColor(FlashId, Color.clear);
        }
        _seal.gameObject.SetActive(true);
        _seal.localScale = Vector3.one * (animate ? 0.01f : 1f);
        _digits.enabled = true;
        if (_display != null) _display.SetActive(true);
        SetNumber(goods.PriceOf(this), false);
        _syncOutline = 3;
    }

    /// <summary>描边：只在玩家进了夜市、商品摆着的时候显示，并且放在默认层上（夜市的层有自己的模板规则，描边在上面画不对）。</summary>
    void SyncOutline(bool inside)
    {
        if (_display == null)
            return;
        bool show = inside && _display.activeSelf;
        foreach (var t in _display.GetComponentsInChildren<Transform>(true))
            if (t.name == "OutlineMask" || t.name == "OutlineEdge" || t.name == "OutlineClear")
            {
                t.gameObject.layer = 0;
                if (t.gameObject.activeSelf != show)
                    t.gameObject.SetActive(show);
            }
    }

    void Update()
    {
        if (goods == null || goods.market == null)
            return;
        bool inside = goods.market.Inside;
        if (inside != _lastInside || _syncOutline > 0)
        {
            _lastInside = inside;
            if (_syncOutline > 0) _syncOutline--;
            SyncOutline(inside);
        }
        if (!inside)
        {
            Progress = 0f;
            return;
        }
        float dt = Time.deltaTime;
        _time += dt;
        FaceLock();
        switch (Current)
        {
            case Phase.Sealed: SealedTick(dt); break;
            case Phase.Bought: BoughtTick(dt); break;
            case Phase.Failed: FailedTick(); break;
            case Phase.Restocking:
                float k = Mathf.Clamp01(_time / 0.3f);
                _seal.localScale = Vector3.one * Mathf.LerpUnclamped(0.01f, 1f, 1f - (1f - k) * (1f - k) + Mathf.Sin(k * Mathf.PI) * 0.12f);
                if (k >= 1f) { _seal.localScale = Vector3.one; Current = Phase.Sealed; }
                break;
        }
    }

    /// <summary>锁水平转向玩家的头。</summary>
    void FaceLock()
    {
        var cam = Camera.main;
        if (cam == null)
            return;
        Vector3 to = transform.InverseTransformPoint(cam.transform.position) - _center;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-4f)
            return;
        var want = Quaternion.LookRotation(to.normalized, Vector3.up);
        _lock.localRotation = Quaternion.Slerp(_lock.localRotation, want, 1f - Mathf.Exp(-8f * Time.deltaTime));
    }

    // ---------------------------------------------------------------- 长握

    void SealedTick(float dt)
    {
        Vector3 center = Center;
        float reach = radius + 0.03f;
        bool near = false, pressing = false;
        ControllerHand nearHand = null, pressHand = null;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            var hand = ControllerHand.Get(left);
            var s = hand.Read();
            if (!s.tracked)
                continue;
            Vector3 palm = s.position + s.rotation * new Vector3(0f, 0f, 0.04f);
            if ((palm - center).sqrMagnitude > reach * reach)
                continue;
            near = true;
            nearHand = hand;
            // 握着法杖或者捏着金币的手不算（它的握键、扳机有别的用处）
            if (Wand.HeldIn(left) != null || HandTools.Holding(left) || CoinGrabber.IsHolding(left ? Handedness.Left : Handedness.Right))
                continue;
            if (s.gripDown || s.triggerDown)
            {
                pressing = true;
                pressHand = hand;
            }
        }
        if (_mustRelease)
        {
            if (!pressing) _mustRelease = false;
            pressing = false;
        }
        if (near && !_hover && nearHand != null)
        {
            nearHand.Haptic(0.15f, 0.02f);
            Sfx.Play("item_hover", transform.position);
        }
        _hover = near;

        if (pressing && !_wasPressing)
            Sfx.Play("chain_tighten", transform.position);
        else if (!pressing && _wasPressing && Progress > 0.15f && Current == Phase.Sealed)
            Sfx.Play("chain_slack", transform.position);
        _wasPressing = pressing;
        if (pressing)
        {
            Progress += dt / Mathf.Max(0.05f, holdSeconds);
            pressHand.Haptic(Mathf.Lerp(0.08f, 0.65f, Progress), 0.03f);
            if (Progress >= 1f)
            {
                Attempt(pressHand);
                return;
            }
        }
        else
            Progress = Mathf.Max(0f, Progress - dt * 4f);

        // 锁链越握越紧、越抖越厉害；球跟着亮起来
        float p = Progress * Progress * (3f - 2f * Progress);
        float tt = Time.time * 38f + _shakeSeed;
        // 球、锁链、锁一起收紧（用户 2026-11-12：只有锁链缩不明显）
        _seal.localScale = Vector3.one * (1f - 0.14f * p);
        _chain.localScale = Vector3.one * (1f - 0.05f * p);
        _chain.localRotation = Quaternion.Euler(Mathf.Sin(tt) * 2.2f * p, Mathf.Sin(tt * 1.31f + 1f) * 2.2f * p, Mathf.Sin(tt * 0.83f + 2f) * 2.2f * p);
        _sphereMat.SetColor(FlashId, new Color(1f, 0.85f, 0.8f, (near ? 0.06f : 0f) + 0.22f * p));
    }

    /// <summary>握满了：付得起就买下，付不起就失败。测试也直接调。</summary>
    bool _wasPressing;

    public void Attempt(ControllerHand hand)
    {
        if (Current != Phase.Sealed)
            return;
        int price = goods.PriceOf(this);
        _time = 0f;
        Progress = 0f;
        if (goods.TryPay(this, price))
        {
            Current = Phase.Bought;
            hand?.Haptic(1f, 0.12f);
            Sfx.Play("purchase_ok", transform.position);
            _digits.enabled = false;
            for (int i = 0; i < _chunks.Count; i++)
            {
                var c = _chunks[i];
                Vector3 outward = c.restPosition.normalized;
                c.velocity = outward * Random.Range(0.9f, 1.6f) + Vector3.up * Random.Range(0.4f, 1.1f) + Random.insideUnitSphere * 0.3f;
                c.spin = Random.insideUnitSphere * 540f;
                _chunks[i] = c;
            }
            goods.OnBought(this);
        }
        else
        {
            Current = Phase.Failed;
            _mustRelease = true;
            hand?.Haptic(0.8f, 0.06f);
            Sfx.Play("purchase_refused", transform.position);
            SetNumber(price - goods.Wallet, true);
            goods.OnRefused(this);
        }
    }

    /// <summary>买下了：链环崩开飞散、淡出，球涨开消失；过一小会儿交货；再过一会儿重新上货。</summary>
    void BoughtTick(float dt)
    {
        _chain.localScale = Vector3.one;
        _chain.localRotation = Quaternion.identity;
        for (int i = 0; i < _chunks.Count; i++)
        {
            var c = _chunks[i];
            c.velocity += Vector3.down * 4.5f * dt;
            c.t.localPosition += c.velocity * dt;
            c.t.localRotation = Quaternion.Euler(c.spin * dt) * c.t.localRotation;
            _chunks[i] = c;
        }
        float fade = Mathf.Clamp01(1f - _time / 0.7f);
        _chainMat.SetFloat(AlphaId, fade);
        _lockMat.SetFloat(AlphaId, fade);
        _seal.localScale = Vector3.one;
        float pop = Mathf.Clamp01(_time / 0.25f);
        _sphere.localScale = Vector3.one * radius * (1f + 0.5f * pop);
        _sphereMat.SetFloat(AlphaId, 1f - pop);
        _sphereMat.SetColor(FlashId, new Color(1f, 0.9f, 0.6f, 0.5f * (1f - pop)));
        if (!_delivered && _time >= 0.25f)
        {
            _delivered = true;
            Sfx.Play("tool_appear", transform.position);
            if (_display != null) _display.SetActive(false);
            SyncOutline(true);
            goods.Deliver(this);
        }
        if (_time >= 0.7f && _seal.gameObject.activeSelf)
            _seal.gameObject.SetActive(false);
        if (_time >= 0.8f)
            Current = Phase.Sold;   // 这一次逛商店不再上货
    }

    /// <summary>买不起：锁链弹回去（带一点回弹），锁闪红光；结束后锁上的数字变回价格。</summary>
    void FailedTick()
    {
        const float length = 1.6f;
        float k = Mathf.Clamp01(_time / length);
        float spring = Mathf.Exp(-7f * _time) * Mathf.Cos(_time * 34f);
        _seal.localScale = Vector3.one * (1f - 0.14f * spring);
        _chain.localScale = Vector3.one * (1f - 0.05f * spring);
        _chain.localRotation = Quaternion.Euler(0f, spring * 6f, spring * 3f);
        _lockMat.SetColor(FlashId, new Color(1f, 0.08f, 0.08f, Mathf.Abs(Mathf.Sin(_time * 16f)) * (1f - k) * 0.9f));
        _sphereMat.SetColor(FlashId, new Color(1f, 0.1f, 0.1f, 0.18f * (1f - k)));
        if (k >= 1f)
        {
            _lockMat.SetColor(FlashId, Color.clear);
            _sphereMat.SetColor(FlashId, Color.clear);
            _seal.localScale = Vector3.one;
            _chain.localScale = Vector3.one;
            _chain.localRotation = Quaternion.identity;
            Current = Phase.Sealed;
            SetNumber(goods.PriceOf(this), false);
        }
    }
}
