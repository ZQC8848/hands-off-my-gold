using TMPro;
using UnityEngine;

/// <summary>
/// 游戏里的平面界面的总入口（用户 2026-11-23）：暂停菜单、商品说明、操作提示。
/// 样子统一用 <see cref="UiPanel"/>（深色圆角板、金色描边）。场景里放一个，材质和字体由 CallMeMerlin/Setup Game UI 填好。
///
/// 这个脚本自己只做三件事：把材质和字体交给 UiPanel；每帧驱动三块界面；画手柄指向面板的那条线。
/// </summary>
public class GameUi : MonoBehaviour
{
    [Header("样子（CallMeMerlin/Setup Game UI 填）")]
    public Material panelMaterial;
    public TMP_FontAsset font;
    [Tooltip("文字的材质：字体自带材质的副本，着色器换成画在最前面的那种（TextMeshPro/Mobile/Distance Field Overlay）。")]
    public Material textMaterial;

    [Header("游戏里的东西")]
    public TrackStations stations;
    public TrackRebuilder rebuilder;
    public ShopPortal portal;
    public NightMarket market;
    public RoomTrackSpawner spawner;

    public PauseMenu Pause { get; private set; }
    public ItemCard Card { get; private set; }
    public GameHints Hints { get; private set; }
    public ResultPanel Result { get; private set; }
    public LevelBanner Banner { get; private set; }
    public RoomNotice Notice { get; private set; }
    public MerchantBubble Bubble { get; private set; }

    public static GameUi Instance { get; private set; }

    LineRenderer[] _lines;
    Transform[] _dots;
    Material _lineMat;

