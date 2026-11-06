using UnityEngine;

/// <summary>
/// 铁轨和车轮共用的尺寸。轨距、钢轨头宽、轨顶高度只在这里定义一次，
/// 车厢生成器（车轮位置、踏面宽度）和铁轨生成器都读这一份，改一处两边一起变。
/// 坐标约定：X 横向（向右），Y 向上，Z 沿轨道前进方向；单位米。
/// </summary>
[CreateAssetMenu(menuName = "CallMeMerlin/Train/Rail Spec", fileName = "RailSpec")]
public class RailSpec : ScriptableObject
{
    [Header("钢轨")]
    [Tooltip("两根钢轨中心线之间的距离。车轮踏面中心就在这两条线上。")]
    public float gauge = 0.30f;
    [Tooltip("钢轨头宽度，也是车轮踏面宽度。")]
    public float railHeadWidth = 0.035f;
    public float railHeight = 0.045f;
    public float railFootWidth = 0.05f;

    [Header("枕木")]
    public float sleeperHeight = 0.03f;
    public float sleeperWidth = 0.07f;
    [Tooltip("枕木伸出钢轨外侧的长度（每边）。")]
    public float sleeperOverhang = 0.08f;
    public float sleeperSpacing = 0.15f;

    /// <summary>轨顶离铁轨底面（地面）的高度。车厢原点放在轨顶上。</summary>
    public float RailTop => sleeperHeight + railHeight;
    public float SleeperLength => gauge + railHeadWidth + 2f * sleeperOverhang;
}
