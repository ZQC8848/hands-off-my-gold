using TMPro;
using UnityEngine;

/// <summary>
/// 暂停菜单（用户 2026-11-23）：按手柄上的菜单键打开或关上。
///   标题 PAUSED；一行现在的情况（第几关、车上有多少金币）；三个按钮：继续、重新开始这一关、退出游戏。
/// 打开时游戏停住（Time.timeScale = 0），手柄的扳机和握键不再传给游戏（<see cref="ControllerHand.UiCapture"/>，GameUi 管）：
/// 握着的法杖不会掉也不会开火。用手柄（握着杖就用杖）指着按钮、按扳机确认（指示线和点击也在 GameUi 里）。
///
/// 面板出现在面前 distance 米、略低于视线的地方，朝着玩家，之后固定在房间里不跟头动。
///
/// "重新开始这一关"只在这一关正在进行时能点：火车回到这一关的起点，敌人清掉，车上的金币回到开局的数目，
/// 铁轨不变。到了终点之后（拆铁轨、传送门、逛夜市、长新铁轨）这个按钮是灰的。
/// "退出游戏"要点两下：第一下按钮变成红色的 "QUIT?"，confirmSeconds 秒内再点一下才退出。
/// </summary>
public class PauseMenu
{
    public const int Queue = 4060;
    public float distance = 1.3f, drop = 0.12f;
    public float confirmSeconds = 3f;

    public bool Paused { get; private set; }
    public UiPanel Panel { get; private set; }
    /// <summary>打开、关上的次数（测试用）。</summary>
    public int Opened { get; private set; }

    readonly GameUi _ui;
    UiPanel.Button _resume, _restart, _quit;
    TextMeshPro _info;
    readonly bool[] _menuWas = new bool[2];
    float _quitArmedAt = -1f, _savedScale = 1f;
    int _replaceIn;
    string _infoShown;

    public PauseMenu(GameUi ui) => _ui = ui;

    void Build()
    {
        Panel = UiPanel.Create("PauseMenu", Queue, _ui.transform);
        var size = new Vector2(0.46f, 0.40f);
        Panel.AddPlate(size, 0.035f);
        Panel.AddText("PAUSED", new Vector2(0f, 0.138f), new Vector2(0.42f, 0.07f), 0.042f, UiPanel.TextWhite);
        _info = Panel.AddText("", new Vector2(0f, 0.082f), new Vector2(0.42f, 0.04f), 0.017f, UiPanel.TextWhite);
        var bs = new Vector2(0.34f, 0.058f);
        _resume = Panel.AddButton("RESUME", new Vector2(0f, 0.02f), bs, true, Close);
        _restart = Panel.AddButton("RESTART LEVEL", new Vector2(0f, -0.052f), bs, false, Restart);
        _quit = Panel.AddButton("QUIT", new Vector2(0f, -0.124f), bs, false, Quit);
    }

    // ---------------------------------------------------------------- 每帧

    public void Tick(Camera cam)
    {
        // 菜单键：任何一只手柄上的都算，按下的那一下
        bool pressed = false;
        for (int i = 0; i < 2; i++)
        {
            var s = ControllerHand.Get(i == 0).ReadRaw();
            if (s.menuButton && !_menuWas[i])
                pressed = true;
            _menuWas[i] = s.menuButton;
        }
        if (pressed)
        {
            if (Paused) Close();
            else Open(false);
        }
        if (!Paused)
            return;
        if (_replaceIn > 0 && --_replaceIn == 0)
            Place(cam);
        if (_quitArmedAt >= 0f && Time.unscaledTime - _quitArmedAt > confirmSeconds)
            DisarmQuit();
        Refresh();
    }

    // ---------------------------------------------------------------- 打开、关上

    /// <summary>fromSystem：系统把应用切到后台（摘头显、回主页）时自动暂停。</summary>
    public void Open(bool fromSystem)
    {
        if (Paused)
            return;
        // 开场的黑幕还挡着：这时候打开玩家也看不见
        if (!fromSystem && StartupCurtain.Holding)
            return;
        if (Panel == null)
            Build();
        Paused = true;
        Opened++;
        _savedScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        DisarmQuit();
        _infoShown = null;
        Refresh();
        var cam = Camera.main;
        if (cam != null)
            Place(cam);
        Panel.Show();
        Debug.Log("[PauseMenu] 暂停" + (fromSystem ? "（应用被切到后台）" : ""));
    }

    public void Close()
    {
        if (!Paused)
            return;
        Paused = false;
        Time.timeScale = _savedScale;
        Panel.Hide();
        Debug.Log("[PauseMenu] 继续");
    }

    /// <summary>过几帧把面板重新摆到面前（应用从后台回来时：头的位置要等追踪恢复才准）。</summary>
    public void Replace()
    {
        if (Paused)
            _replaceIn = 20;
    }

    void Place(Camera cam)
    {
        Vector3 head = cam.transform.position;
        Vector3 f = cam.transform.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 1e-4f)
            f = cam.transform.up;   // 正好低着头或者仰着头
        f.y = 0f;
        f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        Vector3 at = head + f * distance + Vector3.down * drop;
        Panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head, Vector3.up));
    }

    // ---------------------------------------------------------------- 内容

    /// <summary>这一关正在进行（火车在跑，或者停在站上）：可以重新开始。</summary>
    public bool CanRestart
    {
        get
        {
            var st = _ui.stations;
            if (st == null || st.BuildVersion <= 0 || st.runner == null || st.runner.Finished)
                return false;
            if (RoomTrackSpawner.WaitingForLook)
                return false;
            if (_ui.rebuilder != null && (_ui.rebuilder.Dismantled || _ui.rebuilder.Building))
                return false;
            if (_ui.portal != null && (_ui.portal.Open || _ui.portal.Pending))
                return false;
            if (_ui.market != null && _ui.market.Inside)
                return false;
            if (GameRun.Instance != null && GameRun.Instance.Over)
                return false;
            return true;
        }
    }

    void Refresh()
    {
        Panel.SetEnabled(_restart, CanRestart);
        var run = GameRun.Instance;
        int level = run != null ? run.Level : (_ui.rebuilder != null ? _ui.rebuilder.Level : 1);
        int coins = _ui.stations != null ? _ui.stations.Loaded : 0;
        string info = (run != null ? $"Level {level} / {run.totalLevels}" : $"Level {level}") + $"     Coins <color={UiPanel.GoldHex}>{coins}</color>";
        if (info != _infoShown)
        {
            _infoShown = info;
            _info.text = info;
        }
    }

    void Restart()
    {
        if (!CanRestart)
            return;
        Close();
        Debug.Log("[PauseMenu] 重新开始这一关");
        _ui.stations.RestartNow();
    }

    void Quit()
    {
        if (_quitArmedAt < 0f)
        {
            _quitArmedAt = Time.unscaledTime;
            _quit.label.text = "QUIT?";
            _quit.color = UiPanel.Danger;
            Panel.Repaint(_quit);
            return;
        }
        Debug.Log("[PauseMenu] 退出游戏");
        Time.timeScale = 1f;
        ControllerHand.UiCapture = false;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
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
