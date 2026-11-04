using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PixPlays.ElementalVFX;
using UnityEngine;

// Spike: per-frame performance log on device, tagged with the spell effects alive in that frame.
// Writes <persistentDataPath>/perf_<yyyyMMdd_HHmmss>.csv
//   t, frame, dtMs, cpuMs, gpuMs, particles, vfx
// cpu/gpu come from FrameTimingManager (needs Player Settings > Frame Timing Stats on).
// Every effect spawn and despawn is also logged as "[Perf] spawn <name>" / "[Perf] end <name>"
// so the CSV can be lined up with a pico-cli perf trace by wall-clock time.
public class PerfCaptureRecorder : MonoBehaviour
{
    [Tooltip("Frames between particle-count samples (counting walks every particle system).")]
    public int particleSampleInterval = 10;
    public float flushInterval = 2f;

    readonly FrameTiming[] m_Timing = new FrameTiming[1];
    readonly StringBuilder m_Buffer = new();
    readonly Dictionary<int, string> m_Alive = new();
    readonly List<int> m_Gone = new();
    StreamWriter m_Writer;
    float m_NextFlush;
    int m_Particles;

    void Start()
    {
        var path = Path.Combine(Application.persistentDataPath, $"perf_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");
        m_Writer = new StreamWriter(path);
        m_Writer.WriteLine($"# start {System.DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} device={SystemInfo.deviceModel} gpu={SystemInfo.graphicsDeviceName} refresh={Screen.currentResolution.refreshRateRatio.value:F1}");
        m_Writer.WriteLine("t,frame,dtMs,cpuMs,gpuMs,particles,vfx");
        Debug.Log($"[Perf] recording to {path}");
    }

    void Update()
    {
        FrameTimingManager.CaptureFrameTimings();
        double cpu = -1, gpu = -1;
        if (FrameTimingManager.GetLatestTimings(1, m_Timing) > 0)
        {
            cpu = m_Timing[0].cpuFrameTime;
            gpu = m_Timing[0].gpuFrameTime;
        }

        // Track spell effects by instance so spawns and ends are exact.
        var vfxs = FindObjectsByType<BaseVfx>(FindObjectsSortMode.None);
        m_Gone.Clear();
        m_Gone.AddRange(m_Alive.Keys);
        foreach (var v in vfxs)
        {
            int id = v.GetInstanceID();
            if (m_Alive.ContainsKey(id)) { m_Gone.Remove(id); continue; }
            var name = v.name.Replace("(Clone)", "").Trim();
            m_Alive[id] = name;
            Debug.Log($"[Perf] spawn {name} t={Time.realtimeSinceStartup:F3} frame={Time.frameCount}");
        }
        foreach (var id in m_Gone)
        {
            Debug.Log($"[Perf] end {m_Alive[id]} t={Time.realtimeSinceStartup:F3}");
            m_Alive.Remove(id);
        }

        if (Time.frameCount % particleSampleInterval == 0)
            m_Particles = vfxs.Sum(v => v.GetComponentsInChildren<ParticleSystem>().Sum(p => p.particleCount));

        m_Buffer.Append(Time.realtimeSinceStartup.ToString("F4")).Append(',')
            .Append(Time.frameCount).Append(',')
            .Append((Time.unscaledDeltaTime * 1000f).ToString("F2")).Append(',')
            .Append(cpu.ToString("F2")).Append(',')
            .Append(gpu.ToString("F2")).Append(',')
            .Append(m_Particles).Append(',')
            .Append(string.Join("|", m_Alive.Values.OrderBy(x => x))).Append('\n');

        if (Time.unscaledTime >= m_NextFlush)
        {
            m_NextFlush = Time.unscaledTime + flushInterval;
            Flush();
        }
    }

    void Flush()
    {
        if (m_Writer == null || m_Buffer.Length == 0) return;
        m_Writer.Write(m_Buffer.ToString());
        m_Writer.Flush();
        m_Buffer.Clear();
    }

    void OnApplicationPause(bool paused) { if (paused) Flush(); }

    void OnDestroy()
    {
        Flush();
        m_Writer?.Dispose();
        m_Writer = null;
    }
}
