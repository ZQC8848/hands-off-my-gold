using TMPro;
using UnityEngine;

/// <summary>
/// 每关开始时的横幅（2026-11-23）："LEVEL 2 / 5"，最后一关是 "FINAL LEVEL"。
/// 车站摆好、火车发车的那一刻出现在视线前面偏上的地方，慢慢跟着头，holdSeconds 秒后淡出。
/// 重新开始这一关时也出现一次。
/// </summary>
public class LevelBanner
{
    public const int Queue = 4025;
    public float holdSeconds = 2.6f;

    public UiPanel Panel { get; private set; }
    /// <summary>上一次显示的文字（测试用）。</summary>
    public string LastText { get; private set; }

    readonly GameUi _ui;
    TextMeshPro _text;
    int _version = -1;
    float _hideAt = -1f;
    Vector3 _at;

    public LevelBanner(GameUi ui) => _ui = ui;

    void Build()
    {
        Panel = UiPanel.Create("LevelBanner", Queue, _ui.transform);
        var size = new Vector2(0.30f, 0.07f);
        Panel.AddPlate(size, size.y * 0.5f, 0.003f);
        _text = Panel.AddText("", Vector2.zero, size, 0.024f, UiPanel.TextWhite);
        Panel.fadeSeconds = 0.25f;
    }

    public void Tick(Camera cam)
    {
        var st = _ui.stations;
        var run = GameRun.Instance;
        if (st == null || run == null)
            return;
        if (st.BuildVersion != _version)
        {
            bool first = _version < 0 && st.BuildVersion == 0;
            _version = st.BuildVersion;
            if (!first && st.BuildVersion > 0)
            {
                if (Panel == null)
                    Build();
                LastText = run.IsFinalLevel ? "FINAL LEVEL" : $"LEVEL {run.Level} / {run.totalLevels}";
                _text.text = run.IsFinalLevel ? $"<color={UiPanel.GoldHex}>FINAL LEVEL</color>" : $"LEVEL <color={UiPanel.GoldHex}>{run.Level}</color> / {run.totalLevels}";
                _at = Want(cam);
                Panel.Show();
                Sfx.Play2D(run.IsFinalLevel ? Sfx.Or("final_level", "level_banner") : "level_banner");
                _hideAt = Time.unscaledTime + holdSeconds;
            }
        }
        if (Panel == null || !Panel.gameObject.activeSelf)
            return;
        if (_hideAt >= 0f && (Time.unscaledTime >= _hideAt || _ui.Pause.Paused))
        {
            _hideAt = -1f;
            Panel.Hide();
        }
        _at = Vector3.Lerp(_at, Want(cam), 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime));
        Panel.transform.SetPositionAndRotation(_at, Quaternion.LookRotation(_at - cam.transform.position, Vector3.up));
    }

    static Vector3 Want(Camera cam) => cam.transform.position + cam.transform.forward * 1.1f + Vector3.up * 0.16f;
}
