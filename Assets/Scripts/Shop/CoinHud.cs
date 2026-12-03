using UnityEngine;

/// <summary>
/// 金币面板（用户 2026-11-12）：火车到终点时出现在玩家视野的左上角，显示现在有多少金币 ——
/// 从 0 快速滚到实际的数目；买东西时用同样的方式减下去；离开商店 lingerSeconds 秒后淡出。
/// 面板跟着头走（挂在相机下面），是一块深色的底板、一枚金币和七段数码的数字，不用字体。
/// 数目就是矿车里的金币数（钱包的最小接法）；显示着的时候每帧去看，变了就滚过去。
/// </summary>
public class CoinHud : MonoBehaviour
{
    [Tooltip("跟头走的小面板的材质（CallMeMerlin/HudUnlit，贴图是调色板）。")]
    public Material material;
    [Tooltip("面板在相机前面的位置（米）：左上角。")]
    public Vector3 offset = new Vector3(-0.19f, 0.135f, 0.6f);
    public float scale = 1.5f;
    [Tooltip("数字滚动：每秒至少变这么多，差得多时更快（大约 0.4 秒滚完）。")]
    public float minRate = 25f;
    public float catchUp = 5f;
    [Tooltip("离开商店后过多久淡出（秒），淡出用多久。")]
    public float lingerSeconds = 5f, fadeSeconds = 0.6f;

    /// <summary>现在显示的数目、要滚到的数目、不透明度。</summary>
    public int Shown { get; private set; }
    public int Target { get; private set; }
    public float Alpha { get; private set; }
    public bool Visible => _root != null && _root.gameObject.activeSelf;

    System.Func<int> _wallet;
    Transform _root;
    Mesh _digits;
    Material _plateMat, _digitMat;
    float _value, _hideAt = -1f;
    bool _showing;
    static readonly int AlphaId = Shader.PropertyToID("_Alpha"), ColorId = Shader.PropertyToID("_Color");

    /// <summary>出现，数字从 0 滚到 wallet() 现在的值，之后一直跟着它。</summary>
    public void Show(System.Func<int> wallet)
    {
        _wallet = wallet;
        if (!Ensure())
            return;
        _value = 0f;
        Shown = -1;
        _showing = true;
        _hideAt = -1f;
        _root.gameObject.SetActive(true);
    }

    /// <summary>过 lingerSeconds 秒后淡出。</summary>
    public void HideLater()
    {
        if (_showing)
            _hideAt = Time.time + lingerSeconds;
    }

    bool Ensure()
    {
        if (_root != null)
            return true;
        var cam = Camera.main;
        if (cam == null || material == null)
            return false;
        _root = new GameObject("CoinHud").transform;
        _root.gameObject.layer = UiPanel.Layer;   // 界面的层：最后画，夜市里的光晕盖不住它
        _root.SetParent(cam.transform, false);
        _root.localPosition = offset;
        // 面板正对着眼睛
        _root.localRotation = Quaternion.LookRotation(offset.normalized, Vector3.up);
        _root.localScale = Vector3.one * scale;
        _plateMat = new Material(material) { renderQueue = 4010 };
        _plateMat.SetColor(ColorId, new Color(0.25f, 0.25f, 0.3f, 0.75f));
        _digitMat = new Material(material) { renderQueue = 4011 };
        var plate = new MeshBuilder();
        plate.AddBox(Vector3.zero, new Vector3(0.15f, 0.056f, 0.002f), TrainColor.Black);
        var pm = new Mesh { name = "CoinHudPlate" };
        plate.WriteTo(pm);
        Add("Plate", pm, _plateMat, Vector3.zero);
        _digits = new Mesh { name = "CoinHudDigits" };
        _digits.MarkDynamic();
        // 数字的正面朝 -z（朝着相机），放在底板前面一点
        Add("Digits", _digits, _digitMat, new Vector3(0f, 0f, -0.004f));
        _root.gameObject.SetActive(false);
        return true;

        void Add(string name, Mesh mesh, Material mat, Vector3 at)
        {
            var go = new GameObject(name);
            go.layer = UiPanel.Layer;
            go.transform.SetParent(_root, false);
            go.transform.localPosition = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    void LateUpdate()
    {
        if (_root == null || !_root.gameObject.activeSelf)
            return;
        float dt = Time.deltaTime;
        if (_wallet != null)
            Target = Mathf.Max(0, _wallet());
        // 数字朝目标滚过去
        float diff = Target - _value;
        if (Mathf.Abs(diff) > 0.001f)
            _value = Mathf.MoveTowards(_value, Target, Mathf.Max(minRate, Mathf.Abs(diff) * catchUp) * dt);
        int shown = Mathf.RoundToInt(_value);
        if (shown != Shown)
        {
            Shown = shown;
            Sfx.Play2D("count_tick");
            var b = new MeshBuilder();
            ShopDigits.Number(b, shown, true, false, TrainColor.White, 0.13f);
            b.WriteTo(_digits);
        }
        // 淡入、到时间淡出
        bool fading = _hideAt > 0f && Time.time >= _hideAt;
        Alpha = Mathf.MoveTowards(Alpha, fading ? 0f : 1f, dt / Mathf.Max(0.05f, fading ? fadeSeconds : 0.25f));
        _plateMat.SetFloat(AlphaId, Alpha);
        _digitMat.SetFloat(AlphaId, Alpha);
        if (fading && Alpha <= 0f)
        {
            _showing = false;
            _hideAt = -1f;
            _root.gameObject.SetActive(false);
        }
    }

    void OnDestroy()
    {
        if (_plateMat != null) Destroy(_plateMat);
        if (_digitMat != null) Destroy(_digitMat);
        if (_digits != null) Destroy(_digits);
        if (_root != null) Destroy(_root.gameObject);
    }
}
