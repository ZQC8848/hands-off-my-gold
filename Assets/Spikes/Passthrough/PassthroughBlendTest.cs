using System.Collections.Generic;
using ByteDance.PICO.XR;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

// Spike: compare how transparent effects composite over PICO video see-through.
// Left controller X: toggle the compositor's premultiplied alpha.
// Left controller Y: toggle the additive effect's alpha blend between URP's default (One, One)
// and the fix applied by PassthroughBlendFixer (Zero, One).
public class PassthroughBlendTest : MonoBehaviour
{
    public Camera xrCamera;
    public TextMeshPro hud;
    [Tooltip("Alpha-blended effect (SrcAlpha, OneMinusSrcAlpha)")]
    public GameObject alphaBlendedEffect;
    [Tooltip("Additive effect (SrcAlpha, One)")]
    public GameObject additiveEffect;
    public float respawnInterval = 3f;

    bool m_Premultiplied = true;
    bool m_AdditiveAlphaFixed = true;
    bool m_PrevX, m_PrevY;
    readonly List<GameObject> m_Spawned = new();
    float m_NextSpawn;

    void Start()
    {
        xrCamera.clearFlags = CameraClearFlags.SolidColor;
        xrCamera.backgroundColor = new Color(0, 0, 0, 0);
        xrCamera.allowHDR = false;
        xrCamera.GetUniversalAdditionalCameraData().renderPostProcessing = false;
        PXR_Manager.EnableVideoSeeThrough = true;
        ApplyPremultiplied();
    }

    void Update()
    {
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        left.TryGetFeatureValue(CommonUsages.primaryButton, out bool x);
        left.TryGetFeatureValue(CommonUsages.secondaryButton, out bool y);
        if (x && !m_PrevX)
        {
            m_Premultiplied = !m_Premultiplied;
            ApplyPremultiplied();
        }
        if (y && !m_PrevY)
        {
            m_AdditiveAlphaFixed = !m_AdditiveAlphaFixed;
            foreach (var go in m_Spawned)
                if (go != null && go.name.StartsWith("Additive"))
                    ApplyAdditiveAlpha(go);
            Debug.Log($"[BlendTest] additive alpha blend fixed={m_AdditiveAlphaFixed}");
        }
        m_PrevX = x;
        m_PrevY = y;

        if (Time.time >= m_NextSpawn)
        {
            m_NextSpawn = Time.time + respawnInterval;
            Respawn();
        }
        if (hud != null)
            hud.text = $"<b>Passthrough blend test</b>\n[X] premultiplied alpha: <b>{(m_Premultiplied ? "ON" : "OFF")}</b>\n" +
                       $"[Y] additive alpha blend: <b>{(m_AdditiveAlphaFixed ? "Zero, One (fixed)" : "One, One (URP default)")}</b>\n" +
                       "<size=70%>left: alpha-blended aura   right: additive fireball</size>";
    }

    void ApplyPremultiplied()
    {
        PXR_Plugin.Render.UPxr_EnablePremultipliedAlpha(m_Premultiplied);
        Debug.Log($"[BlendTest] premultiplied alpha={m_Premultiplied}");
    }

    void Respawn()
    {
        foreach (var go in m_Spawned)
            if (go != null) Destroy(go);
        m_Spawned.Clear();

        var cam = xrCamera.transform;
        var forward = Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized;
        if (forward == Vector3.zero) forward = Vector3.forward;
        var right = Vector3.Cross(Vector3.up, forward);
        var basePos = cam.position + forward * 1.2f + Vector3.down * 0.25f;

        if (alphaBlendedEffect != null)
            m_Spawned.Add(Spawn(alphaBlendedEffect, "AlphaBlended", basePos - right * 0.45f));
        if (additiveEffect != null)
        {
            var go = Spawn(additiveEffect, "Additive", basePos + right * 0.45f);
            ApplyAdditiveAlpha(go);
            m_Spawned.Add(go);
        }
    }

    static GameObject Spawn(GameObject prefab, string label, Vector3 pos)
    {
        var go = Instantiate(prefab, pos, Quaternion.identity);
        go.name = $"{label}_{prefab.name}";
        return go;
    }

    void ApplyAdditiveAlpha(GameObject go)
    {
        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
        {
            foreach (var m in r.materials)
            {
                if (!m.HasProperty("_DstBlend") || m.GetFloat("_DstBlend") != (float)BlendMode.One || !m.HasProperty("_SrcBlendAlpha"))
                    continue;
                m.SetFloat("_SrcBlendAlpha", (float)(m_AdditiveAlphaFixed ? BlendMode.Zero : BlendMode.One));
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.One);
            }
        }
    }
}
