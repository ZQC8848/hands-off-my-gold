using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Fusion.XR.Shared.Locomotion;
using PixPlays.ElementalVFX;
using UnityEngine;

/// <summary>
/// Plays every spell VFX once, hidden behind the camera fader, so the first real cast does not stall.
///
/// On PICO Swan the first cast of each spell spent 20–50 ms compiling Vulkan pipelines
/// (CreateGraphicsPipelineImpl) and loading the prefab (first Instantiate). A pipeline is compiled
/// for the render target it is drawn into, so the copies are drawn by the XR camera itself, in front
/// of the eyes, for a short moment while the fader covers the view.
///
/// The prefabs are collected from the BaseVfx fields of the spell effect components under this rig
/// (BlastVfxEffect, BeamVfxEffect, ...), so new effects are picked up without editing a list.
/// Runs once per app session: compiled pipelines and loaded assets stay for the process lifetime.
/// </summary>
public class SpellVfxWarmup : MonoBehaviour
{
    [Tooltip("How long the copies play. Long enough for beams to reach their hit phase.")]
    public float playSeconds = 0.6f;
    [Tooltip("Distance in front of the camera the copies are placed at.")]
    public float distance = 1.5f;
    public float fadeInSeconds = 0.3f;

    static bool s_Done;

    IEnumerator Start()
    {
        if (s_Done)
            yield break;
        s_Done = true;

        var prefabs = CollectPrefabs();
        if (prefabs.Count == 0)
            yield break;

        // Wait for the rig and camera to be ready.
        yield return null;
        var cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        if (cam == null)
            yield break;

        var fader = FindFirstObjectByType<Fader>();
        if (fader != null)
            fader.SetFade(1f);

        // Instantiate under an inactive holder so playOnAwake audio can be silenced before anything starts.
        var holder = new GameObject("[SpellVfxWarmup]");
        holder.SetActive(false);
        var t0 = Time.realtimeSinceStartup;
        var src = cam.transform.position + cam.transform.forward * distance;
        var tgt = src + cam.transform.forward * 0.5f;
        var copies = new List<BaseVfx>(prefabs.Count);
        foreach (var prefab in prefabs)
        {
            var vfx = Instantiate(prefab, src, Quaternion.identity, holder.transform);
            foreach (var a in vfx.GetComponentsInChildren<AudioSource>(true))
            {
                a.playOnAwake = false;
                a.mute = true;
            }
            PassthroughAdditiveAlphaFix.PatchHierarchy(vfx.gameObject);
            copies.Add(vfx);
        }
        holder.SetActive(true);
        foreach (var vfx in copies)
            vfx.Play(new VfxData(src, tgt, playSeconds, 0.5f));

        yield return new WaitForSecondsRealtime(playSeconds);
        Destroy(holder);
        Debug.Log($"[SpellVfxWarmup] warmed {copies.Count} effects in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");

        if (fader != null)
            yield return fader.Fade(fadeInSeconds, 1f, 0f);
    }

    List<BaseVfx> CollectPrefabs()
    {
        var result = new List<BaseVfx>();
        var seen = new HashSet<BaseVfx>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var effect in GetComponentsInChildren<ISpellEffect>(true))
        {
            // Skip effects of spells that cannot be cast in the current mode (Shield in MR).
            var spell = ((Component)effect).GetComponent<SpellBehaviour>();
            if (spell != null && PassthroughCamera.IsActive && !spell.AvailableInMR)
                continue;
            foreach (var field in effect.GetType().GetFields(flags))
            {
                if (field.FieldType != typeof(BaseVfx) && !field.FieldType.IsSubclassOf(typeof(BaseVfx)))
                    continue;
                // Only serialized prefab references, not runtime instance fields such as _activeVfx.
                if (!field.IsPublic && field.GetCustomAttribute<SerializeField>() == null)
                    continue;
                if (field.GetValue(effect) is BaseVfx prefab && prefab != null && seen.Add(prefab))
                    result.Add(prefab);
            }
        }
        return result;
    }
}
