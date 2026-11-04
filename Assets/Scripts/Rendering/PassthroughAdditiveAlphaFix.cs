using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Keeps additive effects from darkening PICO passthrough.
///
/// The PICO compositor uses the app layer's alpha to hide the video see-through layer behind it.
/// URP's Additive surface blends alpha with (One, One), so wherever a glow is drawn the alpha goes up
/// and the real world behind it gets covered. This sets the alpha blend of additive particle, trail
/// and line materials to (Zero, One): color still adds, alpha is left unchanged.
///
/// It runs on the device only and patches materials in memory. Doing this on the material assets in
/// the editor does not stick, because URP recomputes the blend factors when it validates a material.
/// Shader Graphs without "Allow Material Override" bake their blend state and are not affected.
/// </summary>
public class PassthroughAdditiveAlphaFix : MonoBehaviour
{
    [Tooltip("Seconds between scans for newly spawned effects.")]
    public float scanInterval = 0.25f;

    static readonly int k_Surface = Shader.PropertyToID("_Surface");
    static readonly int k_DstBlend = Shader.PropertyToID("_DstBlend");
    static readonly int k_SrcBlendAlpha = Shader.PropertyToID("_SrcBlendAlpha");
    static readonly int k_DstBlendAlpha = Shader.PropertyToID("_DstBlendAlpha");

    readonly HashSet<int> m_Seen = new();
    float m_NextScan;

    void Update()
    {
        if (Application.isEditor || Time.unscaledTime < m_NextScan)
            return;
        m_NextScan = Time.unscaledTime + scanInterval;
        Scan(FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None));
        Scan(FindObjectsByType<TrailRenderer>(FindObjectsSortMode.None));
        Scan(FindObjectsByType<LineRenderer>(FindObjectsSortMode.None));
    }

    void Scan(Renderer[] renderers)
    {
        foreach (var r in renderers)
        {
            foreach (var m in r.sharedMaterials)
            {
                if (m == null || !m_Seen.Add(m.GetInstanceID()))
                    continue;
                Patch(m);
            }
        }
    }

    /// <summary>
    /// Applies the fix to every particle, trail and line material under <paramref name="root"/>.
    /// SpellVfxWarmup calls this before rendering its warm-up copies, so the pipeline state it
    /// compiles is the patched one the effects use at runtime. Does nothing in the editor.
    /// </summary>
    public static void PatchHierarchy(GameObject root)
    {
        if (Application.isEditor || root == null)
            return;
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            if (r is not (ParticleSystemRenderer or TrailRenderer or LineRenderer))
                continue;
            foreach (var m in r.sharedMaterials)
                if (m != null)
                    Patch(m);
        }
    }

    static void Patch(Material m)
    {
        if (m.HasProperty(k_Surface) && m.GetFloat(k_Surface) == 1f &&
            m.HasProperty(k_DstBlend) && m.GetFloat(k_DstBlend) == (float)BlendMode.One &&
            m.HasProperty(k_SrcBlendAlpha) && m.HasProperty(k_DstBlendAlpha))
        {
            m.SetFloat(k_SrcBlendAlpha, (float)BlendMode.Zero);
            m.SetFloat(k_DstBlendAlpha, (float)BlendMode.One);
        }
    }
}
