using UnityEngine;

/// <summary>
/// 单手掌心爆炸 Blast 法术 — 触发层。
///
/// 触发条件：单手 PalmOpen 手势
/// 职责：校验手心朝向条件 → 计算爆炸方向（水平方向是 Camera→Palm 在 XZ 平面的投影；火、风再加上手掌的俯仰）→ 确定生成位置（地面/掌心） → 构建 SpellPayload → FireEffects()
/// VFX 由同 GameObject 上的 BlastVfxEffect 负责，触发层不感知特效细节。
/// </summary>
public class BlastBehaviour : SpellBehaviour
{
    /// <summary>每种元素的落地生成配置（Prefab 已迁移至 BlastVfxEffect）</summary>
    [System.Serializable]
    public class ElementConfig
    {
        [Tooltip("勾选后从掌心向下 Raycast，以地面撞击点为生成位置")]
        public bool isSpawnOnGround;
    }

    [Header("各元素落地配置")]
    [SerializeField] ElementConfig fireConfig;
    [SerializeField] ElementConfig windConfig;
    [SerializeField] ElementConfig waterConfig;
    [SerializeField] ElementConfig earthConfig;

    [Header("触发参数")]
    [SerializeField] float blastDistance   = 2f;
    [Tooltip("不落地的 Blast（火、风）起点沿施法方向前移的距离（米），让爆发离开眼前，减少 VR 里的满屏 overdraw。")]
    [SerializeField] float palmForwardOffset = 0.4f;
    [SerializeField] float groundRayLength = 10f;
    [Tooltip("不落地的 Blast（火、风）可以跟着手掌上下倾斜：最多朝下、朝上各多少度。")]
    [SerializeField] float maxPitchDown = 60f, maxPitchUp = 40f;

    [Header("触发约束（宽容度）")]
    [Tooltip("手心 Z 轴与 Camera Z 轴夹角上限（度）；超出则触发失败")]
    [SerializeField] float palmFacingTolerance = 45f;
    [Tooltip("手心 Y 轴在世界空间的最低 Y 分量（0=水平，1=完全朝上）；低于此值则触发失败")]
    [SerializeField] float palmUpThreshold = 0.5f;

    // ── 激活条件 ──────────────────────────────────────────────────────

    public override MagicElement RequiredElement => MagicElement.Unknown;
    public override bool         IsTwoHanded     => false;
    public override HandPose     TriggerPose     => HandPose.PalmOpen;

    // ── 法术逻辑 ──────────────────────────────────────────────────────

    protected override void OnExecute()
    {
        var palm = handInput.GetJointPosition(HandJoint.Palm);
        if (palm == null) return;

        var cam = Camera.main;
        if (!ValidateBlastConditions(palm, cam, out Vector3 blastDir)) return;

        bool    spawnOnGround = GetConfig(trailResult.element)?.isSpawnOnGround ?? false;
        Vector3 source        = GetSpawnPosition(palm, spawnOnGround);
        if (!spawnOnGround)
        {
            // 火、风：跟着手掌的俯仰倾斜（水平方向仍然是 Camera→手心），这样能朝地上的小人打
            float pitch = Mathf.Asin(Mathf.Clamp(palm.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, -maxPitchDown, maxPitchUp);
            Vector3 right = Vector3.Cross(Vector3.up, blastDir);
            blastDir = Quaternion.AngleAxis(-pitch, right) * blastDir;
            source += blastDir * palmForwardOffset;
        }
        Vector3 target        = source + blastDir * blastDistance;
        // 朝下打时，爆发的终点停在地板上，不钻到地板下面
        if (!spawnOnGround && blastDir.y < -0.05f &&
            SpellLayers.SpellRaycast(source, blastDir, out RaycastHit floorHit, blastDistance, SpellLayers.FloorMask))
            target = floorHit.point;

        FireEffects(new SpellPayload
        {
            Element   = trailResult.element,
            Source    = source,
            Target    = target,
            HandInput = handInput,
        });
    }

    // ── 工具方法 ──────────────────────────────────────────────────────

    /// <summary>
    /// 校验 Blast 触发条件，同时输出 XZ 平面上的释放方向。
    /// 条件 1：手心 Y 轴（up）朝上分量 >= palmUpThreshold。
    /// 条件 2：手心 Z 轴（forward）与 Camera forward 在 XZ 平面的夹角 <= palmFacingTolerance。
    /// 方向：Camera 位置 → 手心位置 向量在 XZ 平面的投影（归一化）。
    /// </summary>
    bool ValidateBlastConditions(Transform palm, Camera cam, out Vector3 blastDir)
    {
        blastDir = Vector3.forward;

        if (palm.up.y < palmUpThreshold)
        {
            Debug.LogWarning($"[BlastBehaviour] 手心 Y 轴未朝上（up.y={palm.up.y:F2} < {palmUpThreshold}），触发失败");
            return false;
        }

        Vector3 camForwardFlat  = new Vector3(cam.transform.forward.x, 0f, cam.transform.forward.z).normalized;
        Vector3 palmForwardFlat = new Vector3(palm.forward.x, 0f, palm.forward.z).normalized;
        float   facingAngle     = Vector3.Angle(palmForwardFlat, camForwardFlat);
        if (facingAngle > palmFacingTolerance)
        {
            Debug.LogWarning($"[BlastBehaviour] 手心朝向与 Camera 朝向夹角 {facingAngle:F1}° 超出容差 {palmFacingTolerance}°，触发失败");
            return false;
        }

        Vector3 camToPalm = palm.position - cam.transform.position;
        Vector3 projected  = new Vector3(camToPalm.x, 0f, camToPalm.z);
        blastDir = projected.sqrMagnitude > 0.0001f ? projected.normalized : camForwardFlat;

        return true;
    }

    Vector3 GetSpawnPosition(Transform palm, bool spawnOnGround)
    {
        if (!spawnOnGround) return palm.position;

        Ray ray = new Ray(palm.position, Vector3.down);
        if (SpellLayers.SpellRaycast(ray.origin, ray.direction, out RaycastHit hit, groundRayLength, SpellLayers.GroundMask))
            return hit.point;

        Debug.LogWarning("[BlastBehaviour] isSpawnOnGround: 未检测到地面 Collider，回退到掌心位置");
        return palm.position;
    }

    ElementConfig GetConfig(MagicElement element)
    {
        switch (element)
        {
            case MagicElement.Fire:  return fireConfig;
            case MagicElement.Wind:  return windConfig;
            case MagicElement.Water: return waterConfig;
            case MagicElement.Earth: return earthConfig;
            default:                 return null;
        }
    }
}
