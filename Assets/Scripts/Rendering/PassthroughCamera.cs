using ByteDance.PICO.XR;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Puts the XR camera into the state PICO video see-through needs and turns passthrough on:
/// transparent solid clear, no HDR, no post-processing. The scene's skybox stays assigned so
/// ambient lighting still comes from it; it is just not drawn as a background.
/// Premultiplied alpha for the compositor is set on PXR_Manager (usePremultipliedAlpha).
/// </summary>
[RequireComponent(typeof(Camera))]
public class PassthroughCamera : MonoBehaviour
{
    /// <summary>当前场景是否处于 MR（passthrough）模式。法术系统用它关闭 MR 下不可用的法术。</summary>
    public static bool IsActive { get; private set; }

    void OnEnable() => IsActive = true;
    void OnDisable() => IsActive = false;

    void Start()
    {
        var cam = GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0, 0, 0, 0);
        cam.allowHDR = false;
        cam.GetUniversalAdditionalCameraData().renderPostProcessing = false;

        PXR_Manager.VstDisplayStatusChanged += OnVstStatus;
        PXR_Manager.EnableVideoSeeThrough = true;
    }

    void OnDestroy() => PXR_Manager.VstDisplayStatusChanged -= OnVstStatus;

    static void OnVstStatus(PxrVstStatus status) => Debug.Log($"[Passthrough] VST status {status}");
}
