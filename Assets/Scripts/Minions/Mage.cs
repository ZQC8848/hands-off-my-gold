using UnityEngine;

public enum MageElement { Fire, Wind, Water, Earth }

/// <summary>
/// 雇佣兵·法师（友军，只在商店里买）：跟在矿车旁边走，每隔一阵朝附近的敌人发一枚法术弹。
/// 伤害是玩家火球的 0.25 倍，本事在元素附带的控制效果上（效果是原数值，不打折）：
///   火 持续燃烧；风 击退并吹倒（车上的直接吹下车）；水 减速；土 眩晕。
/// 只会用弹体（MageBolt），不占车上的乘客位，不会被法术、炸药打到。
/// </summary>
public class Mage : Minion
{
    [Header("法师")]
    public MageElement element;
    [Tooltip("多久发一枚（秒）、能打多远（米，水平距离）、弹体飞多快（米/秒）。")]
    public float castInterval = 2.5f, range = 3.5f, boltSpeed = 6f;
    [Tooltip("一枚弹体的伤害。玩家的火球按\"普通小偷（20 血）一发打倒\"校准，这里是它的 0.25 倍。")]
    public float damage = 5f;
    [Tooltip("火：每秒烧多少血、烧多久（秒）。")]
    public float burnDps = 2f, burnSeconds = 3f;
    [Tooltip("风：击退多远（米）、倒地多久（秒）。")]
    public float knockDistance = 1.5f, knockDown = 0.8f;
    [Tooltip("水：减速到原来的几成、持续多久（秒）。")]
    public float slowFactor = 0.5f, slowSeconds = 3f;
    [Tooltip("土：眩晕多久（秒）。")]
    public float stunSeconds = 1.5f;
    [Tooltip("跟车时站在矿车侧面多远（米）、走多快（米/秒）。")]
    public float followDistance = 0.7f, followSpeed = 1.3f;
    [Tooltip("飘在身边的元素球（弹体从这里发出去）和四种元素的材质（顺序：火、风、水、土）。")]
    public Renderer orb;
    public Material[] elementMaterials;

    public override bool Friendly => true;

    float _cast, _repath, _orbPhase;
    Vector3 _orbRest;
    bool _orbRestKnown;

    public override void Init(MinionDirector director, Vector2 position, float scale)
    {
        base.Init(director, position, scale);
        AllyLook.Apply(this);
        speed = followSpeed;
        _cast = Random.Range(0.5f, castInterval);
        _casting = false;
        _castTarget = null;
        TintHat();
        _repath = 0f;
        if (orb != null)
        {
            if (!_orbRestKnown) { _orbRest = orb.transform.localPosition; _orbRestKnown = true; }
            var m = Material;
            if (m != null) orb.sharedMaterial = m;
        }
        if (Face != null) Face.SetBase(MinionExpression.Angry);
    }

    /// <summary>四种法师的帽子主色：火红、风绿、水蓝、土黄。</summary>
    public static readonly Color[] HatColors =
    {
        new Color(0.90f, 0.22f, 0.12f), // Fire
        new Color(0.45f, 0.85f, 0.55f), // Wind
        new Color(0.15f, 0.45f, 0.95f), // Water
        new Color(0.72f, 0.50f, 0.22f), // Earth
    };
    /// <summary>帽带的装饰色（和主色拉开）：火配明黄、风配白、水配浅青、土配深绿。带扣统一用金色。</summary>
    public static readonly Color[] HatBandColors =
    {
        new Color(1.00f, 0.82f, 0.20f), // Fire
        new Color(0.97f, 0.97f, 0.92f), // Wind
        new Color(0.60f, 0.95f, 1.00f), // Water
        new Color(0.20f, 0.45f, 0.22f), // Earth
    };
    static readonly Color HatBuckle = new Color(0.95f, 0.75f, 0.25f);
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"), BaseMapId = Shader.PropertyToID("_BaseMap");
    static MaterialPropertyBlock s_HatBlock;
    static readonly Texture2D[] s_HatPalettes = new Texture2D[4];

