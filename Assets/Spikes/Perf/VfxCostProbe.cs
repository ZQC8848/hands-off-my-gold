using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using PixPlays.ElementalVFX;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Spike: plays each spell VFX prefab the way the spell effects do offline
// (Instantiate + BaseVfx.Play(new VfxData(...))) and records per-effect cost.
// Absolute times are from the editor and do not transfer to the headset; compare effects
// against each other and against the baseline. Results go to Temp/vfx_probe.tsv.
public class VfxCostProbe : MonoBehaviour
{
    [System.Serializable]
    public struct Entry
    {
        public string label;
        public BaseVfx prefab;
        public float duration;
        public float radius;
        public float targetDistance;
    }

    public Camera cam;
    public Entry[] entries;
    public float window = 3.5f;
    [Tooltip("Each entry is measured this many times; later passes show the cost without one-time loading.")]
    public int passes = 2;

    ProfilerRecorder m_MainThread, m_Batches, m_SetPass, m_Triangles, m_GcAlloc, m_DrawCalls;

    void OnEnable()
    {
        m_MainThread = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);
        m_Batches = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Batches Count");
        m_SetPass = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        m_Triangles = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        m_DrawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        m_GcAlloc = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
    }

    void OnDisable()
    {
        m_MainThread.Dispose(); m_Batches.Dispose(); m_SetPass.Dispose();
        m_Triangles.Dispose(); m_DrawCalls.Dispose(); m_GcAlloc.Dispose();
    }

    IEnumerator Start()
    {
        var sb = new StringBuilder("label\tspawnMs\tmainMsAvg\tmainMsMax\tbatchesAvg\tbatchesMax\tsetPassMax\ttrisMax\tparticlesMax\tgcKBMax\tdrawCallsMax\n");
        yield return new WaitForSeconds(2f);
        yield return Measure("baseline", null, default, sb);
        for (int pass = 1; pass <= passes; pass++)
        {
            foreach (var e in entries)
            {
                yield return Measure($"{e.label} #{pass}", e.prefab, e, sb);
                yield return new WaitForSeconds(0.5f);
            }
        }
        var path = Path.Combine(Application.dataPath, "../Temp/vfx_probe.tsv");
        File.WriteAllText(path, sb.ToString());
        Debug.Log("[VfxCostProbe] done\n" + sb);
    }

    IEnumerator Measure(string label, BaseVfx prefab, Entry e, StringBuilder sb)
    {
        double spawnMs = 0;
        BaseVfx vfx = null;
        if (prefab != null)
        {
            var src = cam.transform.position + cam.transform.forward * 1.0f + Vector3.down * 0.3f;
            var tgt = src + cam.transform.forward * e.targetDistance;
            var sw = Stopwatch.StartNew();
            vfx = Instantiate(prefab);
            vfx.Play(new VfxData(src, tgt, e.duration, e.radius));
            sw.Stop();
            spawnMs = sw.Elapsed.TotalMilliseconds;
        }

        var main = new List<double>(); var batches = new List<long>(); var setPass = new List<long>();
        var tris = new List<long>(); var particles = new List<int>(); var gc = new List<long>(); var draws = new List<long>();
        float end = Time.realtimeSinceStartup + window;
        while (Time.realtimeSinceStartup < end)
        {
            yield return null;
            main.Add(m_MainThread.LastValue / 1e6);
            batches.Add(m_Batches.LastValue);
            setPass.Add(m_SetPass.LastValue);
            tris.Add(m_Triangles.LastValue);
            draws.Add(m_DrawCalls.LastValue);
            gc.Add(m_GcAlloc.LastValue);
            particles.Add(vfx == null ? 0 : vfx.GetComponentsInChildren<ParticleSystem>(true).Sum(p => p.particleCount));
        }
        if (vfx != null)
            Destroy(vfx.gameObject);

        sb.Append($"{label}\t{spawnMs:F2}\t{main.Average():F2}\t{main.Max():F2}\t{batches.Average():F0}\t{batches.Max()}\t{setPass.Max()}\t{tris.Max()}\t{particles.Max()}\t{gc.Max() / 1024.0:F1}\t{draws.Max()}\n");
    }
}
