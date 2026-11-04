using ByteDance.PICO.XR;
using UnityEngine;

/// <summary>
/// Requests PICO CPU/GPU performance levels when the scene starts.
///
/// The first Swan perf capture (2026-11-03) showed the GPU spending 73% of the test at 726 MHz and
/// only 20% at its 902 MHz maximum while effects were GPU bound. SUSTAINED_HIGH asks the system for
/// a higher clock floor; BOOST is available but PICO warns it is for short bursts (heat, battery).
/// The levels before and after are logged as "[PerfLevel]" so a capture can confirm the effect.
/// </summary>
public class PicoPerformanceLevel : MonoBehaviour
{
    public PxrSettingsLevel cpuLevel = PxrSettingsLevel.SUSTAINED_HIGH;
    public PxrSettingsLevel gpuLevel = PxrSettingsLevel.SUSTAINED_HIGH;

    void Start()
    {
        if (Application.isEditor)
            return;
        var cpu0 = PXR_System.GetPerformanceLevels(PxrPerfSettings.CPU);
        var gpu0 = PXR_System.GetPerformanceLevels(PxrPerfSettings.GPU);
        int cpuResult = PXR_System.SetPerformanceLevels(PxrPerfSettings.CPU, cpuLevel);
        int gpuResult = PXR_System.SetPerformanceLevels(PxrPerfSettings.GPU, gpuLevel);
        Debug.Log($"[PerfLevel] CPU {cpu0} -> {PXR_System.GetPerformanceLevels(PxrPerfSettings.CPU)} (set {cpuLevel}, result {cpuResult}); " +
                  $"GPU {gpu0} -> {PXR_System.GetPerformanceLevels(PxrPerfSettings.GPU)} (set {gpuLevel}, result {gpuResult})");
    }
}