    void Awake()
    {
        Instance = this;
        UiPanel.PanelMaterial = panelMaterial;
        UiPanel.Font = font;
        UiPanel.TextMaterial = textMaterial;
        if (!UiPanel.Ready)
        {
            Debug.LogWarning("[GameUi] 缺材质或字体，界面不显示。先运行 CallMeMerlin/Setup Game UI");
            enabled = false;
            return;
        }
        if (stations == null) stations = FindFirstObjectByType<TrackStations>();
        if (rebuilder == null) rebuilder = FindFirstObjectByType<TrackRebuilder>();
        if (portal == null) portal = FindFirstObjectByType<ShopPortal>();
        if (market == null) market = FindFirstObjectByType<NightMarket>();
        if (spawner == null) spawner = FindFirstObjectByType<RoomTrackSpawner>();
        Pause = new PauseMenu(this);
        Card = new ItemCard(this);
        Hints = new GameHints(this);
        Result = new ResultPanel(this);
        Banner = new LevelBanner(this);
        Notice = new RoomNotice(this);
        Bubble = new MerchantBubble(this);
        BuildPointers();
    }

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        // 退出场景时别把暂停留下
        if (Pause != null && Pause.Paused)
            Time.timeScale = 1f;
        ControllerHand.UiCapture = false;
        Notice?.Dispose();
        if (_lineMat != null) Destroy(_lineMat);
    }

    void Update()
    {
        var cam = Camera.main;
        if (cam == null)
            return;
        Pause.Tick(cam);
        Result.Tick(cam);
        Card.Tick(cam);
        Hints.Tick(cam);
        Banner.Tick(cam);
        Notice.Tick(cam);
        Bubble.Tick(cam);
        // 有能点的面板开着（暂停菜单、结算）：扳机和握键归界面，游戏读到的停在打开那一刻
        ControllerHand.UiCapture = ActivePanel != null;
        TickPointers();
    }

    void OnApplicationPause(bool paused)
    {
        // 摘下头显、回到系统界面：自动暂停，回来时菜单在面前
        if (Pause == null || Application.isEditor)
            return;
        if (paused)
            Pause.Open(true);
        else
            Pause.Replace();
    }

    // ---------------------------------------------------------------- 手柄指向面板的线

    const int PointerQueue = 4095;

    void BuildPointers()
    {
        _lineMat = new Material(panelMaterial) { renderQueue = PointerQueue };
        _lines = new LineRenderer[2];
        _dots = new Transform[2];
        var dotMesh = UiPanel.RoundedRect(Vector2.one * 0.014f, 0.007f, Color.white);
        for (int i = 0; i < 2; i++)
        {
            var go = new GameObject(i == 0 ? "UiPointer L" : "UiPointer R");
            go.layer = UiPanel.Layer;
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = _lineMat;
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.widthMultiplier = 0.004f;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            Color a = UiPanel.Linear(new Color(1f, 1f, 1f, 0.15f)), b = UiPanel.Linear(new Color(1f, 1f, 1f, 0.9f));
            lr.startColor = a;
            lr.endColor = b;
            lr.enabled = false;
            _lines[i] = lr;
            var dot = new GameObject("Dot");
            dot.layer = UiPanel.Layer;
            dot.transform.SetParent(go.transform, false);
            dot.AddComponent<MeshFilter>().sharedMesh = dotMesh;
            dot.AddComponent<MeshRenderer>().sharedMaterial = _lineMat;
            dot.SetActive(false);
            _dots[i] = dot.transform;
        }
    }

    /// <summary>这只手指向界面的射线：握着杖就沿着杖，空手沿着手柄。</summary>
    public static Ray PointerRay(bool left, ControllerHand.State s)
    {
        var wand = Wand.HeldIn(left);
        if (wand != null && wand.AimDirection.sqrMagnitude > 0.5f)
            return new Ray(wand.Tip, wand.AimDirection);
        return new Ray(s.position, s.rotation * Vector3.forward);
    }

    /// <summary>
    /// 重新扫描房间：拉起系统的房间扫描，扫完重新载入场景，按新的房间从第一关开始。
    /// 没扫成返回 false，游戏不变；扫成了场景随即重新载入（返回 true 时调用的人不用再做什么）。
    /// </summary>
    public async System.Threading.Tasks.Task<bool> RescanRoom()
    {
        var walls = FindFirstObjectByType<RoomWalls>();
        if (walls == null)
        {
            Debug.LogWarning("[GameUi] 场景里没有 RoomWalls，不能重新扫描");
            return false;
        }
        Debug.Log("[GameUi] 重新扫描房间");
        bool ok;
        try { ok = await walls.Rescan(); }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[GameUi] 重新扫描出错：{e.Message}");
            ok = false;
        }
        if (!ok || this == null)
            return false;
        Debug.Log("[GameUi] 扫描完成，重新载入场景");
        Time.timeScale = 1f;
        ControllerHand.UiCapture = false;
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        UnityEngine.SceneManagement.SceneManager.LoadScene(scene.buildIndex >= 0 ? scene.name : scene.path);
        return true;
    }

    public static void QuitGame()
    {
        Debug.Log("[GameUi] 退出游戏");
        Time.timeScale = 1f;
        ControllerHand.UiCapture = false;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    /// <summary>现在能点的那块面板：暂停菜单优先，其次是房间提示，再其次是结算。没有是 null。</summary>
    public UiPanel ActivePanel
    {
        get
        {
            if (Pause.Paused && Pause.Panel != null && Pause.Panel.Shown)
                return Pause.Panel;
            if (Notice.Panel != null && Notice.Panel.Shown)
                return Notice.Panel;
            if (Result.Panel != null && Result.Panel.Shown)
                return Result.Panel;
            return null;
        }
    }

    UiPanel _lastActive;
    readonly bool[] _triggerWas = new bool[2];

    void TickPointers()
    {
        var panel = ActivePanel;
        if (panel != _lastActive)
        {
            // 换了一块面板（或者刚打开）：扳机可能正按着，要松开再按才算点击
            if (_lastActive != null)
                _lastActive.SetHovered(null);
            _lastActive = panel;
            _triggerWas[0] = _triggerWas[1] = true;
        }
        UiPanel.Button hovered = null;
        for (int i = 0; i < 2; i++)
        {
            bool left = i == 0;
            bool hit = false;
            if (panel != null)
            {
                var hand = ControllerHand.Get(left);
                var s = hand.ReadRaw();
                if (s.tracked)
                {
                    UiPanel.Button button = null;
                    var ray = PointerRay(left, s);
                    if (panel.Raycast(ray, out float d, out button))
                    {
                        hit = true;
                        Vector3 end = ray.GetPoint(d);
                        _lines[i].SetPosition(0, ray.origin);
                        _lines[i].SetPosition(1, end);
                        _dots[i].SetPositionAndRotation(end, panel.transform.rotation);
                        if (button != null)
                            hovered = button;
                    }
                    // 扳机按下的那一下算点击
                    bool down = s.triggerDown;
                    if (down && !_triggerWas[i] && button != null && button.enabled && panel.Alpha > 0.9f)
                    {
                        hand.Haptic(0.5f, 0.03f);
                        Sfx.Play2D("ui_click");
                        _triggerWas[i] = true;
                        button.onClick?.Invoke();
                        // 点了之后面板可能关了、换了：这一帧到此为止
                        if (ActivePanel != panel)
                        {
                            _lines[i].enabled = false;
                            _dots[i].gameObject.SetActive(false);
                            return;
                        }
                    }
                    _triggerWas[i] = down;
                }
            }
            if (_lines[i].enabled != hit)
            {
                _lines[i].enabled = hit;
                _dots[i].gameObject.SetActive(hit);
            }
        }
        if (panel != null)
        {
            if (hovered != null && hovered != _lastHovered)
                Sfx.Play2D("ui_hover");
            panel.SetHovered(hovered);
        }
        _lastHovered = hovered;
    }

    object _lastHovered;
}
