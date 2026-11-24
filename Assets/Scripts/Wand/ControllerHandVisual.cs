using UnityEngine;

/// <summary>
/// 手柄驱动的手部模型（不读手部追踪）。每只手一个组件，用 PICO SDK 自带的"握着手柄的手"
/// （Resources/Controller/PICO 4U L/R WithHand：一只手 + 手柄模型 + 按键动画，是按 PICO 手柄做的，位置和真实的手一致）。
///  - 空手、或者松开了法杖：手和手柄模型一起显示，跟着手柄走；扳机、握键、A/B（X/Y）键按下时对应的手指跟着动；
///  - 握着法杖（<see cref="wand"/> 不为空而且握在手里）：手还在手柄的位置，保持握住的姿势，手柄模型藏起来，
///    法杖摆在手心里（位置由 <see cref="Wand.gripOffset"/> 定，对准 <see cref="PalmOffset"/>）。扳机还是会带动食指。
/// 动画层的名字和 SDK 的 PXR_ControllerWithHandAnimator 一样；这里自己驱动，
/// 因为那个脚本只在 Start 时找一次手柄，而且测试要能喂假数据。
/// </summary>
public class ControllerHandVisual : MonoBehaviour
{
    public bool leftHand;
    [Tooltip("（不再使用）这只手握着哪根杖现在由 Wand.HeldIn 查。留着是为了不丢场景里已有的引用。")]
    public Wand wand;
    [Tooltip("按键动画过渡的快慢（每秒变化多少）。")]
    public float blendSpeed = 14f;

    /// <summary>握着手柄时拳心的位置（手柄自己的坐标，米）：中指、无名指、小指围成的空心。按模型骨骼量出来的。</summary>
    public static Vector3 PalmOffset(bool left) => new Vector3(left ? -0.006f : 0.006f, -0.030f, -0.038f);

    Transform _model;
    Animator _animator;
    Renderer[] _controllerParts = new Renderer[0];
    int _triggerTouch, _triggerPress, _gripPress, _aTouch, _aPress, _bTouch, _bPress;
    float _wTriggerTouch, _wA, _wB;

    void Start()
    {
        var prefab = Resources.Load<GameObject>(leftHand ? "Controller/PICO 4U L WithHand" : "Controller/PICO 4U R WithHand");
        if (prefab == null)
        {
            Debug.LogWarning("[ControllerHandVisual] 找不到 PICO SDK 的手柄手模型");
            return;
        }
        var go = Instantiate(prefab, transform, false);
        go.name = leftHand ? "HandVisual_L" : "HandVisual_R";
        _model = go.transform;
        // SDK 的驱动脚本和电量显示不用
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            Destroy(mb);
        _animator = go.GetComponentInChildren<Animator>(true);
        var parts = new System.Collections.Generic.List<Renderer>();
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r is SkinnedMeshRenderer smr)
                smr.updateWhenOffscreen = true;
            if (r.name.StartsWith("o_com"))      // 手柄本体和电量灯；手的网格叫 base_left / base_right
                parts.Add(r);
        }
        _controllerParts = parts.ToArray();
        if (_animator != null)
        {
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _triggerTouch = _animator.GetLayerIndex("trigger_touch");
            _triggerPress = _animator.GetLayerIndex("trigger_press");
            _gripPress = _animator.GetLayerIndex("grip_press");
            _aTouch = _animator.GetLayerIndex("X_A_touch");
            _aPress = _animator.GetLayerIndex("X_A_press");
            _bTouch = _animator.GetLayerIndex("Y_B_touch");
            _bPress = _animator.GetLayerIndex("Y_B_press");
        }
        go.SetActive(false);
    }

    void LateUpdate()
    {
        if (_model == null)
            return;
        var s = ControllerHand.Get(leftHand).Read();
        if (_model.gameObject.activeSelf != s.tracked)
            _model.gameObject.SetActive(s.tracked);
        if (!s.tracked)
            return;
        _model.SetPositionAndRotation(s.position, s.rotation);
        bool holding = Wand.HeldIn(leftHand) != null || RepairGun.HeldIn(leftHand) != null;
        foreach (var r in _controllerParts)
            if (r.enabled == holding)
                r.enabled = !holding;
        if (_animator == null)
            return;
        float step = blendSpeed * Time.deltaTime;
        // 食指：碰到扳机就搭上去，按下多少弯多少
        _wTriggerTouch = Mathf.MoveTowards(_wTriggerTouch, s.trigger > 0.02f ? 1f : 0f, step);
        SetLayer(_triggerTouch, _wTriggerTouch);
        SetLayer(_triggerPress, s.trigger);
        // 握着杖时手一直是握紧的
        SetLayer(_gripPress, holding ? 1f : s.grip);
        // 拇指：握着杖时不去按键
        _wA = Mathf.MoveTowards(_wA, !holding && s.primaryButton ? 1f : 0f, step);
        _wB = Mathf.MoveTowards(_wB, !holding && s.secondaryButton ? 1f : 0f, step);
        SetLayer(_aTouch, _wA);
        SetLayer(_aPress, _wA);
        SetLayer(_bTouch, _wB);
        SetLayer(_bPress, _wB);
    }

    void SetLayer(int layer, float weight)
    {
        if (layer >= 0)
            _animator.SetLayerWeight(layer, weight);
    }
}
