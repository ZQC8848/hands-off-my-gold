using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 手动调整房间（用户 2026-11-24）：系统扫描个别墙、个别家具不准时，玩家自己改。入口在暂停菜单和"房间不合适"的提示上。
/// 做法照 Quest 3 的房间设置：扫描自动给出盒子，选中之后出现拖拽手柄，用射线指着拖。
///
/// 打开时游戏停住，房间的轮廓、墙和家具盒子画成线框叠在透视画面上（画在界面那一层，不做深度测试）。
///  - 射线指着盒子或墙扣扳机：选中。
///  - 盒子的手柄：四个侧面各一个（沿法线推拉，只动这一面）、顶面一个（改高度）、一个转向的手柄；指着盒子本体拖是平移。
///  - 盒子的角：选中后顶面四个角各一个手柄，拖它同时改相邻两个面（对角不动，盒子还是长方体）。
///  - 墙的手柄：墙中间一个，沿法线推拉整面墙，相邻的墙角跟着延伸。
///  - 墙角：每个墙角在地板上有一个手柄，在地面上自由挪这个顶点（能改墙的角度）。相邻的墙差不多回到原来的方向、
///    或者和再隔壁的墙成直角时吸过去（按住握键不吸）。挪完轮廓自己交叉、或者墙太短就不动。
///  - 墙高：天花板中间一个手柄，上下拖，全屋一个值。
///  - 拖的时候按 1 厘米吸附；按住握键是精细模式（移动量四分之一）。
///  - 碰一下对齐：把手柄贴到真实的桌边、墙面上按 A / X，离手柄最近的那个面直接移到手柄的位置；
///    贴着选中盒子的角（12 厘米内）、或者墙角（25 厘米内）按，是把那个角移过来。
///  - 面板：ADD BOX（指着地板扣扳机放一个新盒子）、TYPE（可跨越 / 只能绕开 / 忽略）、DELETE、UNDO、RESET（回到扫描的原样）、
///    CANCEL、DONE（保存，重新载入场景，按改过的房间从头搭）。
/// 改的是 <see cref="RoomEdits.Current"/> 的一份复制品，保存和下次启动套用都在 <see cref="RoomEdits"/>。
///
/// 开场流程（用户 2026-11-24）：每次打开游戏，房间整理好、黑幕拉开之后先不开始游戏，而是进"核对房间"：
/// 线框叠在透视画面上，面板问房间和盒子对不对得上 —— LOOKS GOOD（开始）、ADJUST（进上面的调整）、RESCAN（重新扫描）。
/// 确认之后弹一块提示：左手柄的菜单键随时能打开菜单；点 GOT IT 游戏才开始（火车等玩家看过来、操作提示照常出现）。
/// 这期间 <see cref="Blocking"/> 为 true，<see cref="RoomTrackSpawner"/> 不发车、操作提示不出现。
/// 一次启动里只走一遍：调整完重新载入场景后不再核对（只补还没看过的菜单键提示）；房间被判"不合适"时由 RoomNotice 处理，不走这里。
/// 没做的：增删墙角、盒子变成不规则形状、改完之后"铁轨铺不铺得出来"的实时检查。
/// </summary>
public class RoomEditor : MonoBehaviour
{
    public static RoomEditor Instance { get; private set; }
    public static bool IsOpen => Instance != null && Instance._open;

    /// <summary>打开编辑器。没有房间数据（还没整理过房间）时返回 false。</summary>
    public static bool Open()
    {
        if (!RoomEdits.HasRoom || !UiPanel.Ready)
        {
            Debug.LogWarning("[RoomEditor] 还没有房间数据或者界面没准备好，不能调整房间");
            return false;
        }
        if (Instance == null)
            Instance = new GameObject("RoomEditor").AddComponent<RoomEditor>();
        if (Instance._open && Instance._mode != Mode.Edit)
        {
            // 开场核对房间时从暂停菜单点了调整：和点核对面板上的 ADJUST 一样
            Instance.Adjust();
            return true;
        }
        Instance._fromReview = false;
        Instance.Begin(Mode.Edit);
        return true;
    }

    // ---------------------------------------------------------------- 开场流程

    enum Mode { Review, Edit, Tip, Difficulty }
    /// <summary>开场流程里不带线框的两步（选难度、菜单键提示）：游戏里的东西照常显示。</summary>
    static bool Overlay(Mode m) => m == Mode.Tip || m == Mode.Difficulty;

