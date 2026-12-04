using TMPro;
using UnityEngine;

/// <summary>
/// 夜市里的商品说明（用户 2026-11-23）：一张小卡片，浮在商品的红球上方，朝着玩家。
/// 写的是名字和一句话的用处；价格已经在锁上了，不重复。
/// 什么时候出现：玩家在夜市里，走到商品 nearRange 米内（水平距离）就一直显示，不管看不看它（用户 2026-11-23：原来要看着才显示，太苛刻）。
/// 同一时刻只显示一张：手边的优先，其次是离得最近的。
/// 玩家还没买过东西时，卡片最下面多一行怎么买（买过一次之后不再出现，存在本机）。
/// </summary>
public class ItemCard
{
    public const int Queue = 4040;
    public float handRange = 0.42f, nearRange = 1.6f;
    const string BoughtKey = "ui.hint.bought";

    public UiPanel Panel { get; private set; }
    /// <summary>卡片现在说的是哪件商品（没显示是 null）。</summary>
    public ShopItem Target { get; private set; }

    readonly GameUi _ui;
    TextMeshPro _title, _body, _how;
    Vector2 _size;
    bool _withHow;
    float _lostFor;

    public ItemCard(GameUi ui) => _ui = ui;

    /// <summary>商品的名字和一句话说明。</summary>
    public static (string title, string body) Describe(ShopItem item)
    {
        if (item.magnet != null)
            return ("COIN MAGNET", "Hold TRIGGER to pull in nearby coins. Let go to drop them.");
        if (item.visor != null)
            return ("LASER VISOR", "Put it on. Look at a thief and it fires. A or X fires anywhere.");
        if (item.bow != null)
            return ("THUNDER BOW", "GRIP the string, pull back, let go. Lightning chains between thieves.");
        if (item.hammer != null)
            return ("STONE HAMMER", "Swing it at thieves. Slam any surface for a shockwave.");
        if (item.gun != null)
            return ("REPAIR GUN", "Hold TRIGGER at a hole to rebuild the wall. Runs out.");
        if (item.wand != null)
        {
            switch (item.wand.element)
            {
                case MagicElement.Wind: return ("WIND WAND", "Rapid shots. Charge it to blow thieves away.");
                case MagicElement.Fire: return ("FIRE WAND", "Fireballs. Charge it for a burning beam.");
                default: return (item.wand.element.ToString().ToUpperInvariant() + " WAND", "A new wand for either hand.");
            }
        }
        switch (item.spec.kind)
        {
            case MinionDirector.AllyKind.Collector:
                return ("COLLECTOR", "Picks up dropped coins and puts them back in the wagon.");
            case MinionDirector.AllyKind.Charger:
                return ("CHARGER", "Rams thieves so they drop their coins.");
            default:
                switch (item.spec.element)
                {
                    case MageElement.Wind: return ("WIND MAGE", "Follows the wagon and blows thieves over.");
                    case MageElement.Water: return ("WATER MAGE", "Follows the wagon and slows thieves down.");
                    case MageElement.Earth: return ("EARTH MAGE", "Follows the wagon and stuns thieves.");
                    default: return ("FIRE MAGE", "Follows the wagon and sets thieves on fire.");
                }
        }
    }