    /// <summary>
    /// 女巫帽的网格只用到调色板贴图上的三个点：帽身 uv (0.67, 0.98)、帽带 (0.67, 0.58)、带扣 (0.08, 0.66)。
    /// 给每种元素做一张 4×4 的小贴图（不插值），这三个点分别落在格子 (2,3)、(2,2)、(0,2) 上。
    /// </summary>
    static Texture2D HatPalette(int element)
    {
        if (s_HatPalettes[element] != null)
            return s_HatPalettes[element];
        var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, name = "MageHatPalette" + element };
        var px = new Color[16];
        for (int i = 0; i < 16; i++) px[i] = HatColors[element];
        px[3 * 4 + 2] = HatColors[element];
        px[2 * 4 + 2] = HatBandColors[element];
        px[2 * 4 + 0] = HatBuckle;
        tex.SetPixels(px);
        tex.Apply();
        return s_HatPalettes[element] = tex;
    }

    /// <summary>帽子按元素换颜色：帽身用元素色，帽带用装饰色，带扣金色。</summary>
    void TintHat()
    {
        if ((int)element >= HatColors.Length)
            return;
        if (s_HatBlock == null) s_HatBlock = new MaterialPropertyBlock();
        foreach (var t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name != "witch hat")
                continue;
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
            {
                r.GetPropertyBlock(s_HatBlock);
                s_HatBlock.SetColor(BaseColorId, Color.white);
                s_HatBlock.SetTexture(BaseMapId, HatPalette((int)element));
                r.SetPropertyBlock(s_HatBlock);
            }
        }
    }

    Material Material => elementMaterials != null && (int)element < elementMaterials.Length ? elementMaterials[(int)element] : null;

    protected override void Tick(float dt)
    {
        // 元素球上下浮动
        if (orb != null)
        {
            _orbPhase += dt;
            orb.transform.localPosition = _orbRest + Vector3.up * (Mathf.Sin(_orbPhase * 2.4f) * 0.08f);
        }
        if (_casting)
        {
            CastTick(dt);
            return;
        }
        _cast -= dt;
        if (_cast <= 0f)
        {
            var target = PickTarget();
            if (target != null)
            {
                _cast = castInterval;
                BeginCast(target);
                return;
            }
            _cast = 0.3f; // 没有目标：过一会儿再看
        }
        Follow(dt);
    }

    // 施法动作：站住、转向目标、挥手（素材里的投掷动作），挥到一半法术球出手，做完再回去跟车
    [Tooltip("施法动作多长（秒）、开始后多久法术球出手。")]
    public float castSeconds = 0.6f, castRelease = 0.22f;
    bool _casting, _released;
    float _castTime;
    Minion _castTarget;

    void BeginCast(Minion target)
    {
        _casting = true;
        _released = false;
        _castTime = 0f;
        _castTarget = target;
        Stop();
        TurnTo(target);
        Play("Cast", 0.05f);
        if (Face != null) Face.Flash(MinionExpression.AngryShout, castSeconds);
    }

    void CastTick(float dt)
    {
        _castTime += dt;
        bool valid = _castTarget != null && !_castTarget.Dead && _castTarget.gameObject.activeInHierarchy;
        if (valid && !_released)
            TurnTo(_castTarget);
        if (!_released && _castTime >= castRelease)
        {
            _released = true;
            if (valid)
                Cast(_castTarget);
        }
        if (_castTime >= castSeconds)
        {
            _casting = false;
            _castTarget = null;
        }
    }

    void TurnTo(Minion target)
    {
        Vector3 to = target.transform.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude > 1e-6f)
            transform.rotation = Quaternion.LookRotation(to, Vector3.up);
    }

    // 被玩家打到：这次施法作废，起来之后脸色恢复
    protected override void OnHit(float damage) { _casting = false; _castTarget = null; }
    protected override void OnLanded() { if (Face != null) Face.SetBase(MinionExpression.Angry); }

    /// <summary>跟车：走到矿车侧面（两侧里近的、能站的一边），到了就站着。</summary>
    void Follow(float dt) => FollowWagonSide(dt, followDistance, followSpeed);

    /// <summary>
    /// 挑目标：射程内的敌人里，先打抱着金币逃跑的，再打车上的，最后打别的；同一档里挑最近的。
    /// 风法师把车上的排在最前（一下就能吹下车）。还在墙外的、被玩家抓着的不打。
    /// </summary>
    Minion PickTarget()
    {
        Minion best = null;
        float bestScore = float.MinValue;
        foreach (var m in Director.Active)
        {
            if (m == null || m.Friendly || m.Dead || m.Passing || m.Held)
                continue;
            float d = Vector2.Distance(m.Pos, Pos);
            if (d > range)
                continue;
            int rank = 1;
            if (m is Thief t)
            {
                bool onCart = t.Current == Thief.State.JumpOn || t.Current == Thief.State.OnCart;
                if (t.Carrying) rank = 3;
                else if (onCart) rank = 2;
                if (onCart && element == MageElement.Wind) rank = 4;
            }
            else if (m is Scavenger s && s.Carried > 0)
                rank = 3;
            float score = rank * 100f - d;
            if (score > bestScore) { bestScore = score; best = m; }
        }
        return best;
    }

    void Cast(Minion target)
    {
        Vector3 from = orb != null ? orb.transform.position : transform.position + Vector3.up * (1.6f * transform.localScale.y);
        Pop();
        Sfx.Play("mage_cast", from);
        MageBolt.Fire(from, target, Material, boltSpeed, OnBoltHit);
    }

    void OnBoltHit(Minion target, Vector3 direction)
    {
        if (target == null || target.Dead || Director == null)
            return;
        Vector3 local = Director.Room.InverseTransformDirection(direction);
        Vector2 away = new Vector2(local.x, local.z);
        Sfx.Play(element == MageElement.Fire ? "mage_hit_fire" : element == MageElement.Wind ? "mage_hit_wind"
            : element == MageElement.Water ? "mage_hit_water" : "mage_hit_earth", target.BodyCenter);
        switch (element)
        {
            case MageElement.Wind:
                target.Knockdown(damage, away, knockDistance, knockDown);
                break;
            case MageElement.Fire:
                target.ApplyHit(damage, away);
                target.Burn(burnDps, burnSeconds);
                break;
            case MageElement.Water:
                target.ApplyHit(damage, away);
                target.Slow(slowFactor, slowSeconds);
                break;
            case MageElement.Earth:
                target.ApplyHit(damage, away);
                target.Stun(stunSeconds);
                break;
        }
    }
}

/// <summary>友军的外观：身体统一换成蓝色，加透视描边（代替脚下光圈）。</summary>
public static class AllyLook
{
    public static readonly Color Blue = new Color(0.20f, 0.50f, 0.95f);
    static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
    static MaterialPropertyBlock s_Block;

    public static void Apply(Minion m)
    {
        foreach (var smr in m.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr.bones.Length == 0 || smr.name.StartsWith("Outline"))
                continue;
            if (s_Block == null) s_Block = new MaterialPropertyBlock();
            smr.GetPropertyBlock(s_Block, 0);
            s_Block.SetColor(BaseColor, Blue);
            smr.SetPropertyBlock(s_Block, 0); // 只改第 0 个材质（身体），脸不动
            break;
        }
        if (m.GetComponent<MinionOutline>() == null)
            m.gameObject.AddComponent<MinionOutline>();
    }
}