    /// <summary>开场的核对房间、菜单键提示还没走完：游戏先不开始。</summary>
    public static bool Blocking { get; private set; }
    static bool s_Confirmed, s_TipShown, s_DifficultyChosen;   // 这一次启动里：房间确认过了、菜单键提示看过了、难度选过了

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Blocking = s_Confirmed = s_TipShown = s_DifficultyChosen = false;
        RoomTrackSpawner.RoomChecked -= OnRoomChecked;
        RoomTrackSpawner.RoomChecked += OnRoomChecked;
    }

    static void OnRoomChecked(RoomFit fit)
    {
        // 房间不合适：RoomNotice 出面（上面也有调整和重新扫描）。界面没准备好：不拦着游戏
        if ((fit != null && fit.tier == RoomFit.Tier.Rejected) || !UiPanel.Ready || GameUi.Instance == null)
            return;
        if (s_Confirmed && s_TipShown && s_DifficultyChosen)
            return;
        Blocking = true;
        if (Instance == null)
            Instance = new GameObject("RoomEditor").AddComponent<RoomEditor>();
        Instance._pending = true;
    }

    /// <summary>跳过开场流程，直接开始游戏（测试脚本用）。</summary>
    public static void SkipStartFlow()
    {
        s_Confirmed = s_TipShown = s_DifficultyChosen = true;
        if (Instance != null)
        {
            Instance._pending = false;
            if (Instance._open && Instance._mode != Mode.Edit)
                Instance.End();
        }
        Blocking = false;
    }

    /// <summary>现在开着哪一块（测试看）："review" / "edit" / "tip" / ""。</summary>
    public static string ModeName => IsOpen ? Instance._mode.ToString().ToLowerInvariant() : "";

    Mode _mode = Mode.Edit;
    bool _fromReview, _pending, _hiddenForPause, _scanning;
    UiPanel _reviewPanel, _tipPanel, _difficultyPanel;
    UiPanel.Button _rescanBtn;
    UiPanel Active => _mode == Mode.Edit ? _panel : _mode == Mode.Review ? _reviewPanel : _mode == Mode.Difficulty ? _difficultyPanel : _tipPanel;

    void SetMode(Mode mode)
    {
        Sfx.Play2D("ui_panel_open");
        _mode = mode;
        if (_panel == null) BuildPanel();
        if (_reviewPanel == null) BuildFlowPanels();
        foreach (var p in new[] { _panel, _reviewPanel, _tipPanel, _difficultyPanel })
            if (p != Active && p.Shown) p.Hide(true);
        _selBox = _selWall = -1;
        _placing = false;
        _dragKind = -1;
        _triggerWas[0] = _triggerWas[1] = true;
        // 核对、调整时游戏里的东西都藏起来（相机只画界面那一层）；菜单键提示时游戏已经"开始"了，照常显示
        bool hideWorld = !Overlay(mode);
        if (_cam != null && UiPanel.Layer != 0)
        {
            if (hideWorld && !_maskChanged)
            {
                _savedMask = _cam.cullingMask;
                _cam.cullingMask = 1 << UiPanel.Layer;
                _maskChanged = true;
            }
            else if (!hideWorld && _maskChanged)
            {
                _cam.cullingMask = _savedMask;
                _maskChanged = false;
            }
        }
        Active.Show();
        PlacePanel(true);
    }

    void BuildFlowPanels()
    {
        string gold = UiPanel.GoldHex;
        Transform parent = GameUi.Instance != null ? GameUi.Instance.transform : null;
        _reviewPanel = UiPanel.Create("RoomReviewPanel", Queue + 10, parent);
        _reviewPanel.AddPlate(new Vector2(0.62f, 0.25f), 0.03f);
        _reviewPanel.AddText("CHECK YOUR ROOM", new Vector2(0f, 0.088f), new Vector2(0.56f, 0.034f), 0.019f, UiPanel.TextWhite);
        _reviewPanel.AddText($"Look around. Do the <color={gold}>walls</color> and <color={gold}>boxes</color> line up with your real room?",
            new Vector2(0f, 0.038f), new Vector2(0.57f, 0.04f), 0.0115f, UiPanel.TextDim, false);
        var b = new Vector2(0.15f, 0.058f);
        _reviewPanel.AddButton("LOOKS GOOD", new Vector2(-0.165f, -0.05f), new Vector2(0.24f, 0.058f), true, LooksGood);
        _reviewPanel.AddButton("ADJUST", new Vector2(0.04f, -0.05f), b, false, Adjust);
        _rescanBtn = _reviewPanel.AddButton("RESCAN", new Vector2(0.2f, -0.05f), b, false, Rescan);

        _tipPanel = UiPanel.Create("MenuTipPanel", Queue + 10, parent);
        _tipPanel.AddPlate(new Vector2(0.56f, 0.24f), 0.03f);
        _tipPanel.AddText("ONE MORE THING", new Vector2(0f, 0.082f), new Vector2(0.5f, 0.034f), 0.019f, UiPanel.TextWhite);
        _tipPanel.AddText($"Press <color={gold}>MENU</color> on the <color={gold}>left controller</color> any time to pause, rescan or adjust the room.",
            new Vector2(0f, 0.028f), new Vector2(0.5f, 0.05f), 0.0115f, UiPanel.TextDim, false);
        _tipPanel.AddButton("GOT IT", new Vector2(0f, -0.058f), new Vector2(0.24f, 0.058f), true, GotIt);

        // 选难度（用户 2026-12-03）：房间确认之后、菜单键提示之前。上次选的那一档是金色的
        _difficultyPanel = UiPanel.Create("DifficultyPanel", Queue + 10, parent);
        _difficultyPanel.AddPlate(new Vector2(0.62f, 0.25f), 0.03f);
        _difficultyPanel.AddText("CHOOSE DIFFICULTY", new Vector2(0f, 0.088f), new Vector2(0.56f, 0.034f), 0.019f, UiPanel.TextWhite);
        _difficultyPanel.AddText($"Harder means <color={gold}>more thieves</color> at once. The setting stays for the whole run.",
            new Vector2(0f, 0.038f), new Vector2(0.57f, 0.04f), 0.0115f, UiPanel.TextDim, false);
        var db = new Vector2(0.17f, 0.058f);
        var last = GameRun.Current;
        _difficultyPanel.AddButton("EASY", new Vector2(-0.19f, -0.05f), db, last == GameRun.Difficulty.Easy, () => Choose(GameRun.Difficulty.Easy));
        _difficultyPanel.AddButton("NORMAL", new Vector2(0f, -0.05f), db, last == GameRun.Difficulty.Normal, () => Choose(GameRun.Difficulty.Normal));
        _difficultyPanel.AddButton("HARD", new Vector2(0.19f, -0.05f), db, last == GameRun.Difficulty.Hard, () => Choose(GameRun.Difficulty.Hard));
    }

    void Choose(GameRun.Difficulty d)
    {
        s_DifficultyChosen = true;
        GameRun.SetDifficulty(d);
        Debug.Log($"[RoomEditor] 开场：难度选了 {d}");
        NextAfterConfirm();
    }

    void LooksGood()
    {
        s_Confirmed = true;
        Debug.Log("[RoomEditor] 开场：房间确认了");
        NextAfterConfirm();
    }

    void NextAfterConfirm()
    {
        if (!s_DifficultyChosen)
            SetMode(Mode.Difficulty);
        else if (!s_TipShown)
            SetMode(Mode.Tip);
        else
            FinishFlow();
    }

    void Adjust()
    {
        _fromReview = _mode == Mode.Review;
        _undo.Clear();
        SetMode(Mode.Edit);
    }

    async void Rescan()
    {
        if (_scanning || GameUi.Instance == null)
            return;
        _scanning = true;
        _rescanBtn.label.text = "SCANNING";
        // 扫成了场景会重新载入（这个物体跟着没了），新的场景里重新核对
        bool ok = await GameUi.Instance.RescanRoom();
        _scanning = false;
        if (!ok && this != null && _rescanBtn != null)
        {
            _rescanBtn.label.text = "RESCAN";
            if (_open) PlacePanel(true);
        }
    }

    void GotIt()
    {
        Sfx.Play2D("game_start");
        s_TipShown = true;
        Debug.Log("[RoomEditor] 开场：菜单键提示看过了，游戏开始");
        FinishFlow();
    }

    void FinishFlow()
    {
        End();
        Blocking = false;
    }

    const int Queue = 4060;
    const float Snap = 0.01f, MinSize = 0.05f;
    static readonly Color WallColor = new Color(0.55f, 0.8f, 1f, 0.9f), Gold = new Color(1f, 0.78f, 0.1f, 1f);
    static readonly Color Bridge = new Color(0.35f, 0.95f, 0.45f, 0.95f), Block = new Color(1f, 0.6f, 0.2f, 0.95f), Ignore = new Color(0.65f, 0.65f, 0.68f, 0.8f);

    bool _open, _placing, _maskChanged;
    int _savedMask;
    float _savedScale = 1f;
    RoomEdits.Room _room;
    readonly List<RoomEdits.Room> _undo = new();
    Transform _root;
    int _selBox = -1, _selWall = -1;
    public int SelectedBox => _selBox;
    public int SelectedWall => _selWall;
    public RoomEdits.Room Room => _room;
    public int UndoCount => _undo.Count;

    // 手柄：kind 0–3 盒子的四个侧面（+x、−x、+y、−y），4 顶面，5 转向，6 墙，7 盒子本体（平移），
    // 8–11 盒子的四个角，12 墙角（index 是轮廓的第几个顶点），13 墙高
    struct Handle { public Vector3 pos; public int kind, index; }
    readonly List<Handle> _handles = new();
    int _hoverHandle = -1, _dragKind = -1, _dragHand = -1, _dragIndex = -1;
    const float MinWall = 0.3f, MinHeight = 1.8f, MaxHeight = 6f;
    RoomEdits.Room _dragStart;
    Vector2 _dragGrab;
    float _dragParam0, _dragValue0, _dragScale = 1f;
    bool _dragGrip;
    readonly bool[] _triggerWas = { true, true }, _aWas = new bool[2];
    string _readout = "", _lastReadout = "";
    static bool s_Snapped;
    bool _wasSnapped;
    object _lastHovered;

    UiPanel _panel;
    TMPro.TextMeshPro _info, _hint;
    UiPanel.Button _add, _type, _delete, _undoBtn, _reset, _cancel, _done;
    GameObject _go;
    Mesh _mesh;
    Material _mat;
    readonly List<Vector3> _v = new();
    readonly List<Color> _c = new();
    readonly List<int> _t = new();
    Camera _cam;

    void OnDestroy()
    {
        if (_open) End();
        if (Instance == this)
        {
            Instance = null;
            Blocking = false;   // 场景换了：新场景的房间检查会重新决定要不要拦
        }
        if (_reviewPanel != null) Destroy(_reviewPanel.gameObject);
        if (_tipPanel != null) Destroy(_tipPanel.gameObject);
        if (_difficultyPanel != null) Destroy(_difficultyPanel.gameObject);
        if (_mesh != null) Destroy(_mesh);
        if (_mat != null) Destroy(_mat);
        if (_go != null) Destroy(_go);
        if (_panel != null) Destroy(_panel.gameObject);
    }

    void Begin(Mode mode)
    {
        if (_open)
            return;
        _open = true;
        _hiddenForPause = false;
        _room = RoomEdits.HasRoom ? RoomEdits.Current.Clone() : new RoomEdits.Room();
        _undo.Clear();
        _selBox = _selWall = -1;
        _placing = false;
        _dragKind = -1;
        var walls = FindFirstObjectByType<RoomWalls>();
        _root = walls != null ? walls.Root : null;
        _savedScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        _cam = Camera.main;
        _triggerWas[0] = _triggerWas[1] = true;
        if (_go == null)
        {
            _go = new GameObject("RoomEditorLines") { layer = UiPanel.Layer };
            _mesh = new Mesh { name = "RoomEditorLines" };
            _mesh.MarkDynamic();
            _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _mat = new Material(UiPanel.PanelMaterial) { renderQueue = Queue };
            var r = _go.AddComponent<MeshRenderer>();
            r.sharedMaterial = _mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        _go.SetActive(true);
        SetMode(mode);
        Debug.Log($"[RoomEditor] 打开（{mode}）：轮廓 {_room.outline.Count} 个顶点，家具 {_room.boxes.Count} 件");
    }

    void End()
    {
        _open = false;
        if (_maskChanged && _cam != null)
            _cam.cullingMask = _savedMask;
        _maskChanged = false;
        Time.timeScale = _savedScale;
        ControllerHand.UiCapture = false;
        if (_go != null) _go.SetActive(false);
        foreach (var p in new[] { _panel, _reviewPanel, _tipPanel, _difficultyPanel })
            if (p != null) p.Hide(true);
    }

    void BuildPanel()
    {
        _panel = UiPanel.Create("RoomEditorPanel", Queue + 10, GameUi.Instance != null ? GameUi.Instance.transform : null);
        var size = new Vector2(0.62f, 0.25f);
        _panel.AddPlate(size, 0.03f);
        _panel.AddText("ADJUST ROOM", new Vector2(-0.19f, 0.092f), new Vector2(0.22f, 0.03f), 0.016f, UiPanel.TextWhite);
        _info = _panel.AddText("", new Vector2(0.1f, 0.092f), new Vector2(0.38f, 0.03f), 0.0125f, UiPanel.TextWhite, false);
        _hint = _panel.AddText("", new Vector2(0f, 0.055f), new Vector2(0.58f, 0.03f), 0.0098f, UiPanel.TextDim, false);
        var b3 = new Vector2(0.18f, 0.05f);
        _add = _panel.AddButton("ADD BOX", new Vector2(-0.2f, 0.004f), b3, false, () => { _placing = !_placing; });
        _type = _panel.AddButton("TYPE", new Vector2(0f, 0.004f), b3, false, CycleType);
        _delete = _panel.AddButton("DELETE", new Vector2(0.2f, 0.004f), b3, false, DeleteSelected);
        var b4 = new Vector2(0.135f, 0.05f);
        _undoBtn = _panel.AddButton("UNDO", new Vector2(-0.225f, -0.066f), b4, false, Undo);
        _reset = _panel.AddButton("RESET", new Vector2(-0.075f, -0.066f), b4, false, ResetToScan);
        _cancel = _panel.AddButton("CANCEL", new Vector2(0.075f, -0.066f), b4, false, Cancel);
        _done = _panel.AddButton("DONE", new Vector2(0.225f, -0.066f), b4, true, Done);
    }

    void PlacePanel(bool force)
    {
        if (_cam == null) _cam = Camera.main;
        var panel = Active;
        if (_cam == null || panel == null)
            return;
        Transform head = _cam.transform;
        Vector3 to = panel.transform.position - head.position;
        Vector3 flat = Vector3.ProjectOnPlane(head.forward, Vector3.up);
        if (flat.sqrMagnitude < 1e-4f) flat = head.up;
        flat.Normalize();
        // 走远了、转到背后了才重新摆到面前（腰的高度，朝上仰一点）
        if (!force && to.magnitude < 1.7f && Vector3.Angle(Vector3.ProjectOnPlane(to, Vector3.up), flat) < 100f)
            return;
        Vector3 at = head.position + flat * 0.75f + Vector3.down * 0.42f;
        panel.transform.SetPositionAndRotation(at, Quaternion.LookRotation(at - (head.position + Vector3.down * 0.1f), Vector3.up));
    }

    // ---------------------------------------------------------------- 坐标

    Vector3 W(Vector2 p, float h)
    {
        var l = new Vector3(p.x, _room.floorY + h, p.y);
        return _root != null ? _root.TransformPoint(l) : l;
    }
    Vector3 Dir(Vector2 d)
    {
        var l = new Vector3(d.x, 0f, d.y);
        return _root != null ? _root.TransformDirection(l) : l;
    }
    Vector3 Up => _root != null ? _root.up : Vector3.up;
    /// <summary>世界坐标的点 → 房间里的水平位置和离地板的高度。</summary>
    Vector2 L(Vector3 world, out float h)
    {
        Vector3 l = _root != null ? _root.InverseTransformPoint(world) : world;
        h = l.y - _room.floorY;
        return new Vector2(l.x, l.z);
    }
    static float Round(float v) => Mathf.Round(v / Snap) * Snap;
    static Vector2 FaceAxis(RoomEdits.Box b, int k) => (k < 2 ? b.axisX : b.AxisY) * (k % 2 == 0 ? 1f : -1f);
    static float FaceHalf(RoomEdits.Box b, int k) => k < 2 ? b.half.x : b.half.y;

    static Color KindColor(RoomEdits.Box b) => b.label == "Screen" ? Ignore : b.label == "Table" ? Bridge : Block;
    static string KindName(RoomEdits.Box b) => b.label == "Screen" ? "IGNORE" : b.label == "Table" ? "BRIDGE" : "BLOCK";

    // ---------------------------------------------------------------- 改动

    void Push()
    {
        _undo.Add(_room.Clone());
        if (_undo.Count > 40) _undo.RemoveAt(0);
    }

    void Undo()
    {
        Sfx.Play2D("edit_undo");
        if (_undo.Count == 0)
            return;
        _room = _undo[_undo.Count - 1];
        _undo.RemoveAt(_undo.Count - 1);
        _selBox = Mathf.Min(_selBox, _room.boxes.Count - 1);
        if (_selBox >= 0 && _room.boxes[_selBox].deleted) _selBox = -1;
    }

    void ResetToScan()
    {
        Push();
        _room = RoomEdits.Scan.Clone();
        _selBox = _selWall = -1;
    }

    void CycleType()
    {
        if (_selBox < 0)
            return;
        Push();
        var b = _room.boxes[_selBox];
        // 类型是靠标签定的（见 RoomLayout）：Table = 可以架桥跨过去，Screen = 当它不存在，别的都只能绕开
        string block = b.sourceLabel != "" && b.sourceLabel != "Table" && b.sourceLabel != "Screen" ? b.sourceLabel : "Storage";
        b.label = b.label == "Table" ? block : b.label == "Screen" ? "Table" : "Screen";
    }

    void DeleteSelected()
    {
        Sfx.Play2D("edit_box_delete");
        if (_selBox < 0)
            return;
        Push();
        _room.boxes[_selBox].deleted = true;
        _selBox = -1;
    }

    void Cancel()
    {
        Debug.Log("[RoomEditor] 取消，房间不变");
        if (_fromReview)
        {
            // 从开场的核对进来的：回到核对
            _fromReview = false;
            _room = RoomEdits.Current.Clone();
            SetMode(Mode.Review);
            return;
        }
        End();
    }

    void Done()
    {
        Sfx.Play2D("edit_done");
        s_Confirmed = true;   // 自己调过了，重新载入之后不用再核对
        RoomEdits.Save(_room);
        Debug.Log("[RoomEditor] 完成：保存修正，重新载入场景");
        End();
        Time.timeScale = 1f;
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        UnityEngine.SceneManagement.SceneManager.LoadScene(scene.buildIndex >= 0 ? scene.name : scene.path);
    }

    /// <summary>盒子的一个面挪到沿它法线方向 s 的位置（s 从 from 这个中心算起），对面不动。</summary>
    static void SetFace(RoomEdits.Box b, RoomEdits.Box from, int k, float s)
    {
        Vector2 a = FaceAxis(from, k);
        float h0 = FaceHalf(from, k), opposite = -h0;
        float f = Mathf.Max(opposite + MinSize, Round(s));
        float half = (f - opposite) * 0.5f;
        b.center = from.center + a * ((f + opposite) * 0.5f);
        if (k < 2) b.half.x = half; else b.half.y = half;
    }

    static Vector2 CornerSign(int c) => new Vector2((c & 1) == 0 ? 1f : -1f, (c & 2) == 0 ? 1f : -1f);
    static Vector2 CornerPos(RoomEdits.Box b, int c)
    {
        Vector2 s = CornerSign(c);
        return b.center + b.axisX * (s.x * b.half.x) + b.AxisY * (s.y * b.half.y);
    }

    /// <summary>盒子的第 c 个角挪到 target（水平位置），对角不动，方向不变。</summary>
    static void SetCorner(RoomEdits.Box b, RoomEdits.Box from, int c, Vector2 target)
    {
        Vector2 s = CornerSign(c), d = target - from.center;
        float ox = -s.x * from.half.x, oy = -s.y * from.half.y;
        float fx = Round(Vector2.Dot(d, from.axisX)), fy = Round(Vector2.Dot(d, from.AxisY));
        fx = s.x > 0f ? Mathf.Max(ox + MinSize, fx) : Mathf.Min(ox - MinSize, fx);
        fy = s.y > 0f ? Mathf.Max(oy + MinSize, fy) : Mathf.Min(oy - MinSize, fy);
        b.center = from.center + from.axisX * ((fx + ox) * 0.5f) + from.AxisY * ((fy + oy) * 0.5f);
        b.half = new Vector2(Mathf.Abs(fx - ox) * 0.5f, Mathf.Abs(fy - oy) * 0.5f);
    }

    static float Area(List<Vector2> o)
    {
        float a = 0f;
        for (int i = 0; i < o.Count; i++)
        {
            Vector2 p = o[i], q = o[(i + 1) % o.Count];
            a += p.x * q.y - q.x * p.y;
        }
        return a * 0.5f;
    }

    static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float Side(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
        float d1 = Side(a, b, c), d2 = Side(a, b, d), d3 = Side(c, d, a), d4 = Side(c, d, b);
        return d1 * d2 < 0f && d3 * d4 < 0f;
    }

    /// <summary>轮廓还像个房间：绕向没翻、每面墙够长、不相邻的墙不交叉。</summary>
    static bool ValidOutline(List<Vector2> o, float areaBefore)
    {
        int n = o.Count;
        float area = Area(o);
        if (area * areaBefore <= 0f || Mathf.Abs(area) < 0.5f)
            return false;
        for (int i = 0; i < n; i++)
            if ((o[(i + 1) % n] - o[i]).magnitude < MinWall)
                return false;
        for (int i = 0; i < n; i++)
            for (int j = i + 2; j < n; j++)
            {
                if (i == 0 && j == n - 1)
                    continue;
                if (Crosses(o[i], o[(i + 1) % n], o[j], o[(j + 1) % n]))
                    return false;
            }
        return true;
    }

    /// <summary>
    /// 墙角挪到 target 附近时的吸附：相邻的每面墙有两条"好"线——回到它原来的方向、和它另一头再隔壁的墙成直角。
    /// 离哪条不到 4° 就贴到那条线上；两面墙都贴上了就取交点。都不贴按 1 厘米取整。
    /// </summary>
    static Vector2 SnapCorner(List<Vector2> from, int i, Vector2 target)
    {
        int n = from.Count;
        Vector2 prev = from[(i - 1 + n) % n], next = from[(i + 1) % n], pp = from[(i - 2 + n) % n], nn = from[(i + 2) % n];
        bool a = BestLine(prev, from[i] - prev, prev - pp, target, out Vector2 da);
        bool b = BestLine(next, from[i] - next, next - nn, target, out Vector2 db);
        if (a && b && Mathf.Abs(da.x * db.y - da.y * db.x) > 0.3f && Intersect(prev, da, next, db, out Vector2 x))
        {
            s_Snapped = true;
            return x;
        }
        s_Snapped = a || b;
        if (a) return prev + da * Vector2.Dot(target - prev, da);
        if (b) return next + db * Vector2.Dot(target - next, db);
        return new Vector2(Round(target.x), Round(target.y));
    }

    static bool BestLine(Vector2 pivot, Vector2 original, Vector2 neighbour, Vector2 target, out Vector2 dir)
    {
        dir = default;
        Vector2 d = target - pivot;
        float len = d.magnitude, best = Mathf.Max(0.03f, len * 0.07f);
        bool found = false;
        for (int k = 0; k < 2; k++)
        {
            Vector2 c = k == 0 ? original : new Vector2(-neighbour.y, neighbour.x);
            if (c.sqrMagnitude < 1e-6f)
                continue;
            c.Normalize();
            float off = Mathf.Abs(d.x * c.y - d.y * c.x);
            if (off < best) { best = off; dir = c; found = true; }
        }
        return found;
    }

    /// <summary>第 i 个墙角挪到 to（按 from 这份轮廓算）。挪完不像房间就不动，返回 false。</summary>
    bool MoveCorner(List<Vector2> from, int i, Vector2 to)
    {
        var o = new List<Vector2>(from) { [i] = to };
        if (!ValidOutline(o, Area(from)))
            return false;
        _room.outline.Clear();
        _room.outline.AddRange(o);
        return true;
    }

    Vector2 Centroid()
    {
        Vector2 c = Vector2.zero;
        foreach (var p in _room.outline) c += p;
        return c / _room.outline.Count;
    }

    /// <summary>第 i 面墙沿法线挪 d 米（按 from 这份轮廓算），相邻的墙方向不变、墙角跟着延伸。挪完轮廓不成样子就不动，返回 false。</summary>
    bool MoveWall(List<Vector2> from, int i, float d)
    {
        int n = from.Count;
        Vector2 p = from[i], q = from[(i + 1) % n], prev = from[(i - 1 + n) % n], next = from[(i + 2) % n];
        Vector2 e = (q - p).normalized, nrm = new Vector2(-e.y, e.x);
        Vector2 p2 = p + nrm * d;
        // 相邻的墙和这面墙差不多平行时（一面长墙被扫成了几段）求交点会跑到很远的地方：这种墙角直接跟着平移
        Vector2 a = Corner(prev, p, p2, e, nrm, d), b = Corner(next, q, p2, e, nrm, d);
        if ((b - a).magnitude < 0.2f || Vector2.Dot(b - a, e) <= 0f || (a - prev).magnitude < 0.1f || (b - next).magnitude < 0.1f)
            return false;
        var o = _room.outline;
        o.Clear();
        o.AddRange(from);
        o[i] = a;
        o[(i + 1) % n] = b;
        return true;
    }

    /// <summary>挪墙之后的一个墙角：相邻的墙（从 far 到 corner）方向不变，和挪过的墙（过 onLine、方向 e）求交；差不多平行就直接平移。</summary>
    static Vector2 Corner(Vector2 far, Vector2 corner, Vector2 onLine, Vector2 e, Vector2 nrm, float d)
    {
        Vector2 dir = corner - far;
        float len = dir.magnitude;
        if (len > 1e-4f && Mathf.Abs((dir.x * e.y - dir.y * e.x) / len) > 0.42f && Intersect(far, dir, onLine, e, out Vector2 x))   // 夹角大于 25°
            return x;
        return corner + nrm * d;
    }

    static bool Intersect(Vector2 p, Vector2 d, Vector2 q, Vector2 e, out Vector2 x)
    {
        x = default;
        float den = d.x * e.y - d.y * e.x;
        if (Mathf.Abs(den) < 1e-6f)
            return false;
        float t = ((q.x - p.x) * e.y - (q.y - p.y) * e.x) / den;
        x = p + d * t;
        return true;
    }

    Vector2 WallNormal(List<Vector2> o, int i)
    {
        Vector2 e = (o[(i + 1) % o.Count] - o[i]).normalized;
        return new Vector2(-e.y, e.x);
    }

    // ---------------------------------------------------------------- 每帧

    void LateUpdate()
    {
        if (!_open)
        {
            // 开场：等黑幕拉开再出来
            if (_pending && !StartupCurtain.Holding && UiPanel.Ready && Camera.main != null)
            {
                _pending = false;
                if (!s_Confirmed && RoomEdits.HasRoom)
                    Begin(Mode.Review);
                else if (!s_DifficultyChosen)
                    Begin(Mode.Difficulty);
                else if (!s_TipShown)
                    Begin(Mode.Tip);
                else
                    Blocking = false;
            }
            return;
        }
        if (_cam == null) _cam = Camera.main;
        if (_cam == null)
            return;
        // 暂停菜单被叫出来了：让给它。调整到一半的改动不算；开场的核对和提示先收起来，菜单关了再出来
        if (GameUi.Instance != null && GameUi.Instance.Pause != null && GameUi.Instance.Pause.Paused)
        {
            if (_mode == Mode.Edit)
                Cancel();
            if (_open && !_hiddenForPause)
            {
                _hiddenForPause = true;
                _go.SetActive(false);
                Active.Hide(true);
            }
            return;
        }
        if (_hiddenForPause)
        {
            _hiddenForPause = false;
            _go.SetActive(true);
            Active.Show();
            PlacePanel(true);
            _triggerWas[0] = _triggerWas[1] = true;
        }
        ControllerHand.UiCapture = true;   // 扳机和握键归编辑器，游戏读到的停在打开那一刻
        Time.timeScale = 0f;
        PlacePanel(false);
        BuildHandles();
        _v.Clear(); _c.Clear(); _t.Clear();
        _hoverHandle = -1;
        UiPanel.Button hovered = null;
        _readout = "";
        for (int i = 0; i < 2; i++)
            TickHand(i == 0, ref hovered);
        // 拖动时读数每变一次响一声刻度；射线移到新按钮上响一声
        if (_readout != _lastReadout && _readout.Length > 0 && _lastReadout.Length > 0)
            Sfx.Play2D("edit_tick");
        _lastReadout = _readout;
        if (hovered != null && hovered != _lastHovered)
            Sfx.Play2D("ui_hover");
        _lastHovered = hovered;
        Active.SetHovered(hovered);
        Draw();
        if (_mode == Mode.Edit)
            RefreshPanel();
    }

    void BuildHandles()
    {
        _handles.Clear();
        if (_mode != Mode.Edit)
            return;
        if (_selBox >= 0 && _selBox < _room.boxes.Count)
        {
            var b = _room.boxes[_selBox];
            for (int k = 0; k < 4; k++)
                _handles.Add(new Handle { kind = k, pos = W(b.center + FaceAxis(b, k) * FaceHalf(b, k), b.top * 0.5f) });
            _handles.Add(new Handle { kind = 4, pos = W(b.center, b.top) });
            _handles.Add(new Handle { kind = 5, pos = W(b.center + b.axisX * (b.half.x + 0.14f), b.top) });
            for (int c = 0; c < 4; c++)
                _handles.Add(new Handle { kind = 8 + c, pos = W(CornerPos(b, c), b.top) });
        }
        // 墙的手柄每面墙都一直有：墙前面常常挡着窗帘、柜子的盒子，射线指不到墙面本身
        var o = _room.outline;
        for (int i = 0; i < o.Count; i++)
            _handles.Add(new Handle { kind = 6, index = i, pos = W((o[i] + o[(i + 1) % o.Count]) * 0.5f, Mathf.Min(1.2f, _room.height * 0.5f)) });
        // 墙角在地板上（拖的时候射线和地板求交，手柄放高了射线会贴着那个平面擦过去，抖得厉害）
        for (int i = 0; i < o.Count; i++)
            _handles.Add(new Handle { kind = 12, index = i, pos = W(o[i], 0f) });
        _handles.Add(new Handle { kind = 13, pos = W(Centroid(), _room.height) });
    }

    /// <summary>射线离直线（过 p、方向 d）最近的地方在直线上的参数。</summary>
    static float LineParam(Ray ray, Vector3 p, Vector3 d)
    {
        Vector3 w = ray.origin - p;
        float b = Vector3.Dot(ray.direction, d), e = Vector3.Dot(ray.direction, w), f = Vector3.Dot(d, w);
        float den = 1f - b * b;
        return Mathf.Abs(den) < 1e-5f ? f : (f - b * e) / den;
    }

    bool PlaneHit(Ray ray, float height, out Vector2 at)
    {
        at = default;
        var plane = new Plane(Up, W(Vector2.zero, height));
        if (!plane.Raycast(ray, out float t) || t > 30f)
            return false;
        at = L(ray.GetPoint(t), out _);
        return true;
    }

    void TickHand(bool left, ref UiPanel.Button hovered)
    {
        int hi = left ? 0 : 1;
        var hand = ControllerHand.Get(left);
        var s = hand.ReadRaw();
        if (!s.tracked)
        {
            _triggerWas[hi] = true;
            return;
        }
        var ray = GameUi.PointerRay(left, s);
        bool down = s.triggerDown, pressed = down && !_triggerWas[hi];
        _triggerWas[hi] = down;
        bool a = s.primaryButton, aPressed = a && !_aWas[hi];
        _aWas[hi] = a;
        float reach = 6f;

        if (_dragKind >= 0)
        {
            if (_dragHand != hi)
                return;
            if (!down)
            {
                _dragKind = -1;
                hand.Haptic(0.3f, 0.02f);
                Sfx.Play2D("edit_drag_end");
            }
            else
                Drag(ray, s.gripDown);
            Line(ray.origin, ray.GetPoint(1.5f), 0.003f, new Color(1f, 1f, 1f, 0.5f));
            return;
        }

        // 碰一下对齐：离手柄最近的那个面移到手柄的位置
        if (_mode == Mode.Edit && aPressed && TouchSnap(s.position + s.rotation * new Vector3(0f, 0f, 0.04f)))
        {
            hand.Haptic(0.6f, 0.05f);
            Sfx.Play2D("edit_touch_snap");   // 2026-12-03：之前漏了大括号，这一声每帧每只手都在播（真机上听起来像一直有噪音）
        }

        // 面板
        if (Active.Raycast(ray, out float pd, out var button))
        {
            reach = pd;
            if (button != null)
            {
                hovered = button;
                if (pressed && button.enabled)
                {
                    hand.Haptic(0.5f, 0.03f);
                    Sfx.Play2D("ui_click");
                    button.onClick?.Invoke();
                }
            }
            Line(ray.origin, ray.GetPoint(reach), 0.003f, new Color(1f, 1f, 1f, 0.6f));
            return;
        }

        // 核对、提示：只有面板能点
        if (_mode != Mode.Edit)
        {
            Line(ray.origin, ray.GetPoint(1.5f), 0.003f, new Color(1f, 1f, 1f, 0.35f));
            return;
        }

        // 手柄
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < _handles.Count; i++)
        {
            float t = Vector3.Dot(_handles[i].pos - ray.origin, ray.direction);
            if (t < 0.05f)
                continue;
            float off = Vector3.Distance(ray.GetPoint(t), _handles[i].pos);
            if (off < 0.035f + 0.012f * t && t < bestD) { bestD = t; best = i; }
        }
        if (best >= 0)
        {
            _hoverHandle = best;
            reach = bestD;
            if (pressed)
            {
                if (_handles[best].kind == 6)
                {
                    // 墙的手柄：选中这面墙，接着就能拖
                    _selWall = _handles[best].index;
                    _selBox = -1;
                }
                _dragIndex = _handles[best].index;
                BeginDrag(hi, _handles[best].kind, ray, s.gripDown);
            }
            Line(ray.origin, ray.GetPoint(reach), 0.003f, Gold);
            return;
        }

        // 放新盒子：指着地板
        if (_placing)
        {
            if (PlaneHit(ray, 0f, out Vector2 at))
            {
                Square(W(at, 0.01f), 0.05f, Gold);
                reach = Vector3.Distance(ray.origin, W(at, 0f));
                if (pressed)
                {
                    Push();
                    var o = _room.outline;
                    _room.boxes.Add(new RoomEdits.Box { label = "Storage", added = true, center = at, source = at, axisX = (o[1] - o[0]).normalized, half = new Vector2(0.25f, 0.25f), top = 0.5f });
                    _selBox = _room.boxes.Count - 1;
                    _selWall = -1;
                    _placing = false;
                    hand.Haptic(0.5f, 0.03f);
                    Sfx.Play2D("edit_box_add");
                }
            }
            Line(ray.origin, ray.GetPoint(reach), 0.003f, Gold);
            return;
        }

        // 盒子、墙：最近的那个
        int hitBox = -1, hitWall = -1;
        float hitT = 30f;
        for (int i = 0; i < _room.boxes.Count; i++)
            if (!_room.boxes[i].deleted && RayBox(ray, _room.boxes[i], out float t) && t < hitT) { hitT = t; hitBox = i; }
        for (int i = 0; i < _room.outline.Count; i++)
            if (RayWall(ray, i, out float t) && t < hitT) { hitT = t; hitWall = i; hitBox = -1; }
        if (hitBox >= 0 || hitWall >= 0)
        {
            reach = hitT;
            if (pressed)
            {
                bool same = hitBox >= 0 && hitBox == _selBox;
                _selBox = hitBox;
                _selWall = hitBox >= 0 ? -1 : hitWall;
                hand.Haptic(0.3f, 0.02f);
                Sfx.Play2D("edit_select");
                if (same)
                    BeginDrag(hi, 7, ray, s.gripDown);    // 已经选中的盒子再按住：平移
            }
        }
        else if (pressed)
            _selBox = _selWall = -1;
        Line(ray.origin, ray.GetPoint(Mathf.Min(reach, 6f)), 0.003f, new Color(1f, 1f, 1f, 0.45f));
    }

    bool RayBox(Ray ray, RoomEdits.Box b, out float t)
    {
        t = 0f;
        Vector3 c = W(b.center, 0f), ax = Dir(b.axisX), ay = Dir(b.AxisY), up = Up;
        Vector3 o = ray.origin - c;
        float tmin = 0f, tmax = 30f;
        for (int k = 0; k < 3; k++)
        {
            Vector3 axis = k == 0 ? ax : k == 1 ? ay : up;
            float lo = k == 0 ? -b.half.x : k == 1 ? -b.half.y : 0f, hi = k == 0 ? b.half.x : k == 1 ? b.half.y : b.top;
            float oo = Vector3.Dot(o, axis), dd = Vector3.Dot(ray.direction, axis);
            if (Mathf.Abs(dd) < 1e-6f)
            {
                if (oo < lo || oo > hi) return false;
                continue;
            }
            float t0 = (lo - oo) / dd, t1 = (hi - oo) / dd;
            if (t0 > t1) (t0, t1) = (t1, t0);
            tmin = Mathf.Max(tmin, t0);
            tmax = Mathf.Min(tmax, t1);
            if (tmin > tmax) return false;
        }
        t = tmin;
        return true;
    }

    bool RayWall(Ray ray, int i, out float t)
    {
        t = 0f;
        var o = _room.outline;
        Vector2 p = o[i], q = o[(i + 1) % o.Count];
        Vector3 a = W(p, 0f), e = W(q, 0f) - a;
        float len = e.magnitude;
        if (len < 1e-4f)
            return false;
        e /= len;
        var plane = new Plane(Vector3.Cross(e, Up).normalized, a);
        if (!plane.Raycast(ray, out t) || t > 30f)
            return false;
        Vector3 x = ray.GetPoint(t) - a;
        float u = Vector3.Dot(x, e), h = Vector3.Dot(x, Up);
        return u >= 0f && u <= len && h >= 0f && h <= _room.height;
    }

    // ---------------------------------------------------------------- 拖

    void BeginDrag(int hand, int kind, Ray ray, bool grip)
    {
        Push();
        _dragKind = kind;
        _dragHand = hand;
        _dragStart = _room.Clone();
        _dragGrip = grip;
        _dragScale = grip ? 0.25f : 1f;
        _dragParam0 = Param(ray, out _dragGrab);
        _dragValue0 = _dragParam0;
        _startOffsetValue = _dragParam0;
        ControllerHand.Get(hand == 0).Haptic(0.4f, 0.02f);
        Sfx.Play2D("edit_drag_begin");
    }

    /// <summary>这一帧射线指到的"拖动量"：沿面的法线多远（面、墙），或者平面上的点（平移、转向，写进 at）。</summary>
    float Param(Ray ray, out Vector2 at)
    {
        at = default;
        if (_dragKind == 6)
        {
            var o = _dragStart.outline;
            Vector2 n = WallNormal(o, _selWall), mid = (o[_selWall] + o[(_selWall + 1) % o.Count]) * 0.5f;
            return LineParam(ray, W(mid, Mathf.Min(1.2f, _room.height * 0.5f)), Dir(n));
        }
        if (_dragKind == 12)
        {
            PlaneHit(ray, 0f, out at);
            return 0f;
        }
        if (_dragKind == 13)
            return LineParam(ray, W(Centroid(), 0f), Up);
        var b = _dragStart.boxes[_selBox];
        if (_dragKind < 4)
            return LineParam(ray, W(b.center, b.top * 0.5f), Dir(FaceAxis(b, _dragKind)));
        if (_dragKind == 4)
            return LineParam(ray, W(b.center, 0f), Up);
        PlaneHit(ray, b.top, out at);
        return 0f;
    }

    void Drag(Ray ray, bool grip)
    {
        float param = Param(ray, out Vector2 at);
        if (grip != _dragGrip)
        {
            // 握键按下 / 松开：从现在的位置接着拖，只是快慢变了
            _dragValue0 += (param - _dragParam0) * _dragScale;
            _dragParam0 = param;
            _dragGrip = grip;
            _dragScale = grip ? 0.25f : 1f;
        }
        float value = _dragValue0 + (param - _dragParam0) * _dragScale;
        if (_dragKind == 6)
        {
            // value 是从墙原来的位置沿法线算的，拖动开始时抓的地方是 _dragValue0 的初值
            float d = Round(value - _startOffset());
            if (!MoveWall(_dragStart.outline, _selWall, d))
                Sfx.Play2D("edit_invalid");
            else
                _readout = $"WALL  {(d >= 0f ? "+" : "")}{d * 100f:F0} cm";
            return;
        }
        if (_dragKind == 12)
        {
            var o0 = _dragStart.outline;
            int n = o0.Count, i = _dragIndex;
            Vector2 target = o0[i] + (at - _dragGrab) * _dragScale;
            s_Snapped = false;
            target = grip ? new Vector2(Round(target.x), Round(target.y)) : SnapCorner(o0, i, target);
            if (s_Snapped && !_wasSnapped)
                Sfx.Play2D("edit_snap");
            _wasSnapped = s_Snapped;
            if (!MoveCorner(o0, i, target))
                Sfx.Play2D("edit_invalid");
            var o = _room.outline;
            float angle = Vector2.Angle(o[(i - 1 + n) % n] - o[i], o[(i + 1) % n] - o[i]);
            _readout = $"CORNER  {angle:F0} deg   {(o[i] - o[(i - 1 + n) % n]).magnitude * 100f:F0} / {(o[(i + 1) % n] - o[i]).magnitude * 100f:F0} cm";
            return;
        }
        if (_dragKind == 13)
        {
            _room.height = Mathf.Clamp(Round(_dragStart.height + (value - _startOffset())), MinHeight, MaxHeight);
            _readout = $"HEIGHT  {_room.height * 100f:F0} cm";
            return;
        }
        var b = _room.boxes[_selBox];
        var from = _dragStart.boxes[_selBox];
        if (_dragKind >= 8)
            SetCorner(b, from, _dragKind - 8, CornerPos(from, _dragKind - 8) + (at - _dragGrab) * _dragScale);
        else if (_dragKind < 4)
            SetFace(b, from, _dragKind, FaceHalf(from, _dragKind) + (value - _startOffset()));
        else if (_dragKind == 4)
            b.top = Mathf.Clamp(Round(from.top + (value - _startOffset())), MinSize, 3f);
        else if (_dragKind == 7)
        {
            Vector2 delta = (at - _dragGrab) * _dragScale;
            b.center = from.center + new Vector2(Round(delta.x), Round(delta.y));
        }
        else if (_dragKind == 5)
        {
            Vector2 d = at - b.center;
            if (d.sqrMagnitude > 1e-4f)
                b.axisX = SnapToWalls(d.normalized);
        }
        _readout = $"{KindName(b)}  {b.half.x * 200f:F0} x {b.half.y * 200f:F0} x {b.top * 100f:F0} cm";
    }

    float _startOffsetValue;
    /// <summary>拖动开始那一刻射线指到的量（拖动量是相对它的）。</summary>
    float _startOffset() => _startOffsetValue;

    /// <summary>转向时离墙的方向（或者它的垂直方向）不到 5° 就贴上去。</summary>
    Vector2 SnapToWalls(Vector2 dir)
    {
        var o = _room.outline;
        for (int i = 0; i < o.Count; i++)
        {
            Vector2 e = (o[(i + 1) % o.Count] - o[i]).normalized;
            for (int k = 0; k < 4; k++)
            {
                if (Vector2.Angle(dir, e) < 5f)
                    return e;
                e = new Vector2(-e.y, e.x);
            }
        }
        return dir;
    }

    // ---------------------------------------------------------------- 碰一下对齐

    /// <summary>手柄尖端 tip（世界坐标）旁边最近的面（选中的盒子、选中的墙优先；都没选中时找 0.35 米以内的）移到 tip 的位置。</summary>
    public bool TouchSnap(Vector3 tip)
    {
        Vector2 p = L(tip, out float h);
        if (_selBox >= 0)
        {
            // 贴着选中盒子的角：两个面一起对齐
            var sb = _room.boxes[_selBox];
            for (int c = 0; c < 4; c++)
                if ((CornerPos(sb, c) - p).magnitude < 0.12f)
                {
                    Push();
                    SetCorner(sb, sb.Clone(), c, p);
                    return true;
                }
        }
        else
        {
            // 贴着墙角：这个顶点移过来
            int near = -1;
            float nd = 0.25f;
            for (int i = 0; i < _room.outline.Count; i++)
            {
                float d = (_room.outline[i] - p).magnitude;
                if (d < nd) { nd = d; near = i; }
            }
            if (near >= 0)
            {
                Push();
                if (MoveCorner(new List<Vector2>(_room.outline), near, new Vector2(Round(p.x), Round(p.y))))
                {
                    _selWall = -1;
                    return true;
                }
                _undo.RemoveAt(_undo.Count - 1);
                return false;
            }
        }
        int box = _selBox, wall = _selWall, face = -1;
        float best = _selBox >= 0 || _selWall >= 0 ? float.MaxValue : 0.35f;
        if (box < 0 && wall < 0)
        {
            for (int i = 0; i < _room.boxes.Count; i++)
            {
                var b = _room.boxes[i];
                if (b.deleted)
                    continue;
                for (int k = 0; k < 5; k++)
                {
                    float d = FaceDistance(b, k, p, h);
                    if (d < best) { best = d; box = i; face = k; wall = -1; }
                }
            }
            for (int i = 0; i < _room.outline.Count; i++)
            {
                float d = Mathf.Abs(Vector2.Dot(p - _room.outline[i], WallNormal(_room.outline, i)));
                Vector2 e = _room.outline[(i + 1) % _room.outline.Count] - _room.outline[i];
                float u = Vector2.Dot(p - _room.outline[i], e.normalized);
                if (u > -0.2f && u < e.magnitude + 0.2f && d < best) { best = d; wall = i; box = -1; face = -1; }
            }
            if (box < 0 && wall < 0)
                return false;
        }
        Push();
        if (wall >= 0)
        {
            var from = new List<Vector2>(_room.outline);
            float d = Round(Vector2.Dot(p - from[wall], WallNormal(from, wall)));
            _selWall = wall;
            _selBox = -1;
            return MoveWall(from, wall, d);
        }
        var bx = _room.boxes[box];
        if (face < 0)
        {
            best = float.MaxValue;
            for (int k = 0; k < 5; k++)
            {
                float d = FaceDistance(bx, k, p, h);
                if (d < best) { best = d; face = k; }
            }
        }
        if (face == 4)
            bx.top = Mathf.Clamp(Round(h), MinSize, 3f);
        else
            SetFace(bx, bx.Clone(), face, Vector2.Dot(p - bx.center, FaceAxis(bx, face)));
        _selBox = box;
        _selWall = -1;
        return true;
    }

    static float FaceDistance(RoomEdits.Box b, int k, Vector2 p, float h) =>
        k == 4 ? Mathf.Abs(h - b.top) : Mathf.Abs(Vector2.Dot(p - b.center, FaceAxis(b, k)) - FaceHalf(b, k));

    // ---------------------------------------------------------------- 画

    void Line(Vector3 a, Vector3 b, float width, Color col)
    {
        Vector3 eye = _cam.transform.position;
        Vector3 side = Vector3.Cross(b - a, eye - (a + b) * 0.5f);
        if (side.sqrMagnitude < 1e-12f)
            return;
        // 宽度随距离放大一点，远处的线不至于细得看不见
        float wa = width * Mathf.Max(1f, Vector3.Distance(eye, a) * 0.7f), wb = width * Mathf.Max(1f, Vector3.Distance(eye, b) * 0.7f);
        side.Normalize();
        int i = _v.Count;
        _v.Add(a - side * wa * 0.5f); _v.Add(a + side * wa * 0.5f); _v.Add(b + side * wb * 0.5f); _v.Add(b - side * wb * 0.5f);
        col = UiPanel.Linear(col);
        _c.Add(col); _c.Add(col); _c.Add(col); _c.Add(col);
        _t.Add(i); _t.Add(i + 1); _t.Add(i + 2); _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
    }

    void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
    {
        int i = _v.Count;
        _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
        col = UiPanel.Linear(col);
        _c.Add(col); _c.Add(col); _c.Add(col); _c.Add(col);
        _t.Add(i); _t.Add(i + 1); _t.Add(i + 2); _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        _t.Add(i); _t.Add(i + 2); _t.Add(i + 1); _t.Add(i); _t.Add(i + 3); _t.Add(i + 2);
    }

    /// <summary>朝着相机的一个小方块（手柄）。</summary>
    void Square(Vector3 at, float size, Color col)
    {
        Transform head = _cam.transform;
        float s = size * Mathf.Max(1f, Vector3.Distance(head.position, at) * 0.7f) * 0.5f;
        Vector3 x = head.right * s, y = head.up * s;
        Quad(at - x - y, at + x - y, at + x + y, at - x + y, col);
    }

    void Draw()
    {
        var o = _room.outline;
        int n = Overlay(_mode) ? 0 : o.Count;
        for (int i = 0; i < n; i++)
        {
            Vector2 p = o[i], q = o[(i + 1) % n];
            bool sel = i == _selWall;
            Color col = sel ? Gold : WallColor;
            float w = sel ? 0.007f : 0.004f;
            Line(W(p, 0f), W(q, 0f), w, col);
            Line(W(p, _room.height), W(q, _room.height), w, col);
            Line(W(p, 0f), W(p, _room.height), 0.004f, WallColor);
            if (sel)
                Quad(W(p, 0f), W(q, 0f), W(q, _room.height), W(p, _room.height), new Color(Gold.r, Gold.g, Gold.b, 0.10f));
        }
        for (int i = 0; i < _room.boxes.Count && !Overlay(_mode); i++)
        {
            var b = _room.boxes[i];
            if (b.deleted)
                continue;
            bool sel = i == _selBox;
            Color col = sel ? Gold : KindColor(b);
            float w = sel ? 0.007f : 0.004f;
            Vector2 x = b.axisX * b.half.x, y = b.AxisY * b.half.y;
            Vector2[] k = { b.center - x - y, b.center + x - y, b.center + x + y, b.center - x + y };
            for (int e = 0; e < 4; e++)
            {
                Line(W(k[e], 0f), W(k[(e + 1) % 4], 0f), w, col);
                Line(W(k[e], b.top), W(k[(e + 1) % 4], b.top), w, col);
                Line(W(k[e], 0f), W(k[e], b.top), w, col);
            }
            Color fill = KindColor(b);
            Quad(W(k[0], b.top), W(k[1], b.top), W(k[2], b.top), W(k[3], b.top), new Color(fill.r, fill.g, fill.b, sel ? 0.22f : 0.10f));
        }
        for (int i = 0; i < _handles.Count; i++)
        {
            var hd = _handles[i];
            bool mine = hd.kind == 6 ? hd.index == _selWall : hd.kind != 12 || hd.index == _dragIndex;
            bool hot = i == _hoverHandle || (_dragKind >= 0 && hd.kind == _dragKind && mine);
            bool room = hd.kind == 6 || hd.kind == 12 || hd.kind == 13;
            float size = hd.kind == 12 || hd.kind == 13 ? 0.036f : 0.028f;
            Square(hd.pos, hot ? size + 0.012f : size, hot ? Gold : room ? (hd.kind == 6 && mine ? Gold : WallColor) : Color.white);
            if (hd.kind == 13)
                Line(hd.pos, hd.pos - Up * 0.25f, 0.004f, WallColor);
            if (_handles[i].kind == 5 && _selBox >= 0)
                Line(W(_room.boxes[_selBox].center, _room.boxes[_selBox].top), _handles[i].pos, 0.003f, new Color(1f, 1f, 1f, 0.6f));
        }
        _mesh.Clear();
        _mesh.SetVertices(_v);
        _mesh.SetColors(_c);
        _mesh.SetTriangles(_t, 0, false);
        _mesh.bounds = new Bounds(_cam.transform.position, Vector3.one * 80f);
    }

    void RefreshPanel()
    {
        string info = _readout;
        if (info == "")
        {
            if (_selBox >= 0)
            {
                var b = _room.boxes[_selBox];
                info = $"{KindName(b)}  {b.half.x * 200f:F0} x {b.half.y * 200f:F0} x {b.top * 100f:F0} cm";
            }
            else if (_selWall >= 0)
            {
                var o = _room.outline;
                info = $"WALL {_selWall + 1}  {(o[(_selWall + 1) % o.Count] - o[_selWall]).magnitude * 100f:F0} cm";
            }
            else
            {
                int count = 0;
                foreach (var b in _room.boxes) if (!b.deleted) count++;
                info = $"{o_count()} walls, {count} boxes, H {_room.height * 100f:F0} cm";
            }
        }
        if (_info.text != info) _info.text = info;
        string hint = _placing ? "Point at the floor and pull TRIGGER to place a box"
                    : "TRIGGER drag faces, corners, walls    GRIP fine    A / X snap face or corner to the controller";
        if (_hint.text != hint) _hint.text = hint;
        string add = _placing ? "PLACING..." : "ADD BOX";
        if (_add.label.text != add) _add.label.text = add;
        string type = _selBox >= 0 ? KindName(_room.boxes[_selBox]) : "TYPE";   // 按一下换下一种；按钮上写的是现在的类型
        if (_type.label.text != type) _type.label.text = type;
        _panel.SetEnabled(_type, _selBox >= 0);
        _panel.SetEnabled(_delete, _selBox >= 0);
        _panel.SetEnabled(_undoBtn, _undo.Count > 0);
    }

    int o_count() => _room.outline.Count;
}
