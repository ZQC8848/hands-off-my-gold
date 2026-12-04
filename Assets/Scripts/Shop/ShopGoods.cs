using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 商店的货架：把商品摆到夜市的柜台上，管价格、钱包和交货。一件商品的样子和交互在 <see cref="ShopItem"/>。
///
/// 卖的东西：
///   雇佣兵（火法师、收集者、冲锋手各一个位置）：不设上限，每个都是 basePrice（2026-12-03 起不再按已雇人数翻倍）
///   法杖：玩家还没有的杖（现在是风杖）各一个位置，固定价格 wandPrice；买下后杖悬在球原来的位置，以后一直是玩家的。
/// 一次逛商店（传送门立起来到收起来）之内（用户 2026-11-12）：
///   价格不变 —— 雇佣兵的价格按传送门立起来那一刻已经雇的人数算，这一次买了几个都不涨，下一次才涨；
///   买走的位置空着，不再上货；下一次传送门立起来时全部重新上货（已经归玩家的法杖除外）。
/// 买下的雇佣兵直接出现在球里（站在柜台上），自己跳下来自由行动，以后每一局都跟着矿车。
/// 钱包就是矿车里的金币（最小接法：还没有结算和单独的钱包）：买东西直接从矿车里扣，金币从矿车飞向商人的钱箱。
/// 商品只摆在能摆商品的柜台上（上面有屏幕的、商人站的那张不摆）；一张都没有时退而求其次用别的柜台，再没有就摆在商人旁边的地上。
/// </summary>
public class ShopGoods : MonoBehaviour
{
    public NightMarket market;
    [Tooltip("第一个雇佣兵的价格；每多雇一个翻一倍。")]
    public int basePrice = 20;   // 用户 2026-12-03：不再按已雇人数翻倍，每个都是这个底价（再乘浮动）
    [Tooltip("法杖的价格。")]
    public int wandPrice = 12;   // 原来 30，用户 2026-12-03 要求降价
    [Tooltip("商品的球心至少离地这么高（米）：矮台子上的商品浮在半空，手刚好够得着。")]
    public float reachHeight = 0.95f;
    [Tooltip("商品的球心最高离地多少米（摆在高柜子上的也压到这个高度）。")]
    public float maxReachHeight = 1.2f;
    [Tooltip("一张柜台上相邻两件商品的间距（米）。")]
    public float spacing = 0.52f;
    [Tooltip("商品的球离墙（墙边有栅栏和灯笼）至少这么远、离传送门至少这么远（米）。")]
    public float wallMargin = 0.3f, portalClear = 0.9f;

