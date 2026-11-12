using UnityEngine;

/// <summary>一直水平转向玩家（只绕竖轴转，不仰头低头）。商人用。</summary>
public class LookAtPlayer : MonoBehaviour
{
    [Tooltip("每秒最多转多少度。")]
    public float turnSpeed = 240f;

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null)
            return;
        Vector3 to = cam.transform.position - transform.position;
        to.y = 0f;
        if (to.sqrMagnitude < 1e-4f)
            return;
        var want = Quaternion.LookRotation(to, Vector3.up);
        transform.rotation = Quaternion.RotateTowards(transform.rotation, want, turnSpeed * Time.deltaTime);
    }
}
