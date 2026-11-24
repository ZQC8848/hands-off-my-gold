using System.Text;
using ByteDance.PICO.XR;
using UnityEngine;

/// <summary>
/// 眼动探针（只在开发包里出现）：看 PICO Swan 上眼动追踪到底给什么数，决定激光墨镜能不能用"瞪大眼"发射。
/// 头前方挂一块字，实时显示：设备支不支持、追踪状态、左右眼的睁眼程度（两种接口各读一遍）、视线方向和头的夹角；
/// 同样的内容每 0.25 秒往日志里写一行（[EyeProbe]）。两个握键和两个扳机同时按住 1 秒，把记录的最小、最大值清零重新记。
/// 用法：戴上后依次做"正常看、瞪大、眯眼、眨眼"，每种保持两三秒。
/// </summary>
public class EyeProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // 2026-11-24 量完了（结果见 EyeGaze 和设计文档 §12.12），平时不出现。要再量时把 Enabled 改成 true
        if (!Enabled || !Debug.isDebugBuild)
            return;
        var go = new GameObject("EyeProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<EyeProbe>();
#endif
    }

    const bool Enabled = false;

    TextMesh _text;
    bool _supported, _started;
    int _supportCode = -999, _startCode = -999, _modes;
    float _logAt, _resetHold;
    float _minL = 9f, _maxL = -9f, _minR = 9f, _maxR = -9f;
    readonly StringBuilder _sb = new();

    void Start()
    {
        var modes = new EyeTrackingMode[0];
        try
        {
            _supportCode = PXR_MotionTracking.GetEyeTrackingSupported(ref _supported, ref _modes, ref modes);
            if (_supported)
            {
                var info = new EyeTrackingStartInfo { needCalibration = 1, mode = EyeTrackingMode.PXR_ETM_BOTH };
                _startCode = PXR_MotionTracking.StartEyeTracking(ref info);
                _started = _startCode == 0;
            }
        }
        catch (System.Exception e)
        {
            Debug.LogError("[EyeProbe] 启动眼动追踪出错：" + e);
        }
        Debug.Log($"[EyeProbe] 支持={_supported}（返回 {_supportCode}，模式 {_modes} 种），StartEyeTracking 返回 {_startCode}，PXR_Manager.eyeTracking={(PXR_Manager.Instance != null ? PXR_Manager.Instance.eyeTracking.ToString() : "没有 PXR_Manager")}");
    }

    void OnDestroy()
    {
        if (!_started)
            return;
        var stop = new EyeTrackingStopInfo();
        PXR_MotionTracking.StopEyeTracking(ref stop);
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null)
            return;
        if (_text == null)
        {
            var go = new GameObject("EyeProbeText");
            go.transform.SetParent(transform, false);
            _text = go.AddComponent<TextMesh>();
            _text.fontSize = 60;
            _text.characterSize = 0.0042f;
            _text.anchor = TextAnchor.UpperCenter;
            _text.alignment = TextAlignment.Left;
            _text.color = new Color(0.4f, 1f, 0.5f);
        }
        // 挂在视野下方偏前，不挡正中
        Transform c = cam.transform;
        _text.transform.SetPositionAndRotation(c.position + c.forward * 0.9f - c.up * 0.16f, c.rotation);

        _sb.Clear();
        _sb.Append("EYE PROBE  supported=").Append(_supported).Append(" (").Append(_supportCode).Append(")  start=").Append(_startCode).Append('\n');
        string logLine = $"supported={_supported} start={_startCode}";
        if (_supported)
        {
            bool tracking = false;
            var state = new EyeTrackingState();
            int stateCode = PXR_MotionTracking.GetEyeTrackingState(ref tracking, ref state);
            _sb.Append("tracking=").Append(tracking).Append("  state=").Append(state.code).Append(" (").Append(stateCode).Append(")\n");

            // 接口一：GetEyeOpenness
            float ol = -1f, or = -1f;
            int openCode = PXR_MotionTracking.GetEyeOpenness(ref ol, ref or);
            if (openCode == 0)
            {
                _minL = Mathf.Min(_minL, ol); _maxL = Mathf.Max(_maxL, ol);
                _minR = Mathf.Min(_minR, or); _maxR = Mathf.Max(_maxR, or);
            }
            _sb.Append("openness  L ").Append(ol.ToString("F3")).Append("   R ").Append(or.ToString("F3")).Append("   (").Append(openCode).Append(")\n");
            _sb.Append("  min/max L ").Append(_minL.ToString("F3")).Append(" / ").Append(_maxL.ToString("F3"))
               .Append("   R ").Append(_minR.ToString("F3")).Append(" / ").Append(_maxR.ToString("F3")).Append('\n');

            // 接口二：GetEyeTrackingData（每只眼各自的姿态和睁眼程度，第三个是合起来的视线）
            var get = new EyeTrackingDataGetInfo
            {
                displayTime = 0,
                flags = EyeTrackingDataGetFlags.PXR_EYE_DEFAULT | EyeTrackingDataGetFlags.PXR_EYE_POSITION | EyeTrackingDataGetFlags.PXR_EYE_ORIENTATION
            };
            var data = new EyeTrackingData();
            int dataCode = PXR_MotionTracking.GetEyeTrackingData(ref get, ref data);
            string gaze = "no data";
            string per = "";
            if (dataCode == 0 && data.eyeDatas != null && data.eyeDatas.Length >= 3)
            {
                var l = data.eyeDatas[(int)PerEyeUsage.LeftEye];
                var r = data.eyeDatas[(int)PerEyeUsage.RightEye];
                var b = data.eyeDatas[(int)PerEyeUsage.Combined];
                per = $"L {l.openness:F3} ok{l.isOpennessValid}  R {r.openness:F3} ok{r.isOpennessValid}  C {b.openness:F3} ok{b.isOpennessValid}";
                var q = new Quaternion(b.pose.orientation.x, b.pose.orientation.y, b.pose.orientation.z, b.pose.orientation.w);
                var p = new Vector3(b.pose.position.x, b.pose.position.y, b.pose.position.z);
                Vector3 f = q * Vector3.forward;
                // 不知道这个姿态是在哪个坐标系里（头的、还是追踪空间的）、z 朝哪边：两种假设各算一个和头正前方的夹角
                float asLocal = Vector3.Angle(Vector3.forward, f);
                float asLocalFlip = Vector3.Angle(Vector3.forward, new Vector3(f.x, f.y, -f.z));
                float asWorld = Vector3.Angle(c.forward, (c.parent != null ? c.parent.rotation : Quaternion.identity) * f);
                gaze = $"valid{b.isPoseValid} fwd({f.x:F2},{f.y:F2},{f.z:F2}) pos({p.x:F2},{p.y:F2},{p.z:F2}) angle local {asLocal:F0} flip {asLocalFlip:F0} world {asWorld:F0}";
            }
            _sb.Append("data (").Append(dataCode).Append(") open ").Append(per).Append('\n');
            _sb.Append("gaze ").Append(gaze).Append('\n');
            logLine = $"tracking={tracking} state={state.code} | openness L={ol:F3} R={or:F3} code={openCode} min/max L {_minL:F3}/{_maxL:F3} R {_minR:F3}/{_maxR:F3} | data code={dataCode} {per} | gaze {gaze}";
        }
        _sb.Append("normal / wide / squint / blink, hold each 2-3 s\nboth grips + both triggers 1 s: reset min/max");
        _text.text = _sb.ToString();

        // 两个握键加两个扳机按住 1 秒：最小最大值清零
        var a = ControllerHand.Get(true).Read();
        var d = ControllerHand.Get(false).Read();
        bool all = a.grip > 0.7f && d.grip > 0.7f && a.trigger > 0.7f && d.trigger > 0.7f;
        _resetHold = all ? _resetHold + Time.unscaledDeltaTime : 0f;
        if (_resetHold > 1f)
        {
            _resetHold = -5f;
            _minL = _minR = 9f;
            _maxL = _maxR = -9f;
            Debug.Log("[EyeProbe] 最小最大值清零");
        }

        if (Time.unscaledTime - _logAt >= 0.25f)
        {
            _logAt = Time.unscaledTime;
            Debug.Log("[EyeProbe] " + logLine);
        }
    }
}