    /// <summary>商品不能碰到的东西的包围盒（夜市根节点的坐标系）：商人和钱箱、火车。家具替身按房间里的盒子另算。</summary>
    List<Bounds> Obstacles()
    {
        var list = new List<Bounds>();
        Transform root = market != null ? market.Root : null;
        if (root == null)
            return list;
        void Add(Transform t)
        {
            if (t == null) return;
            foreach (var r in t.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer || !r.enabled) continue;
                Bounds w = r.bounds;
                if (w.size.y < 0.03f) continue;   // 贴地的光斑之类
                var b = new Bounds(root.InverseTransformPoint(w.center), Vector3.zero);
                for (int i = 0; i < 8; i++)
                    b.Encapsulate(root.InverseTransformPoint(w.center + Vector3.Scale(w.extents, new Vector3((i & 1) * 2 - 1, (i >> 1 & 1) * 2 - 1, (i >> 2 & 1) * 2 - 1))));
                list.Add(b);
            }
        }
        if (market.Merchant != null) Add(market.Merchant.parent);
        var runner = FindFirstObjectByType<TrackRunner>();
        if (runner != null && runner.cars != null)
            foreach (var c in runner.cars) Add(c);
        return list;
    }

    Vector3 PortalAt(out bool has)
    {
        has = false;
        var portal = FindFirstObjectByType<ShopPortal>();
        if (portal == null || market == null || market.Root == null)
            return Vector3.zero;
        Vector3 top = portal.DoorTop;
        if (top == Vector3.zero)
            return Vector3.zero;
        has = true;
        return market.Root.InverseTransformPoint(top);
    }

    [Tooltip("测试用（用户 2026-11-12）：多摆两件固定价格的商品，一件 1 枚金币、一件 100 枚，用来分别试买得起和买不起。买下得到的是风法师 / 水法师。测完关掉。")]
    public bool testItems = false;

    public readonly List<ShopItem> Items = new();
    /// <summary>买成了几次、被拒绝了几次（测试看）。</summary>
    public int Bought { get; private set; }
    public int Refused { get; private set; }

    static readonly MinionDirector.AllySpec[] k_Stock =
    {
        new() { kind = MinionDirector.AllyKind.Mage, element = MageElement.Fire },
        new() { kind = MinionDirector.AllyKind.Collector },
        new() { kind = MinionDirector.AllyKind.Charger },
    };

    MinionDirector Director => market.director;

    WagonCoins Coins
    {
        get
        {
            var wagon = Director != null ? Director.Wagon : null;
            foreach (var c in WagonCoins.All)
                if (c != null && (wagon == null || c.Wagon == wagon))
                    return c;
            return null;
        }
    }

    /// <summary>玩家现在有多少钱：矿车里的金币数。</summary>
    public int Wallet => Coins != null ? Coins.Count : 0;

    int _visitHired = -1;

    /// <summary>雇佣兵这一次逛商店的价格：按传送门立起来那一刻已经雇的人数算，这一次之内不变。</summary>
    public int MercenaryPrice
    {
        get
        {
            return Scaled(basePrice);
        }
    }

    [Tooltip("修复枪、石之锤、雷电弓每次逛商店都上货，不管玩家手里有没有（用户 2026-11-24）。关掉后只有没买的才上货。")]
    public bool toolsAlways = true;
    [Tooltip("修复枪、石之锤、雷电弓统一卖这个价（用户 2026-11-24：1）。小于 0 时用各自组件上的 price。")]
    public int toolsPrice = -1;   // 测试时是 1；2026-12-03 起用各自的价格

    [Header("价格浮动（用户 2026-12-03）：关数越靠后、车上金币越多，所有商品越贵")]
    [Tooltip("每过一关，价格在底价上加这么多（0.1 = 每关加 10%）。第 1 关后的商店不加。")]
    public float priceLevelStep = 0.05f;   // 原来 0.10；用户 2026-12-03：金币的权重要更大，关数的相应调小
    [Tooltip("进商店时车上每有 100 枚金币，价格在底价上再加这么多（0.25 = 加 25%）。金币数最多按 priceCoinCap 算。")]
    public float pricePer100Coins = 0.6f;   // 原来 0.25
    public int priceCoinCap = 300;

    [Header("整体折扣和难度（用户 2026-12-04）")]
    [Tooltip("所有商品的底价先乘这个数。")]
    public float priceBaseScale = 0.75f;
    [Tooltip("再按难度乘：简单、普通、困难。")]
    public float easyPriceScale = 0.8f, normalPriceScale = 1f, hardPriceScale = 1.1f;
    [Tooltip("开发版（Development Build，编辑器里运行也算）里所有商品都卖 1 枚金币，方便测试；正式打包才用真的价格。")]
    public bool devBuildPriceOne = true;

    /// <summary>现在是不是"全部卖 1 枚"的测试价。</summary>
    public bool TestPrices => devBuildPriceOne && Debug.isDebugBuild;
    float DifficultyScale => GameRun.Current == GameRun.Difficulty.Easy ? easyPriceScale : GameRun.Current == GameRun.Difficulty.Hard ? hardPriceScale : normalPriceScale;

    float _visitScale = -1f;

    /// <summary>这一次逛商店的价格倍数：进商店（传送门立起来）那一刻按关数和车上的金币算，这一次之内不变。</summary>
    public float PriceScale => _visitScale > 0f ? _visitScale : ScaleNow();

    float ScaleNow()
    {
        int level = GameRun.Instance != null ? GameRun.Instance.Level : 1;
        float floating = 1f + priceLevelStep * Mathf.Max(0, level - 1) + pricePer100Coins * Mathf.Min(Wallet, priceCoinCap) / 100f;
        return floating * priceBaseScale * DifficultyScale;
    }

    int Scaled(int basePrice) => TestPrices ? 1 : Mathf.Max(1, Mathf.RoundToInt(basePrice * PriceScale));

    static bool IsTool(ShopItem item) => item != null && (item.gun != null || item.hammer != null || item.bow != null || item.visor != null || item.magnet != null);

    public int PriceOf(ShopItem item) =>
        item != null && item.fixedPrice >= 0 ? item.fixedPrice : toolsPrice >= 0 && IsTool(item) ? toolsPrice : Scaled(BasePriceOf(item));

    /// <summary>浮动之前的底价。</summary>
    public int BasePriceOf(ShopItem item) =>
        item == null ? basePrice
        : item.magnet != null ? item.magnet.price : item.visor != null ? item.visor.price : item.bow != null ? item.bow.price
        : item.hammer != null ? item.hammer.price
        : item.gun != null ? item.gun.price
        : item.wand != null ? wandPrice : basePrice;

    /// <summary>
    /// 新的一次逛商店（传送门立起来了）：记下现在雇了几个人（这一次的价格按它算），上一次买走的位置重新上货。
    /// 已经归玩家的法杖不再上货。
    /// </summary>
    public void BeginVisit()
    {
        _visitHired = Director != null ? Director.HiredCount : 0;
        _visitScale = ScaleNow();
        int stocked = 0;
        foreach (var item in Items)
        {
            if (item == null || (item.wand != null && item.wand.owned) || (!toolsAlways && ((item.gun != null && item.gun.owned)
                || (item.hammer != null && item.hammer.owned) || (item.bow != null && item.bow.owned) || (item.visor != null && item.visor.owned) || (item.magnet != null && item.magnet.owned))))
                continue;
            item.Restock();
            stocked++;
        }
        Debug.Log($"[ShopGoods] 新的一次逛商店：上货 {stocked} 件，雇佣兵 {MercenaryPrice} 枚金币（已雇 {_visitHired} 个），矿车里有 {Wallet}，价格倍数 {_visitScale:F2}（含整体 {priceBaseScale}、难度 {DifficultyScale}）" + (TestPrices ? "；开发版：实际全部卖 1 枚" : ""));
    }

    // ---------------------------------------------------------------- 上货

    /// <summary>夜市搭好之后调用：把商品摆上柜台。旧的商品跟着旧的夜市一起拆掉了。</summary>
    public void Populate()
    {
        Items.Clear();
        _flights.Clear();
        if (market.sealMaterial == null)
        {
            Debug.LogWarning("[ShopGoods] 没有封印球的材质（NightMarket.sealMaterial），不摆商品。先运行 CallMeMerlin/Setup Night Market");
            return;
        }
        var stock = new List<(MinionDirector.AllySpec spec, int fixedPrice, Wand wand, RepairGun gun)>();
        var hammers = new List<StoneHammer>();
        foreach (var k in k_Stock)
            stock.Add((k, -1, null, null));
        // 玩家还没有的法杖
        foreach (var w in FindObjectsByType<Wand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (!w.owned)
                stock.Add((default, -1, w, null));
        // 墙壁修复枪：手里没有（没买过，或者上一把用完了）就上货
        foreach (var g in RepairGun.All)
            if (g != null && (toolsAlways || !g.owned))
                stock.Add((default, -1, null, g));
        // 石之锤：还没买的上货（排在货单最后，下面按序号对上）
        foreach (var h in StoneHammer.All)
            if (h != null && (toolsAlways || !h.owned))
            {
                stock.Add((default, -1, null, null));
                hammers.Add(h);
            }
        // 激光墨镜：和修复枪一样大的球，排在锤子和弓前面（按货单里的序号记下是哪一副）
        var visorAt = new Dictionary<int, LaserVisor>();
        foreach (var v in LaserVisor.All)
            if (v != null && (toolsAlways || !v.owned))
            {
                // 插在锤子前面：锤子和弓要占货单的最后几格
                int at = stock.Count - hammers.Count;
                stock.Insert(at, (default, -1, null, null));
                visorAt[at] = v;
            }
        // 金币磁铁：同样插在锤子前面，球和修复枪一样大
        var magnetAt = new Dictionary<int, CoinMagnet>();
        foreach (var mg in CoinMagnet.All)
            if (mg != null && (toolsAlways || !mg.owned))
            {
                int at = stock.Count - hammers.Count;
                stock.Insert(at, (default, -1, null, null));
                magnetAt[at] = mg;
            }
        // 雷电弓：同样排在最后
        var bows = new List<ThunderBow>();
        foreach (var b in ThunderBow.All)
            if (b != null && (toolsAlways || !b.owned))
            {
                stock.Add((default, -1, null, null));
                bows.Add(b);
            }
        int bowFrom = stock.Count - bows.Count;
        int hammerFrom = bowFrom - hammers.Count;
        if (testItems)
        {
            stock.Add((new MinionDirector.AllySpec { kind = MinionDirector.AllyKind.Mage, element = MageElement.Wind }, 1, null, null));
            stock.Add((new MinionDirector.AllySpec { kind = MinionDirector.AllyKind.Mage, element = MageElement.Water }, 100, null, null));
        }
        var slots = new List<(Vector3 at, float yaw)>();
        // ── 摆放规则（用户 2026-12-03）──
        //  1. 高度是手刚好够得着的高度（球心在 reachHeight 到 maxReachHeight 之间）；
        //  2. 可以浮在桌面上面，但不能卡在任何生成出来的东西里（家具替身、商人和钱箱、火车、传送门、墙边的栅栏）；
        //  3. 桌子不够（或者桌子太高、被挡住）就不强求摆在桌上，浮在空地上。
        // 所以一个位置能不能用，按"球放在那儿会不会碰到东西"来判断，不合格的位置直接不要，不再把球硬压进高柜子里。
        var placeRoom = Director.track.Room;
        var obstacles = Obstacles();
        Vector3 portalAt = PortalAt(out bool hasPortal);
        // 这个位置上，半径 r 的球底该放多高；放不了（下面的家具太高、够不着）返回 false
        bool HeightAt(Vector2 p, float r, out float y)
        {
            float top = 0f;
            foreach (var box in placeRoom.boxes)
                if (box.kind != RoomLayout.BoxKind.Ignored && box.Contains(p, r * 0.9f))
                    top = Mathf.Max(top, box.topY - placeRoom.floorY);
            y = Mathf.Max(top + 0.04f, reachHeight - r * 0.92f);
            return y <= maxReachHeight - r * 0.92f + 1e-3f;
        }
        // 半径 r 的球放在 p 上会不会碰到东西
        bool Free(Vector2 p, float r)
        {
            if (!placeRoom.InsideFloor(p) || NightMarket.WallDistance(placeRoom, p) < r + wallMargin)
                return false;
            if (!HeightAt(p, r, out float y))
                return false;
            var c = new Vector3(p.x, y + r * 0.92f, p.y);
            float rr = r + 0.04f;
            foreach (var b in obstacles)
                if ((b.ClosestPoint(c) - c).sqrMagnitude < rr * rr)
                    return false;
            if (hasPortal && (new Vector2(portalAt.x, portalAt.z) - p).sqrMagnitude < portalClear * portalClear)
                return false;
            return true;
        }
        int rejected = 0;
        // 先用能摆商品的柜台；一个位置都没有再用别的柜台
        for (int pass = 0; pass < 2 && slots.Count == 0; pass++)
        {
            // 每张柜台先各摆一件（分散开），柜台不够再往同一张上加。一张台面按长、宽两个方向排成格子
            // （用户 2026-11-24：以前只沿一个方向排一排，货位不够，多出来的都挤在商人旁边）；商人站的那张、离商人太近的位置不摆。
            // 离商人近的台面先摆（房间大的时候，商品不至于散到最远的角落去）
            var ordered = new List<(Vector3 top, Vector2 size, float yaw, bool goods)>(market.Stalls);
            if (market.Merchant != null)
            {
                Vector3 mp = market.Merchant.localPosition;
                ordered.Sort((p, q) => Vector3.ProjectOnPlane(p.top - mp, Vector3.up).sqrMagnitude.CompareTo(Vector3.ProjectOnPlane(q.top - mp, Vector3.up).sqrMagnitude));
            }
            for (int row = 0; slots.Count < stock.Count && row < 8; row++)
                foreach (var stall in ordered)
                {
                    if ((pass == 0 && !stall.goods) || slots.Count >= stock.Count)
                        continue;
                    int fx = Mathf.Max(1, Mathf.FloorToInt((stall.size.x - 0.1f) / spacing));
                    int fz = Mathf.Max(1, Mathf.FloorToInt((stall.size.y - 0.1f) / spacing));
                    if (row >= fx * fz)
                        continue;
                    // 先摆中间那一排，再摆别的排
                    int ix = row % fx, iz = row / fx;
                    float x = (ix - (fx - 1) * 0.5f) * spacing, z = (iz - (fz - 1) * 0.5f) * spacing;
                    Vector3 sp = stall.top + Quaternion.Euler(0f, stall.yaw, 0f) * new Vector3(x, 0f, z);
                    // 大件（锤子、弓）之后会换到最矮的位置上，这里按小件的球检查
                    if (!Free(new Vector2(sp.x, sp.z), 0.24f)) { rejected++; continue; }
                    slots.Add((sp, stall.yaw));
                }
        }
        if (slots.Count < stock.Count && market.Merchant != null)
        {
            // 柜台不够摆（或者一张都没有）：剩下的浮在商人周围的空地上（用户 2026-11-24：柜台只有 4 个位置时，
            // 排在货单最后的修复枪、锤子、弓全被挤掉了）。先在商人周围一圈圈找：在房间里、离别的商品够远的位置；
            // 找不够再不管这些，直接围着商人摆。
            Vector3 m = market.Merchant.localPosition;
            var layout = Director.track.Room;
            int need = stock.Count - slots.Count, stalls = slots.Count;
            // 离商人至少 1.3 米、彼此至少 1 米、不压在家具上（用户 2026-11-24：不要都堆在商人旁边）
            bool Spaced(Vector3 at)
            {
                foreach (var sl in slots)
                    if ((new Vector2(sl.at.x, sl.at.z) - new Vector2(at.x, at.z)).sqrMagnitude < 1f) return false;
                return true;
            }
            float YawTo(Vector3 at) => Mathf.Atan2(m.x - at.x, m.z - at.z) * Mathf.Rad2Deg + 180f;
            // 浮在空地上的按最大的球检查（之后大件可能换到这里）
            for (float r = 1.3f; r <= 4.5f && need > 0; r += 0.5f)
                for (int k = 0; k < 12 && need > 0; k++)
                {
                    Vector3 at = new Vector3(m.x, 0f, m.z) + Quaternion.Euler(0f, 30f * k + 60f + r * 40f, 0f) * new Vector3(0f, 0f, r);
                    if (!Free(new Vector2(at.x, at.z), 0.36f) || !Spaced(at))
                        continue;
                    slots.Add((at, YawTo(at)));
                    need--;
                }
            // 商人周围找不够：整个房间里找，离商人近的先用
            if (need > 0)
            {
                var spots = new List<Vector3>();
                Vector2 min = layout.floor[0], max = layout.floor[0];
                foreach (var fp in layout.floor) { min = Vector2.Min(min, fp); max = Vector2.Max(max, fp); }
                for (float x = min.x; x <= max.x; x += 0.4f)
                    for (float z = min.y; z <= max.y; z += 0.4f)
                        if ((new Vector2(x, z) - new Vector2(m.x, m.z)).sqrMagnitude >= 1.3f * 1.3f && Free(new Vector2(x, z), 0.36f))
                            spots.Add(new Vector3(x, 0f, z));
                spots.Sort((p, q) => (p - new Vector3(m.x, 0f, m.z)).sqrMagnitude.CompareTo((q - new Vector3(m.x, 0f, m.z)).sqrMagnitude));
                foreach (var at in spots)
                {
                    if (need <= 0) break;
                    if (!Spaced(at)) continue;
                    slots.Add((at, YawTo(at)));
                    need--;
                }
            }
            if (need > 0)
                Debug.LogWarning($"[ShopGoods] 房间里找不到足够的空位，还差 {need} 件：只能围着商人摆，可能碰到东西");
            for (int i = 0; i < need; i++)
                slots.Add((new Vector3(m.x, 0f, m.z) + Quaternion.Euler(0f, 360f / need * i + 60f, 0f) * new Vector3(0f, 0f, 1.3f), 0f));
            Debug.Log($"[ShopGoods] 柜台只有 {stalls} 个位置，货有 {stock.Count} 件：多出来的 {stock.Count - stalls} 件浮在商人周围");
        }
        // 商品的高度（用户 2026-11-12）：要么摆在台面上，要么浮在半空、手刚好够得着；不能陷在桌子里。
        // 下面压着的家具里最高的那个顶面再往上一点；太矮的话（矮箱子、地上）抬到球心离地 reachHeight
        var room = Director.track.Room;
        // 锤子和弓的球大，球心比别的商品高一截：把最矮的几个位置换给它们（用户 2026-11-24：弓摆得太高够不着）
        {
            float TopAt(Vector3 at)
            {
                float t = 0f;
                foreach (var box in room.boxes)
                    if (box.kind != RoomLayout.BoxKind.Ignored && box.Contains(new Vector2(at.x, at.z), 0.36f * 0.9f))
                        t = Mathf.Max(t, box.topY - room.floorY);
                return t;
            }
            int used = Mathf.Min(slots.Count, stock.Count);
            for (int i = Mathf.Min(used, stock.Count) - 1; i >= hammerFrom && i >= 0; i--)
            {
                // 还没分给大件的位置（0..i）里最矮的那个，和第 i 个对调
                int low = i;
                for (int k = 0; k < i; k++)
                    if (TopAt(slots[k].at) < TopAt(slots[low].at) - 0.02f)
                        low = k;
                if (low != i)
                    (slots[i], slots[low]) = (slots[low], slots[i]);
            }
        }
        for (int i = 0; i < slots.Count; i++)
        {
            bool isHammer = i >= hammerFrom && i < stock.Count;   // 锤子和弓：球大一圈
            float radius = isHammer ? 0.36f : i < stock.Count && (stock[i].wand != null || stock[i].gun != null || visorAt.ContainsKey(i) || magnetAt.ContainsKey(i)) ? 0.24f : 0.2f;
            Vector2 p = new Vector2(slots[i].at.x, slots[i].at.z);
            float top = 0f;
            foreach (var box in room.boxes)
                if (box.kind != RoomLayout.BoxKind.Ignored && box.Contains(p, radius * 0.9f))
                    top = Mathf.Max(top, box.topY - room.floorY);
            float y = Mathf.Max(top + 0.04f, reachHeight - radius * 0.92f);
            // 太高够不着（大件换到的位置下面的家具对它来说太高）：不把球压进家具里，只压到够得着的上限并记下来
            if (y > maxReachHeight - radius * 0.92f)
            {
                Debug.LogWarning($"[ShopGoods] 第 {i} 个位置下面的家具高 {top:F2} m，半径 {radius:F2} 的球放不下，压到够得着的高度（会碰到家具）");
                y = maxReachHeight - radius * 0.92f;
            }
            slots[i] = (new Vector3(slots[i].at.x, y, slots[i].at.z), slots[i].yaw);
        }
        for (int i = 0; i < slots.Count && i < stock.Count; i++)
        {
            var hammer = i >= hammerFrom && i < hammerFrom + hammers.Count ? hammers[i - hammerFrom] : null;
            var bow = i >= bowFrom && i < bowFrom + bows.Count ? bows[i - bowFrom] : null;
            visorAt.TryGetValue(i, out var visor);
            magnetAt.TryGetValue(i, out var magnet);
            var piece = market.AddPiece("Goods " + (magnet != null ? "CoinMagnet" : visor != null ? "LaserVisor" : bow != null ? "ThunderBow" : hammer != null ? "StoneHammer" : stock[i].gun != null ? "RepairGun" : stock[i].wand != null ? "Wand " + stock[i].wand.element : stock[i].spec.kind.ToString()), slots[i].at);
            var go = new GameObject("ShopItem");
            go.transform.SetParent(piece, false);
            go.layer = piece.gameObject.layer;
            go.transform.localPosition = slots[i].at;
            go.transform.localRotation = Quaternion.Euler(0f, slots[i].yaw, 0f);
            var item = go.AddComponent<ShopItem>();
            item.goods = this;
            item.spec = stock[i].spec;
            item.fixedPrice = stock[i].fixedPrice;
            item.wand = stock[i].wand;
            item.gun = stock[i].gun;
            item.hammer = hammer;
            item.bow = bow;
            item.visor = visor;
            item.magnet = magnet;
            if (visor != null || magnet != null) item.radius = 0.24f;
            if (item.wand != null || item.gun != null) item.radius = 0.24f;
            if (hammer != null || bow != null) item.radius = 0.36f;
            item.Build();
            Items.Add(item);
        }
        if (rejected > 0)
            Debug.Log($"[ShopGoods] 台面上有 {rejected} 个位置不合格（太高够不着，或者会碰到东西），没有用");
        Debug.Log($"[ShopGoods] 摆了 {Items.Count} 件商品（能摆商品的柜台 {market.Stalls.FindAll(s => s.goods).Count} 张），雇佣兵现在 {MercenaryPrice} 枚金币");
    }

    /// <summary>
    /// 摆在球里的样品：雇佣兵的预制体，走一遍它自己的初始化（换上蓝色身体、法师的帽子颜色、描边），然后关掉脑子和碰撞，
    /// 只留着待机的动作。描边换成淡红色（没买的商品）。
    /// </summary>
    public GameObject MakeDisplay(MinionDirector.AllySpec spec, Transform parent)
    {
        var d = Director;
        var prefab = spec.kind == MinionDirector.AllyKind.Mage ? d.magePrefab : spec.kind == MinionDirector.AllyKind.Collector ? d.collectorPrefab : d.chargerPrefab;
        if (prefab == null)
            return null;
        var go = Instantiate(prefab, parent);
        go.name = "Display " + spec.kind;
        var m = go.GetComponent<Minion>();
        if (m != null)
        {
            if (m is Mage mage)
                mage.element = spec.element;
            m.Init(d, Vector2.zero, d.minionScale);
            m.enabled = false;
        }
        foreach (var c in go.GetComponentsInChildren<Collider>(true))
            c.enabled = false;
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        go.AddComponent<LookAtPlayer>();    // 样品和商人一样，一直水平转向玩家
        var outline = go.GetComponent<MinionOutline>();
        if (outline != null)
            outline.SetColor(ShopItem.PaleRed);
        return go;
    }

    /// <summary>摆在球里的法杖样品：杖的模型竖着立在球心，淡红色描边。</summary>
    public GameObject MakeWandDisplay(Wand wand, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display Wand " + wand.element);
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        if (wand.model != null)
        {
            // 模型沿自己的 +Y 立着、底部在原点：往下挪半根杖的长度，让杖的中点在球心
            var m = Instantiate(wand.model, go.transform, false);
            float length = wand.tipDistance + wand.gripHeight;
            m.transform.localPosition = Vector3.down * length * 0.5f;
            foreach (var r in m.GetComponentsInChildren<Renderer>())
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        go.transform.localRotation = Quaternion.Euler(0f, 0f, -18f);
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        var outline = go.AddComponent<MinionOutline>();
        outline.outlineShader = wand.outlineShader;
        outline.SetColor(ShopItem.PaleRed);
        return go;
    }

    /// <summary>摆在球里的石之锤样品：柄朝下立着，锤头在上，淡红色描边。锤子大，球也大一圈。</summary>
    public GameObject MakeHammerDisplay(StoneHammer hammer, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display StoneHammer");
        go.transform.SetParent(parent, false);
        if (hammer.model != null)
        {
            // 模型：+y 顺着柄朝锤头，原点在握的地方（离柄尾 14 cm）。整把锤子高 65 cm：往下挪，让中间在球心
            var m = Instantiate(hammer.model, go.transform, false);
            m.transform.localRotation = Quaternion.Euler(0f, 200f, 0f);
            m.transform.localPosition = new Vector3(0f, -0.185f, 0f);
            foreach (var r in m.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (hammer.bodyMaterial != null) r.sharedMaterial = hammer.bodyMaterial;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        Shader outlineShader = null;
        foreach (var w in Wand.All)
            if (w != null && w.outlineShader != null) { outlineShader = w.outlineShader; break; }
        if (outlineShader != null)
        {
            var outline = go.AddComponent<MinionOutline>();
            outline.outlineShader = outlineShader;
            outline.SetColor(ShopItem.PaleRed);
        }
        return go;
    }

    /// <summary>摆在球里的金币磁铁样品：磁极朝上（一个立着的 U），斜对着玩家，淡红色描边。</summary>
    public GameObject MakeMagnetDisplay(CoinMagnet magnet, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display CoinMagnet");
        go.transform.SetParent(parent, false);
        if (magnet.model != null)
        {
            // 模型：磁极朝 +z，两条臂在 ±y，原点在弯的圆心；整块从 −0.10 到 +0.13。立起来之后往下挪一点让中间在球心
            var m = Instantiate(magnet.model, go.transform, false);
            m.transform.localRotation = Quaternion.Euler(0f, 25f, 0f) * Quaternion.Euler(-90f, 0f, 0f);
            m.transform.localScale = Vector3.one * 1.15f;
            m.transform.localPosition = new Vector3(0f, -0.02f, 0f);
            foreach (var r in m.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (magnet.bodyMaterial != null) r.sharedMaterial = magnet.bodyMaterial;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        Shader outlineShader = null;
        foreach (var w in Wand.All)
            if (w != null && w.outlineShader != null) { outlineShader = w.outlineShader; break; }
        if (outlineShader != null)
        {
            var outline = go.AddComponent<MinionOutline>();
            outline.outlineShader = outlineShader;
            outline.SetColor(ShopItem.PaleRed);
        }
        return go;
    }

    /// <summary>摆在球里的雷电弓样品：竖着，侧对着玩家，淡红色描边。</summary>
    public GameObject MakeBowDisplay(ThunderBow bow, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display ThunderBow");
        go.transform.SetParent(parent, false);
        if (bow.model != null)
        {
            // 模型的原点在弓把中间，上弓臂比下弓臂长：往下挪一点让整把弓的中间在球心
            var m = Instantiate(bow.model, go.transform, false);
            m.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            m.transform.localPosition = new Vector3(0f, -0.07f, 0f);
            foreach (var r in m.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (bow.bodyMaterial != null) r.sharedMaterial = bow.bodyMaterial;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        Shader outlineShader = null;
        foreach (var w in Wand.All)
            if (w != null && w.outlineShader != null) { outlineShader = w.outlineShader; break; }
        if (outlineShader != null)
        {
            var outline = go.AddComponent<MinionOutline>();
            outline.outlineShader = outlineShader;
            outline.SetColor(ShopItem.PaleRed);
        }
        return go;
    }

    /// <summary>摆在球里的修复枪样品：模型立在球心，枪口朝柜台外侧偏一点，淡红色描边。</summary>
    /// <summary>摆在球里的墨镜样品：镜片朝着柜台外面，镜框正中在球心；镜片用有色玻璃的材质。</summary>
    public GameObject MakeVisorDisplay(LaserVisor visor, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display LaserVisor");
        go.transform.SetParent(parent, false);
        if (visor.model != null)
        {
            // 模型的镜片朝 −z、原点在镜框正中；镜腿往后伸 13 厘米，往前挪一点让整副墨镜在球中间。放大一点，球里不显得太小
            var m = Instantiate(visor.model, go.transform, false);
            m.transform.localRotation = Quaternion.Euler(8f, 205f, 0f);
            m.transform.localScale = Vector3.one * 1.25f;
            m.transform.localPosition = m.transform.localRotation * new Vector3(0f, 0f, -0.07f);
            foreach (var r in m.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mat = r.name == "Lens" ? visor.lensMaterial : visor.bodyMaterial;
                if (mat != null) r.sharedMaterial = mat;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        Shader outlineShader = null;
        foreach (var w in Wand.All)
            if (w != null && w.outlineShader != null) { outlineShader = w.outlineShader; break; }
        if (outlineShader != null)
        {
            var outline = go.AddComponent<MinionOutline>();
            outline.outlineShader = outlineShader;
            outline.SetColor(ShopItem.PaleRed);
        }
        return go;
    }

    public GameObject MakeGunDisplay(RepairGun gun, Transform parent, Vector3 center)
    {
        var go = new GameObject("Display RepairGun");
        go.transform.SetParent(parent, false);
        if (gun.model != null)
        {
            var m = Instantiate(gun.model, go.transform, false);
            // 模型的枪口朝 -z、原点在机身底面：转过来侧对着玩家，整把枪的中间放在球心
            m.transform.localRotation = Quaternion.Euler(0f, 110f, 0f);
            m.transform.localPosition = new Vector3(0f, 0.01f, 0f);
            foreach (var r in m.GetComponentsInChildren<Renderer>())
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var mat = r.name == "Glow" ? gun.glowMaterial : gun.bodyMaterial;
                if (mat != null) r.sharedMaterial = mat;
            }
            foreach (var c in m.GetComponentsInChildren<Collider>())
                c.enabled = false;
        }
        go.transform.localPosition = center;
        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            t.gameObject.layer = parent.gameObject.layer;
        Shader outlineShader = null;
        foreach (var w in Wand.All)
            if (w != null && w.outlineShader != null) { outlineShader = w.outlineShader; break; }
        if (outlineShader != null)
        {
            var outline = go.AddComponent<MinionOutline>();
            outline.outlineShader = outlineShader;
            outline.SetColor(ShopItem.PaleRed);
        }
        return go;
    }

    /// <summary>夜市的显示方式变了。</summary>
    public void OnViewChanged()
    {
        foreach (var item in Items)
            if (item != null) item.OnViewChanged();
    }

    // ---------------------------------------------------------------- 买卖

    /// <summary>付钱：够就从矿车里扣掉，金币飞向商人的钱箱，返回 true；不够返回 false，什么都不动。</summary>
    public bool TryPay(ShopItem item, int price)
    {
        var coins = Coins;
        if (coins == null || coins.Count < price)
            return false;
        Vector3 from = coins.TryGetTop(out Vector3 top) ? top : coins.transform.position;
        coins.SetCount(coins.Count - price);
        Vector3 to = ChestPosition(item);
        int n = Mathf.Clamp(price, 3, 12);
        for (int i = 0; i < n; i++)
            _flights.Add(new Flight { from = from + Random.insideUnitSphere * 0.04f, to = to + Random.insideUnitSphere * 0.02f, delay = i * 0.045f, duration = Random.Range(0.55f, 0.75f), arc = Random.Range(0.35f, 0.6f) });
        return true;
    }

    Vector3 ChestPosition(ShopItem item)
    {
        if (market.Merchant != null && market.Merchant.parent != null)
        {
            var chest = market.Merchant.parent.Find("Chest");
            if (chest != null)
                return chest.position + Vector3.up * 0.09f;
            return market.Merchant.position + Vector3.up * 0.2f;
        }
        return item.Center;
    }

    public void OnBought(ShopItem item)
    {
        Bought++;
        MerchantPlay("Win");
        if (market != null && market.Merchant != null)
            Sfx.Play("merchant_happy", market.Merchant.position);
        Debug.Log($"[ShopGoods] 买下 {Name(item)}，花了 {PriceOf(item)}，矿车里还剩 {Wallet}");
    }

    public void OnRefused(ShopItem item)
    {
        Refused++;
        MerchantPlay("Lose");
        if (market != null && market.Merchant != null)
            Sfx.Play("merchant_sad", market.Merchant.position);
        Debug.Log($"[ShopGoods] 买不起 {Name(item)}：要 {PriceOf(item)}，只有 {Wallet}");
    }

    static string Name(ShopItem item) => item.magnet != null ? "金币磁铁" : item.visor != null ? "激光墨镜" : item.bow != null ? "雷电弓" : item.hammer != null ? "石之锤" : item.gun != null ? "墙壁修复枪" : item.wand != null ? item.wand.element + " 法杖" : item.spec.kind.ToString();

    /// <summary>
    /// 交货。雇佣兵：直接出现在球原来的位置（站在柜台上），自己跳下来自由行动。
    /// 法杖：这根杖归玩家了，悬在球心，玩家伸手握住就能拿走；想放哪放哪，松手就悬在那里。
    /// </summary>
    public void Deliver(ShopItem item)
    {
        if (item.magnet != null)
        {
            // 金币磁铁：悬在球心，玩家握住弯背拿走
            item.magnet.Grant(item.Center, item.transform.eulerAngles.y + 25f);
            return;
        }
        if (item.visor != null)
        {
            // 激光墨镜：悬在球心，玩家抓住镜框拿走
            item.visor.Grant(item.Center, item.transform.eulerAngles.y + 180f);
            return;
        }
        if (item.bow != null)
        {
            // 雷电弓：悬在球心，玩家握住弓把拿走
            item.bow.Grant(item.Center + Vector3.down * 0.07f, item.transform.eulerAngles.y + 90f);
            return;
        }
        if (item.hammer != null)
        {
            // 石之锤：悬在球原来的位置（握的地方在球心下面一点），玩家握住柄拿走
            item.hammer.Grant(item.Center + Vector3.down * 0.12f, item.transform.eulerAngles.y);
            return;
        }
        if (item.gun != null)
        {
            // 修复枪：悬在球心，玩家握住握把拿走
            item.gun.Grant(item.Center, item.transform.eulerAngles.y + 110f);
            return;
        }
        if (item.wand != null)
        {
            item.wand.Grant(item.Center, Quaternion.LookRotation(Vector3.up, -item.transform.forward));
            return;
        }
        var d = Director;
        // 商品的位置是夜市根节点的局部坐标：x、离地板的高度、z（见 NightMarket.Build）
        float height = d.HeightOf(item.transform.position);
        var ally = d.HireAlly(item.spec, d.ToRoom(item.transform.position), height);
        if (ally == null)
            Debug.LogWarning("[ShopGoods] 雇佣兵没放出来（找不到能站的地方），下一局开始时会出现在矿车旁边");
        else
            ally.transform.rotation = item.transform.rotation;
    }

    float _merchantIdleAt = -1f;

    void MerchantPlay(string state)
    {
        if (market.Merchant == null)
            return;
        var anim = market.Merchant.GetComponent<Animator>();
        if (anim == null)
            return;
        anim.CrossFadeInFixedTime(state, 0.15f);
        _merchantIdleAt = Time.time + 1.6f;
    }

    // ---------------------------------------------------------------- 飞向钱箱的金币

    struct Flight
    {
        public Vector3 from, to;
        public float delay, duration, arc, t;
        public Transform coin;
    }

    readonly List<Flight> _flights = new();
    static Mesh s_Coin;

    static Mesh CoinMesh()
    {
        if (s_Coin != null)
            return s_Coin;
        var b = new MeshBuilder();
        b.AddCylinder(Vector3.zero, Vector3.up, 0.03f, 0.011f, 10, TrainColor.Gold);
        s_Coin = new Mesh { name = "ShopCoin" };
        b.WriteTo(s_Coin);
        return s_Coin;
    }

    void Update()
    {
        if (_merchantIdleAt > 0f && Time.time >= _merchantIdleAt)
        {
            _merchantIdleAt = -1f;
            if (market != null && market.Merchant != null)
            {
                var anim = market.Merchant.GetComponent<Animator>();
                if (anim != null) anim.CrossFadeInFixedTime("Idle", 0.25f);
            }
        }
        float dt = Time.deltaTime;
        for (int i = _flights.Count - 1; i >= 0; i--)
        {
            var f = _flights[i];
            if (f.delay > 0f)
            {
                f.delay -= dt;
                _flights[i] = f;
                continue;
            }
            if (f.coin == null)
            {
                var go = new GameObject("PaidCoin");
                go.transform.SetParent(transform, true);
                go.layer = market.GoodsLayer;
                go.AddComponent<MeshFilter>().sharedMesh = CoinMesh();
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = market.glowBodyMaterial;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                f.coin = go.transform;
            }
            f.t += dt / f.duration;
            float k = Mathf.Clamp01(f.t);
            f.coin.position = Vector3.Lerp(f.from, f.to, k) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * f.arc);
            f.coin.rotation = Quaternion.Euler(k * 720f, k * 300f, 0f);
            if (k >= 1f)
            {
                Sfx.Play("pay_coin_land", f.to);
                Destroy(f.coin.gameObject);
                _flights.RemoveAt(i);
                continue;
            }
            _flights[i] = f;
        }
    }
}
