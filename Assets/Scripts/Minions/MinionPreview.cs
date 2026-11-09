using UnityEngine;

/// <summary>
/// 预览用：Play 模式下在屏幕左边列出按钮，切换小人的动画状态和表情，开关"背麻袋"覆盖层。
/// 只在编辑器里看效果用，正式的小人由状态代码驱动。
/// </summary>
public class MinionPreview : MonoBehaviour
{
    public Animator animator;
    public MinionFace face;
    public string[] states = { "Idle", "Run", "Jump", "Fall", "PickUp", "Dizzy" };
    [Tooltip("每个状态对应的常驻表情（和 states 一一对应）。")]
    public MinionExpression[] stateExpressions =
    {
        MinionExpression.Surprised, MinionExpression.Sneaky, MinionExpression.Surprised,
        MinionExpression.Scared, MinionExpression.Greedy, MinionExpression.Dizzy,
    };
    public bool carry = true;
    Vector2 _scroll;

    void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (face == null) face = GetComponent<MinionFace>();
    }

    void Update()
    {
        if (animator != null && animator.layerCount > 1)
            animator.SetLayerWeight(1, Mathf.MoveTowards(animator.GetLayerWeight(1), carry ? 1f : 0f, Time.deltaTime * 5f));
    }

    void OnGUI()
    {
        GUILayout.BeginArea(new Rect(10, 10, 190, Screen.height - 20), GUI.skin.box);
        GUILayout.Label("动画");
        for (int i = 0; i < states.Length; i++)
            if (GUILayout.Button(states[i]))
            {
                animator.CrossFadeInFixedTime(states[i], 0.12f, 0);
                if (face != null && i < stateExpressions.Length)
                    face.SetBase(stateExpressions[i]);
            }
        carry = GUILayout.Toggle(carry, "背麻袋");
        if (GUILayout.Button("被打中（临时表情）") && face != null)
            face.Flash(MinionExpression.Hit, 0.4f);
        GUILayout.Space(6);
        GUILayout.Label("表情");
        _scroll = GUILayout.BeginScrollView(_scroll);
        if (face != null)
            foreach (MinionExpression e in System.Enum.GetValues(typeof(MinionExpression)))
                if (GUILayout.Button(e.ToString()))
                    face.SetBase(e);
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }
}
