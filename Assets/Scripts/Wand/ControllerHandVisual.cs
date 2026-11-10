using UnityEngine;

/// <summary>
/// 手柄驱动的手部模型（不读手部追踪）。每只手一个组件：
///  - 拿法杖的手（<see cref="wand"/> 不为空）：手固定成握杖的姿势，挂在杖上跟着杖走；
///  - 空着的手：跟着手柄走，握键按得越深手握得越紧（Flex），扳机控制拇指食指捏合（Pinch）。
/// 模型和动画用 Photon 示例里带的那套手（OculusSampleFrameworkHands），动画控制器的参数是 Flex / Pinch。
/// </summary>
public class ControllerHandVisual : MonoBehaviour
{
    public bool leftHand;
    [Tooltip("手的模型：OSFLeftHand / OSFRightHand 预制体里的 Offset/x_hand_skeletal_lowres。")]
    public GameObject handModel;
    [Tooltip("这只手拿着的法杖。不为空时手固定成握杖姿势。")]
    public Wand wand;

    [Header("握杖")]
    [Tooltip("握杖时手握紧的程度（动画参数 Flex）：0.84 是四分之三握拳，1 是握死。")]
    [Range(0f, 1f)] public float wandFlex = 0.84f;
    [Tooltip("手的模型相对法杖握点的位置和朝向（由 WandSetup 按手的骨骼算出来）。")]
    public Vector3 wandHandPosition;
    public Quaternion wandHandRotation = Quaternion.identity;

    [Header("空手")]
    [Tooltip("手的模型相对手柄的位置和朝向。")]
    public Vector3 freeHandPosition;
    public Vector3 freeHandEuler;

    Transform _model;
    Animator _animator;
    static readonly int k_Flex = Animator.StringToHash("Flex"), k_Pinch = Animator.StringToHash("Pinch");

    void Start()
    {
        if (handModel == null)
            return;
        var go = Instantiate(handModel, transform, false);
        go.name = leftHand ? "HandVisual_L" : "HandVisual_R";
        _model = go.transform;
        _animator = go.GetComponent<Animator>();
        if (_animator != null)
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        // 预制体里带的脚本要靠联网的手柄组件驱动，这里不用
        foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true))
            Destroy(mb);
        foreach (var c in go.GetComponentsInChildren<Collider>(true))
            Destroy(c);
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (r is SkinnedMeshRenderer smr)
                smr.updateWhenOffscreen = true;
        }
    }

    void LateUpdate()
    {
        if (_model == null)
            return;
        var s = ControllerHand.Get(leftHand).Read();
        bool show = s.tracked && (wand == null || wand.Visible);
        if (_model.gameObject.activeSelf != show)
            _model.gameObject.SetActive(show);
        if (!show)
            return;
        if (wand != null)
        {
            // 杖这一帧已经更新过位置（Wand 在 Update 里），手贴着握点
            Quaternion rot = wand.Rotation;
            _model.SetPositionAndRotation(wand.Grip + rot * wandHandPosition, rot * wandHandRotation);
            if (_animator != null)
            {
                _animator.SetFloat(k_Flex, wandFlex);
                _animator.SetFloat(k_Pinch, 0f);
            }
        }
        else
        {
            _model.SetPositionAndRotation(s.position + s.rotation * freeHandPosition, s.rotation * Quaternion.Euler(freeHandEuler));
            if (_animator != null)
            {
                _animator.SetFloat(k_Flex, s.grip);
                _animator.SetFloat(k_Pinch, s.trigger);
            }
        }
    }
}
