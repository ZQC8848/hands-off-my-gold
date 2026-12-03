using TMPro;
using UnityEngine;

/// <summary>
/// 房间不合适时的提示（用户 2026-11-23）：开场检查房间（<see cref="RoomTrackSpawner.RoomChecked"/>）的结果是"拒绝"时出现——
/// 房间太小、太窄、家具太多、铺不出铁轨。这时没有铁轨也不会发车，以前玩家只看到一个空房间。
///   标题（哪种情况）；一行说明，带上量到的面积；一行建议；两个按钮：重新扫描房间、退出游戏。
/// 和结算画面一样出现在面前、固定在房间里，玩家走远了或者转到背后过一会儿重新摆到面前。
/// 开场的黑幕拉开之后才出现；暂停菜单开着时让给暂停菜单。
/// "重新扫描"直接执行（这时没有进度可丢）；"退出"要点两下。
/// </summary>
public class RoomNotice
{
    public const int Queue = 4050;
    public float distance = 1.3f, drop = 0.1f;

    public UiPanel Panel { get; private set; }
    /// <summary>这次开场房间被拒绝了（面板该显示）。</summary>
    public bool Wanted => _fit != null;

    readonly GameUi _ui;
    RoomFit _fit;
    TextMeshPro _title, _body;
    UiPanel.Button _rescan, _quit;
    float _awayFor, _quitArmedAt = -1f;
    bool _scanning;

    public RoomNotice(GameUi ui)
    {
        _ui = ui;
        RoomTrackSpawner.RoomChecked += OnRoomChecked;
    }

    public void Dispose() => RoomTrackSpawner.RoomChecked -= OnRoomChecked;

    void OnRoomChecked(RoomFit fit) => Set(fit);

    /// <summary>fit 是"拒绝"就显示，否则收起（测试也从这里进）。</summary>
    public void Set(RoomFit fit)
    {
        _fit = fit != null && fit.tier == RoomFit.Tier.Rejected ? fit : null;
        if (_fit != null)
            Debug.Log($"[RoomNotice] 房间不合适：{_fit.reason}，地板 {_fit.floorArea:F1} m²，可用 {_fit.usableArea:F1} m²");
        if (_fit == null && Panel != null && Panel.Shown)
            Panel.Hide();
    }

    public static string Title(RoomFit.Reason r) => r switch
    {
        RoomFit.Reason.TooNarrow => "SPACE TOO NARROW",
        RoomFit.Reason.TooCluttered => "TOO MUCH FURNITURE",
        RoomFit.Reason.NoRoute => "NO ROOM FOR TRACK",
        _ => "ROOM TOO SMALL",
    };

    public static string Body(RoomFit f)
    {
        string gold = UiPanel.GoldHex;
        return f.reason switch
        {
            RoomFit.Reason.TooNarrow => $"The track needs a spot at least <color={gold}>2 m</color> wide.",
            RoomFit.Reason.TooCluttered => $"Furniture leaves only <color={gold}>{f.usableArea:F1} m²</color> of open floor.",
            RoomFit.Reason.NoRoute => "No route fits between the walls and the furniture.",
            _ => $"This room has <color={gold}>{f.floorArea:F1} m²</color> of floor. The game needs about <color={gold}>3 x 3 m</color> of open floor.",
        };
    }

    void Build()
    {
        Panel = UiPanel.Create("RoomNotice", Queue, _ui.transform);
        var size = new Vector2(0.54f, 0.472f);
        Panel.AddPlate(size, 0.035f);
        _title = Panel.AddText("", new Vector2(0f, 0.178f), new Vector2(0.50f, 0.06f), 0.027f, UiPanel.TextWhite);
        _body = Panel.AddText("", new Vector2(0f, 0.112f), new Vector2(0.47f, 0.06f), 0.0155f, UiPanel.TextWhite, false);
        Panel.AddText("Clear some floor or move to a bigger room, then rescan.", new Vector2(0f, 0.058f), new Vector2(0.47f, 0.03f), 0.0125f, UiPanel.TextDim, false);
        var bs = new Vector2(0.36f, 0.058f);
        _rescan = Panel.AddButton("RESCAN ROOM", new Vector2(0f, -0.016f), bs, true, Rescan);
        // 手动调整房间（用户 2026-11-24）：家具盒子扫大了导致铺不出铁轨时，改一下可能就能玩，见 RoomEditor
        Panel.AddButton("ADJUST ROOM", new Vector2(0f, -0.088f), bs, false, () => RoomEditor.Open());
        _quit = Panel.AddButton("QUIT", new Vector2(0f, -0.160f), bs, false, Quit);
    }

    public void Tick(Camera cam)
    {
        bool want = _fit != null && !StartupCurtain.Holding && !_ui.Pause.Paused && !RoomEditor.IsOpen;   // 调整房间时让开
        if (!want)
        {
            if (Panel != null && Panel.Shown && !_scanning)
                Panel.Hide();
            return;
        }
        if (Panel == null)
            Build();
        if (!Panel.Shown)
        {
            _title.text = Title(_fit.reason);
            _body.text = Body(_fit);
            DisarmQuit();
            Place(cam);
            Panel.Show();
            Sfx.Play2D("ui_error");
        }
        if (_quitArmedAt >= 0f && Time.unscaledTime - _quitArmedAt > 3f)
            DisarmQuit();
        Panel.SetEnabled(_rescan, !_scanning);
        Panel.SetEnabled(_quit, !_scanning);
        // 玩家走远了或者转到背后超过 2 秒：重新摆到面前
        Vector3 to = Panel.transform.position - cam.transform.position;
        bool away = to.magnitude > 2.5f || Vector3.Angle(cam.transform.forward, to) > 75f;
        _awayFor = away ? _awayFor + Time.unscaledDeltaTime : 0f;
        if (_awayFor > 2f)
        {
            _awayFor = 0f;
            Place(cam);
        }
    }

    void Place(Camera cam)
    {
        Vector3 head = cam.transform.position, f = cam.transform.forward;
        f.y = 0f;
        f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        Vector3 at = head + f * distance + Vector3.down * drop;
        Panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head, Vector3.up));
    }

    async void Rescan()
    {
        if (_scanning)
            return;
        _scanning = true;
        _rescan.label.text = "SCANNING...";
        bool ok = await _ui.RescanRoom();
        _scanning = false;
        if (!ok && Panel != null)
        {
            _rescan.label.text = "RESCAN ROOM";
            Sfx.Play2D("ui_error");
            _awayFor = 3f;   // 从系统界面回来：下一帧重新摆到面前
        }
    }

    void Quit()
    {
        if (_quitArmedAt < 0f)
        {
            _quitArmedAt = Time.unscaledTime;
            _quit.label.text = "QUIT?";
            _quit.color = UiPanel.Danger;
            Panel.Repaint(_quit);
            Sfx.Play2D("ui_confirm_arm");
            return;
        }
        GameUi.QuitGame();
    }

    void DisarmQuit()
    {
        if (_quit == null)
            return;
        _quitArmedAt = -1f;
        _quit.label.text = "QUIT";
        _quit.color = UiPanel.ButtonGrey;
        Panel.Repaint(_quit);
    }
}
