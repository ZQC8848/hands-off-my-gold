using UnityEngine;

/// <summary>
/// 小人的脸：换表情就是把身体网格的"脸"材质槽换成另一个材质（同一张脸的小人仍然共用材质，不新建实例）。
///  - <see cref="SetBase"/>：常驻表情，跟着小人的状态走（追车、偷金币、逃跑……）；
///  - <see cref="Flash"/>：临时表情，过几秒自动回到常驻表情（被打中）；
///  - 常驻表情如果配了闭眼版，会每隔几秒眨一下眼。
/// 表情由小人的状态代码来设，不绑在动画上：同一个跑步动画，追车和逃跑时表情不同。
/// </summary>
public class MinionFace : MonoBehaviour
{
    public MinionFaceSet faces;
    [Tooltip("身体的蒙皮网格（留空自动找有骨骼的那个）。")]
    public SkinnedMeshRenderer body;
    [Tooltip("脸在材质数组里的下标（素材包的小人是 1）。")]
    public int faceSlot = 1;
    public MinionExpression startExpression = MinionExpression.Sneaky;
    [Tooltip("两次眨眼之间的间隔范围（秒）。")]
    public Vector2 blinkInterval = new Vector2(2.2f, 5f);
    [Tooltip("闭眼的时长（秒）。")]
    public float blinkDuration = 0.11f;

    Material[] _mats;
    MinionExpression _base, _flash;
    float _flashLeft, _nextBlink, _blinkLeft;
    Material _shown;

    public MinionExpression Base => _base;
    /// <summary>现在显示的表情（临时表情优先）。</summary>
    public MinionExpression Current => _flashLeft > 0f ? _flash : _base;

    void Awake()
    {
        if (body == null)
            foreach (var s in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (s.bones.Length > 0)
                {
                    body = s;
                    break;
                }
        if (body != null)
            _mats = body.sharedMaterials;
        _base = startExpression;
        ScheduleBlink();
    }

    void OnEnable() => Apply();

    /// <summary>设常驻表情。</summary>
    public void SetBase(MinionExpression e)
    {
        if (_base == e)
            return;
        _base = e;
        _blinkLeft = 0f;
        ScheduleBlink();
        Apply();
    }

    /// <summary>显示一个临时表情，seconds 秒后回到常驻表情。</summary>
    public void Flash(MinionExpression e, float seconds = 0.4f)
    {
        _flash = e;
        _flashLeft = seconds;
        _blinkLeft = 0f;
        Apply();
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (_flashLeft > 0f)
        {
            _flashLeft -= dt;
            if (_flashLeft <= 0f)
            {
                ScheduleBlink();
                Apply();
            }
            return;
        }
        if (_blinkLeft > 0f)
        {
            _blinkLeft -= dt;
            if (_blinkLeft <= 0f)
            {
                ScheduleBlink();
                Apply();
            }
            return;
        }
        _nextBlink -= dt;
        if (_nextBlink <= 0f)
        {
            var en = faces != null ? faces.Get(_base) : null;
            if (en != null && en.blink != null)
            {
                _blinkLeft = blinkDuration;
                Apply();
            }
            else
            {
                ScheduleBlink();
            }
        }
    }

    void ScheduleBlink() => _nextBlink = Random.Range(blinkInterval.x, blinkInterval.y);

    void Apply()
    {
        if (faces == null || body == null || _mats == null || faceSlot >= _mats.Length)
            return;
        var en = faces.Get(Current);
        if (en == null || en.face == null)
            return;
        Material m = _flashLeft <= 0f && _blinkLeft > 0f && en.blink != null ? en.blink : en.face;
        if (m == _shown)
            return;
        _shown = m;
        // 每次都重新读一遍材质数组：身体颜色可能被别的脚本换过（小偷进场时随机换颜色）
        _mats = body.sharedMaterials;
        _mats[faceSlot] = m;
        body.sharedMaterials = _mats;
    }
}
