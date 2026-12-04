using UnityEngine;

/// <summary>
/// 商人头上的对话气泡（用户 2026-12-03）：玩家在夜市里走到商人 nearRange 米内（水平距离）时冒出来，
/// 提醒怎么买东西 —— 手伸进红球里、按住握键。走开就收起。气泡跟着商人、朝着玩家。
/// 和商品说明卡片（<see cref="ItemCard"/>）是同一套平面界面；卡片说的是"这件是什么"，气泡说的是"怎么买"。
/// </summary>
public class MerchantBubble
{
    public const int Queue = 4038;
    public float nearRange = 2.4f, leaveRange = 2.8f;
    /// <summary>气泡底下的小尾巴离商人头顶多高（米）。</summary>
    public float lift = 0.10f;

    public UiPanel Panel { get; private set; }
    public bool Shown => Panel != null && Panel.Shown;

    readonly GameUi _ui;
    Vector2 _size;
    Transform _merchant;
    float _headTop;

    public MerchantBubble(GameUi ui) => _ui = ui;

    void Build()
    {
        Panel = UiPanel.Create("MerchantBubble", Queue, _ui.transform);
        // 比商品卡片大一号：气泡在 2 米多外就出现，字要在那个距离看得清
        _size = new Vector2(0.46f, 0.135f);
        float top = _size.y * 0.5f;
        Panel.AddPlate(_size, 0.028f, 0.0035f);
        // 指向商人的小尾巴
        Panel.AddRect("Stem", new Vector2(0f, -top - 0.02f), new Vector2(0.003f, 0.04f), 0.0015f, UiPanel.Gold, 0);
        Panel.AddDisc("StemDot", new Vector2(0f, -top - 0.042f), 0.006f, UiPanel.Gold, 0);
        Panel.AddText("WELCOME!", new Vector2(0f, top - 0.034f), new Vector2(_size.x - 0.04f, 0.04f), 0.020f, UiPanel.TextWhite);
        Panel.AddText($"Reach into a <color=#FF5A5A>red sphere</color> and hold <color={UiPanel.GoldHex}>GRIP</color> to buy.",
            new Vector2(0f, top - 0.088f), new Vector2(_size.x - 0.04f, 0.06f), 0.0140f, UiPanel.TextWhite, false);
    }

    public void Tick(Camera cam)
    {
        var market = _ui.market;
        Transform m = market != null && market.Inside && !_ui.Pause.Paused ? market.Merchant : null;
        bool want = false;
        if (m != null)
        {
            if (m != _merchant)
            {
                // 换了一个商人（夜市每次逛都重新搭）：量一下它的头顶有多高
                _merchant = m;
                _headTop = 0.3f;
                bool any = false;
                var b = new Bounds(m.position, Vector3.zero);
                foreach (var r in m.GetComponentsInChildren<Renderer>())
                {
                    if (r is ParticleSystemRenderer) continue;
                    if (!any) { b = r.bounds; any = true; }
                    else b.Encapsulate(r.bounds);
                }
                if (any) _headTop = Mathf.Clamp(b.max.y - m.position.y, 0.1f, 1.2f);
            }
            Vector3 to = m.position - cam.transform.position;
            to.y = 0f;
            want = to.magnitude <= (Shown ? leaveRange : nearRange);
        }
        if (!want)
        {
            if (Shown) Panel.Hide();
            return;
        }
        if (Panel == null)
            Build();
        if (!Panel.Shown)
        {
            Sfx.Play("item_card", m.position);
            Panel.Show();
        }
        Vector3 head = cam.transform.position;
        Vector3 at = m.position + Vector3.up * (_headTop + lift + 0.048f + _size.y * 0.5f);
        Vector3 f = at - head;
        if (f.sqrMagnitude < 1e-4f) f = cam.transform.forward;
        Panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(f, Vector3.up));
    }
}
