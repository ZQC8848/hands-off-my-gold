using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using ByteDance.PICO.XR;
#endif

/// <summary>
/// PICO Swan 的视线方向（激光墨镜瞄准用）。用到的时候才启动眼动追踪（第一次会弹系统的权限窗口）。
///
/// 2026-11-24 用探针在真机上量到的：
///  - GetEyeTrackingData 里"合起来的视线"姿态是有效的，位置是房间坐标；
///  - GetEyeOpenness 只有 0 和 1（看得到眼睛 / 看不到），正常睁眼就是 1，所以"瞪大眼"测不出来；
///  - 姿态是右手坐标系的原始数，要转成 Unity 的。按探针的数据推断方向应该是 (−x, −y, z)（转头时原始方向转的角度是头的两倍、
///    往下看时原始的 y 是正的），但没有单独验证过。所以这里同时算几种换法，哪一种长期和头的朝向最接近就用哪一种
///    （人的视线离头的正前方很少超过 30°，换错了的那几种一转头就差得很远），并把选了哪一种写进日志。
/// 编辑器里、设备不支持、没给权限、眼睛没被看到时 <see cref="TryGet"/> 返回 false，用的地方退回头的朝向。
/// </summary>
public static class EyeGaze
{
    const int Candidates = 6;
    static readonly float[] s_Err = new float[Candidates];
    static int s_Pick;
    static bool s_Tried, s_Started, s_HasErr;
    static float s_LogAt;

    public static bool Started => s_Started;
    /// <summary>现在用的是第几种换法、它和头的朝向平均差多少度（测试用）。</summary>
    public static int Pick => s_Pick;
    public static float PickError => s_Err[s_Pick];

    public static void EnsureStarted()
    {
        if (s_Tried)
            return;
        s_Tried = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            bool supported = false;
            int count = 0;
            var modes = new EyeTrackingMode[0];
            int a = PXR_MotionTracking.GetEyeTrackingSupported(ref supported, ref count, ref modes);
            int b = -999;
            if (supported)
            {
                var info = new EyeTrackingStartInfo { needCalibration = 1, mode = EyeTrackingMode.PXR_ETM_BOTH };
                b = PXR_MotionTracking.StartEyeTracking(ref info);
                s_Started = b == 0;
            }
            Debug.Log($"[EyeGaze] 眼动追踪：支持 {supported}（{a}），启动返回 {b}");
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("[EyeGaze] 启动眼动追踪出错，用头的朝向代替：" + e.Message);
        }
#endif
    }

    /// <summary>视线的方向（世界坐标）。拿不到、或者几种换法没有一种靠谱时返回 false。</summary>
    public static bool TryGet(Transform head, out Vector3 direction)
    {
        direction = head.forward;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!s_Started)
            return false;
        var get = new EyeTrackingDataGetInfo
        {
            displayTime = 0,
            flags = EyeTrackingDataGetFlags.PXR_EYE_DEFAULT | EyeTrackingDataGetFlags.PXR_EYE_POSITION | EyeTrackingDataGetFlags.PXR_EYE_ORIENTATION
        };
        var data = new EyeTrackingData();
        if (PXR_MotionTracking.GetEyeTrackingData(ref get, ref data) != 0 || data.eyeDatas == null || data.eyeDatas.Length < 3)
            return false;
        var both = data.eyeDatas[(int)PerEyeUsage.Combined];
        if (both.isPoseValid == 0)
            return false;
        var q = new Quaternion(both.pose.orientation.x, both.pose.orientation.y, both.pose.orientation.z, both.pose.orientation.w);
        if (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w < 0.5f)
            return false;
        return Resolve(head, q * Vector3.forward, out direction);
#else
        return false;
#endif
    }

    /// <summary>原始方向 f 的几种换法里挑一种。分开写是为了编辑器里也能测挑选的逻辑。</summary>
    public static bool Resolve(Transform head, Vector3 f, out Vector3 direction)
    {
        Quaternion space = head.parent != null ? head.parent.rotation : Quaternion.identity;   // 追踪空间 → 世界
        var c = new Vector3[Candidates];
        c[0] = space * new Vector3(-f.x, -f.y, f.z);    // 推断的换法：右手系、朝 −z
        c[1] = space * f;
        c[2] = space * new Vector3(f.x, f.y, -f.z);
        c[3] = space * new Vector3(-f.x, f.y, f.z);
        c[4] = head.rotation * f;                        // 相对头的
        c[5] = head.rotation * new Vector3(-f.x, -f.y, f.z);
        float k = s_HasErr ? 1f - Mathf.Exp(-Time.unscaledDeltaTime / 3f) : 1f;
        s_HasErr = true;
        int best = 0;
        for (int i = 0; i < Candidates; i++)
        {
            s_Err[i] = Mathf.Lerp(s_Err[i], Vector3.Angle(head.forward, c[i]), k);
            if (s_Err[i] < s_Err[best])
                best = i;
        }
        if (best != s_Pick && s_Err[best] + 4f < s_Err[s_Pick])
        {
            Debug.Log($"[EyeGaze] 视线的换法从第 {s_Pick} 种改成第 {best} 种（和头的朝向平均差 {s_Err[s_Pick]:F0}° → {s_Err[best]:F0}°）");
            s_Pick = best;
        }
        if (Time.unscaledTime - s_LogAt > 5f)
        {
            s_LogAt = Time.unscaledTime;
            Debug.Log($"[EyeGaze] 用第 {s_Pick} 种换法，各种换法和头的朝向平均差：{s_Err[0]:F0} {s_Err[1]:F0} {s_Err[2]:F0} {s_Err[3]:F0} {s_Err[4]:F0} {s_Err[5]:F0} 度");
        }
        direction = c[s_Pick];
        return s_Err[s_Pick] < 28f && Vector3.Angle(head.forward, direction) < 50f;
    }
}
