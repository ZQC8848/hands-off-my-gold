using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 操作提示（用户 2026-11-23）：贴在东西旁边的小胶囊，一两个词，按键名是金色的。
/// 每次打开游戏都重新教一遍（用户 2026-11-24；以前做过一次就存在本机、再也不出现）：一次启动里做过就不再出现，重新载入场景不重来。
///   find    开场等玩家看向火车，等了 findDelay 秒还没看到："Look around to find the train"，跟在视线前面
///   grip    悬着的法杖还没被握过："GRIP to hold the wand"，在杖的上方
///   fire    握着杖还没开过火："TRIGGER to shoot a fireball"，在杖尖上方
///   charge  发过火球之后（用户 2026-11-23）、还没放过火柱："Hold TRIGGER for a fire beam"，在杖尖上方；累计显示 chargeSeconds 秒后也算看过了
///   portal  传送门立着、还没进去过："Walk through to the night market"，在门框上方
/// 怎么买东西的提示写在商品说明卡片里（<see cref="ItemCard"/>）。
/// 胶囊朝着玩家，离得远时按距离放大，字看起来差不多一样大。暂停时都收起来。
/// </summary>
public class GameHints
{
    public const int Queue = 4020;
    public float findDelay = 6f, chargeSeconds = 25f;

    class Hint
    {
        public string key, text;
        public bool persist;
        public UiPanel panel;
        public bool done;
        public float shownFor;
    }

    readonly GameUi _ui;
    readonly Dictionary<string, Hint> _hints = new();
    float _waitedForLook;
    Vector3 _findAt;
    bool _findPlaced;

    /// <summary>现在显示着的提示的名字（没有是 null；测试用）。</summary>
    public string Showing { get; private set; }

    public GameHints(GameUi ui)
    {
        _ui = ui;
        string gold = UiPanel.GoldHex;
        Add("find", $"Look around to find the <color={gold}>train</color>", false);
        Add("grip", $"<color={gold}>GRIP</color> to hold the wand", true);
        Add("fire", $"<color={gold}>TRIGGER</color> to shoot a fireball", true);
        Add("charge", $"Hold <color={gold}>TRIGGER</color> for a fire beam", true);
        Add("portal", $"Walk through to the <color={gold}>night market</color>", true);
    }

    void Add(string key, string text, bool persist)
    {
        _hints[key] = new Hint { key = key, text = text, persist = persist, done = persist && s_Done.Contains(key) };
    }

    /// <summary>这一次启动里已经做过的提示。</summary>
    static readonly HashSet<string> s_Done = new();
    /// <summary>这一次启动里买过东西了（商品卡片上"怎么买"那一行不用再写，见 ItemCard）。</summary>
    public static bool BoughtThisLaunch;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_Done.Clear();
        BoughtThisLaunch = false;
    }

    /// <summary>把"已经看过"的记录都清掉，提示重新出现（测试、演示前用）。</summary>
    public void ResetAll()
    {
        foreach (var h in _hints.Values)
        {
            h.done = false;
            h.shownFor = 0f;
        }
        s_Done.Clear();
        BoughtThisLaunch = false;
    }

    public bool IsDone(string key) => _hints[key].done;

    void Done(string key, bool chime = true)
    {
        var h = _hints[key];
        if (h.done)
            return;
        h.done = true;
        if (chime)
            Sfx.Play2D("hint_done");
        if (h.persist)
            s_Done.Add(key);
    }

    UiPanel Build(Hint h)
    {
        var p = UiPanel.Create("Hint " + h.key, Queue, _ui.transform);
        const float cap = 0.011f, height = 0.036f;
        var t = p.AddText(h.text, Vector2.zero, new Vector2(0.6f, height), cap, UiPanel.TextWhite);
        t.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        t.ForceMeshUpdate();
        float width = t.preferredWidth * t.transform.localScale.x + 0.034f;
        p.AddPlate(new Vector2(width, height), height * 0.5f, 0.002f);
        return p;
    }

    public void Tick(Camera cam)
    {
        float dt = Time.unscaledDeltaTime;
        Vector3 head = cam.transform.position;
        string show = null;
        Vector3 at = Vector3.zero;
        // 暂停、开场黑幕、结算画面开着的时候都不显示
        bool paused = _ui.Pause.Paused || StartupCurtain.Holding || RoomEditor.Blocking || RoomEditor.IsOpen || (GameRun.Instance != null && GameRun.Instance.Over);

        // ---- 现在的状态
        Wand held = null, floating = null;
        int shots = 0, charged = 0;
        foreach (var w in Wand.All)
        {
            if (w == null || !w.isActiveAndEnabled)
                continue;
            shots += w.ShotsFired;
            charged += w.BeamsFired + w.BlastsFired;
            if (w.Held)
                held = w;
            else if (w.owned && w.Visible && floating == null)
                floating = w;
        }
        if (held != null) Done("grip");
        if (shots > 0) Done("fire");
        if (charged > 0) Done("charge");
        var portal = _ui.portal;
        var market = _ui.market;
        if (portal != null && portal.Entered) Done("portal");

        // ---- 挑一条（同一时刻只显示一条）
        if (RoomTrackSpawner.WaitingForLook)
        {
            _waitedForLook += paused ? 0f : dt;
            if (_waitedForLook >= findDelay)
            {
                show = "find";
                // 跟在视线前面偏下的地方，慢慢跟
                Vector3 f = cam.transform.forward;
                Vector3 want = head + f * 0.9f + Vector3.down * 0.16f;
                _findAt = _findPlaced ? Vector3.Lerp(_findAt, want, 1f - Mathf.Exp(-3f * dt)) : want;
                _findPlaced = true;
                at = _findAt;
            }
        }
        else
        {
            _waitedForLook = 0f;
            _findPlaced = false;
            bool inMarket = market != null && market.Inside;
            if (!_hints["grip"].done && held == null && floating != null && !inMarket)
            {
                show = "grip";
                // 杖悬着时会慢慢转：提示挂在杖身中点的正上方，比握把和杖尖里高的那个再高一点
                Vector3 mid = (floating.Grip + floating.Tip) * 0.5f;
                at = new Vector3(mid.x, Mathf.Max(floating.Grip.y, floating.Tip.y) + 0.07f, mid.z);
            }
            else if (held != null && !_hints["fire"].done)
            {
                show = "fire";
                at = held.Tip + Vector3.up * 0.08f;
            }
            else if (held != null && !_hints["charge"].done)
            {
                show = "charge";
                at = held.Tip + Vector3.up * 0.08f;
            }
            else if (portal != null && portal.Open && !portal.Entered && !inMarket && !_hints["portal"].done)
            {
                show = "portal";
                at = portal.DoorTop + Vector3.up * 0.14f;
            }
        }
        if (paused)
            show = null;

        // ---- 显示、摆位置
        Showing = show;
        foreach (var h in _hints.Values)
        {
            if (h.key != show)
            {
                if (h.panel != null && h.panel.Shown)
                    h.panel.Hide();
                continue;
            }
            if (h.panel == null)
                h.panel = Build(h);
            if (!h.panel.Shown)
                Sfx.Play2D("hint_show");
            h.panel.Show();
            h.shownFor += dt;
            float dist = Vector3.Distance(head, at);
            h.panel.SetScale(Mathf.Clamp(dist / 0.7f, 1f, 5f));
            h.panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head, Vector3.up));
        }
        // 蓄力的提示看够了也算看过（不是每个人都会去蓄力）
        if (show == "charge" && _hints["charge"].shownFor >= chargeSeconds)
            Done("charge", false);
    }
}
