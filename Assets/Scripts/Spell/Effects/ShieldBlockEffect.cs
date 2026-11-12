using UnityEngine;

/// <summary>
/// Shield combat effect. Enables blocking on the casting player while Shield is active.
/// </summary>
public class ShieldBlockEffect : MonoBehaviour, ISpellEffect
{
    [Header("Block")]
    [SerializeField, Range(0f, 1f)] float blockedDamageMultiplier = 0f;

    MyNetworkPlayer _player;

    public void OnSpellActivate(SpellPayload payload)
    {
        DeactivateInternal();

        _player = CombatTargeting.GetCasterPlayer(payload.HandInput);
        if (_player == null)
        {
            Debug.LogWarning("[ShieldBlockEffect] No MyNetworkPlayer found for caster.");
            return;
        }

        // 玩家没有血量了，护盾不再减伤，只剩特效
    }

    public void OnSpellUpdate(SpellPayload payload) { }

    public void OnSpellDeactivate()
    {
        DeactivateInternal();
    }

    void OnDisable()
    {
        DeactivateInternal();
    }

    void DeactivateInternal()
    {
        _player = null;
    }
}