    void Build(bool withHow)
    {
        if (Panel != null)
            Object.Destroy(Panel.gameObject);
        _withHow = withHow;
        Panel = UiPanel.Create("ItemCard", Queue, _ui.transform);
        _size = new Vector2(0.27f, withHow ? 0.108f : 0.082f);
        float top = _size.y * 0.5f;
        Panel.AddPlate(_size, 0.018f, 0.003f);
        // 指向红球的小尾巴：一根金色细杆，头上一个圆点
        Panel.AddRect("Stem", new Vector2(0f, -top - 0.016f), new Vector2(0.003f, 0.032f), 0.0015f, UiPanel.Gold, 0);
        Panel.AddDisc("StemDot", new Vector2(0f, -top - 0.034f), 0.006f, UiPanel.Gold, 0);
        _title = Panel.AddText("", new Vector2(0f, top - 0.022f), new Vector2(_size.x - 0.03f, 0.03f), 0.0145f, UiPanel.TextWhite);
        _body = Panel.AddText("", new Vector2(0f, top - 0.054f), new Vector2(_size.x - 0.03f, 0.04f), 0.0098f, UiPanel.TextDim, false);
        if (withHow)
            _how = Panel.AddText($"Reach in and hold <color={UiPanel.GoldHex}>GRIP</color> to buy", new Vector2(0f, -top + 0.017f),
                new Vector2(_size.x - 0.03f, 0.02f), 0.0088f, UiPanel.TextWhite, false);
    }

    public void Tick(Camera cam)
    {
        var market = _ui.market;
        ShopItem best = null;
        if (market != null && market.Inside && market.Goods != null && !_ui.Pause.Paused)
            best = Pick(cam, market.Goods);
        if (best == null)
        {
            // 手挪开、视线移开之后多留一小会儿，免得在边界上闪
            _lostFor += Time.unscaledDeltaTime;
            if (Target != null && (_lostFor > 0.35f || !StillValid(Target)))
            {
                Target = null;
                Panel.Hide();
            }
        }
        else
        {
            _lostFor = 0f;
            // 每次打开游戏都重新教一遍（用户 2026-11-24）：这一次启动里买过了才不再写
            bool withHow = !GameHints.BoughtThisLaunch && market.Goods.Bought == 0;
            if (market.Goods.Bought > 0)
                GameHints.BoughtThisLaunch = true;
            if (Panel == null || withHow != _withHow)
                Build(withHow);
            if (best != Target)
            {
                if (Target != null)
                    Panel.Hide(true);   // 换了一件：重新弹出来
                Target = best;
                Sfx.Play("item_card", best.transform.position);
                var (title, body) = Describe(best);
                _title.text = title;
                _body.text = body;
            }
            Panel.Show();
        }
        if (Target != null && Panel != null && Panel.gameObject.activeSelf)
            Place(cam);
    }

    static bool StillValid(ShopItem item) =>
        item != null && (item.Current == ShopItem.Phase.Sealed || item.Current == ShopItem.Phase.Failed);

    ShopItem Pick(Camera cam, ShopGoods goods)
    {
        // 用户 2026-11-23：走到商品 nearRange 米内就一直显示，不管看不看它；同时在几件的范围里时显示最近的那件
        // （已经显示着的那件有一点优先，免得站在两件中间来回跳）。手伸到球旁边的仍然最优先。
        ShopItem best = null;
        float bestScore = float.MaxValue;
        Vector3 head = cam.transform.position;
        foreach (var item in goods.Items)
        {
            if (!StillValid(item))
                continue;
            Vector3 c = item.Center;
            for (int i = 0; i < 2; i++)
            {
                var s = ControllerHand.Get(i == 0).Read();
                if (!s.tracked)
                    continue;
                float d = Vector3.Distance(s.position, c);
                if (d <= handRange && d - 10f < bestScore)
                {
                    bestScore = d - 10f;
                    best = item;
                }
            }
            Vector3 to = c - head;
            to.y = 0f;   // 按水平距离算：球的高低、玩家的身高不影响
            float dist = to.magnitude;
            if (dist > nearRange)
                continue;
            float score = item == Target ? dist - 0.25f : dist;
            if (score < bestScore)
            {
                bestScore = score;
                best = item;
            }
        }
        return best;
    }

    void Place(Camera cam)
    {
        Vector3 head = cam.transform.position;
        // 尾巴的圆点落在球顶上方一点
        float lift = Target.radius + 0.03f + 0.04f + _size.y * 0.5f;
        Vector3 at = Target.Center + Vector3.up * lift;
        Panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(Flat(at - head), Vector3.up));
    }

    static Vector3 Flat(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
    }
}
