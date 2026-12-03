using TMPro;
using UnityEngine;

/// <summary>
/// 一局结束的结算画面（2026-11-23）：第 5 关打完、敌人走完之后出现。
///   RUN COMPLETE；一枚金币加一个大数字（车上剩下的金币 = 得分，从 0 滚上去）；
///   历史最高分（破了纪录写 NEW BEST）；被偷走多少、打倒多少敌人；两个按钮：再来一局、退出。
/// 游戏不停（雇佣兵还在欢呼），但扳机和握键归界面（GameUi 管）。和暂停菜单一样出现在面前、固定在房间里；
/// 玩家走远了或者转到背后，过一会儿重新摆到面前。
/// </summary>
public class ResultPanel
{
    public const int Queue = 4045;
    public float distance = 1.3f, drop = 0.1f, delay = 1.2f;

    public UiPanel Panel { get; private set; }
    /// <summary>现在显示的得分（滚动中）。</summary>
    public int ShownScore { get; private set; }

    readonly GameUi _ui;
    const float CoinRadius = 0.034f, CoinGap = 0.016f;
    TextMeshPro _score, _best, _stats;
    Transform _row;
    UiPanel.Button _quit;
    GameRun _run;
    float _showAt = -1f, _value, _awayFor, _quitArmedAt = -1f;
    bool _subscribed;

    public ResultPanel(GameUi ui) => _ui = ui;

    void Build()
    {
        Panel = UiPanel.Create("ResultPanel", Queue, _ui.transform);
        var size = new Vector2(0.50f, 0.46f);
        Panel.AddPlate(size, 0.035f);
        Panel.AddText("RUN COMPLETE", new Vector2(0f, 0.176f), new Vector2(0.46f, 0.06f), 0.032f, UiPanel.TextWhite);
        // 金币（外圈深一点、里面亮一点的两个圆）和得分排成一行，整行居中（得分的位数定了之后再挪，见 CenterScore）
        _row = Panel.AddGroup("ScoreRow", new Vector2(0f, 0.092f));
        Panel.AddDisc("Coin", new Vector2(CoinRadius, 0f), CoinRadius, new Color32(0xD9, 0x9A, 0x00, 0xFF), 3, _row);
        Panel.AddDisc("CoinFace", new Vector2(CoinRadius, 0f), CoinRadius * 0.76f, UiPanel.Gold, 4, _row);
        _score = Panel.AddText("0", new Vector2(CoinRadius * 2f + CoinGap + 0.15f, 0f), new Vector2(0.3f, 0.09f), 0.062f, UiPanel.Gold, true, TextAlignmentOptions.Left, _row);
        _best = Panel.AddText("", new Vector2(0f, 0.026f), new Vector2(0.46f, 0.03f), 0.015f, UiPanel.TextWhite);
        _stats = Panel.AddText("", new Vector2(0f, -0.012f), new Vector2(0.46f, 0.03f), 0.0125f, UiPanel.TextDim, false);
        var bs = new Vector2(0.36f, 0.058f);
        Panel.AddButton("PLAY AGAIN", new Vector2(0f, -0.078f), bs, true, PlayAgain);
        _quit = Panel.AddButton("QUIT", new Vector2(0f, -0.15f), bs, false, Quit);
    }

    public void Tick(Camera cam)
    {
        if (_run == null)
            _run = GameRun.Instance;
        if (_run == null)
            return;
        if (!_subscribed)
        {
            _subscribed = true;
            _run.Ended += () => _showAt = Time.unscaledTime + delay;
        }
        if (!_run.Over)
        {
            if (Panel != null && Panel.Shown)
                Panel.Hide();
            _showAt = -1f;
            return;
        }
        if (_showAt >= 0f && Time.unscaledTime >= _showAt && !_ui.Pause.Paused)
        {
            _showAt = -1f;
            Show(cam);
        }
        if (Panel == null || !Panel.Shown)
            return;
        // 得分从 0 滚上去（约 1 秒）
        float dt = Time.unscaledDeltaTime;
        if (_value < _run.Score)
        {
            _value = Mathf.MoveTowards(_value, _run.Score, Mathf.Max(20f, _run.Score) * dt);
            int shown = Mathf.RoundToInt(_value);
            if (shown != ShownScore)
            {
                ShownScore = shown;
                _score.text = shown.ToString();
                Sfx.Play2D("count_tick");
            }
        }
        else if (!_counted)
        {
            // 分数滚到头：一声"叮"；破纪录再加一段
            _counted = true;
            Sfx.Play2D(_run.NewBest ? Sfx.Or("new_best", "count_done") : "count_done");
        }
        if (_quitArmedAt >= 0f && Time.unscaledTime - _quitArmedAt > 3f)
            DisarmQuit();
        // 玩家走远了或者转到背后超过 2 秒：重新摆到面前
        Vector3 to = Panel.transform.position - cam.transform.position;
        bool away = to.magnitude > 2.5f || Vector3.Angle(cam.transform.forward, to) > 75f;
        _awayFor = away ? _awayFor + dt : 0f;
        if (_awayFor > 2f)
        {
            _awayFor = 0f;
            Place(cam);
        }
    }

    void Show(Camera cam)
    {
        if (Panel == null)
            Build();
        _value = 0f;
        ShownScore = 0;
        _score.text = "0";
        _best.text = _run.NewBest
            ? $"<color={UiPanel.GoldHex}>NEW BEST!</color>" + (_run.Best > 0 ? $"   Previous {_run.Best}" : "")
            : $"Best {Mathf.Max(_run.Best, _run.Score)}";
        _stats.text = $"Coins stolen {_run.RunStolen}     Thieves beaten {_run.RunBeaten}";
        CenterScore(_run.Score);
        DisarmQuit();
        Place(cam);
        Panel.Show();
        Sfx.Play2D("ui_panel_open");
        _counted = false;
    }

    bool _counted;

    /// <summary>按最终得分的宽度把"金币 + 数字"这一行摆到正中（滚动时不再挪，免得左右晃）。</summary>
    void CenterScore(int final)
    {
        float textWidth = _score.GetPreferredValues(final.ToString()).x * _score.transform.localScale.x;
        float total = CoinRadius * 2f + CoinGap + textWidth;
        var p = _row.localPosition;
        _row.localPosition = new Vector3(-total * 0.5f, p.y, p.z);
    }

    void Place(Camera cam)
    {
        Vector3 head = cam.transform.position, f = cam.transform.forward;
        f.y = 0f;
        f = f.sqrMagnitude > 1e-4f ? f.normalized : Vector3.forward;
        Vector3 at = head + f * distance + Vector3.down * drop;
        Panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - head, Vector3.up));
    }

    void PlayAgain()
    {
        Panel.Hide();
        _run.NewRun();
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
        Debug.Log("[ResultPanel] 退出游戏");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    void DisarmQuit()
    {
        _quitArmedAt = -1f;
        _quit.label.text = "QUIT";
        _quit.color = UiPanel.ButtonGrey;
        Panel.Repaint(_quit);
    }
}
