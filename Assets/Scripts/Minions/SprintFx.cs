using UnityEngine;

/// <summary>
/// 飞毛腿穿着鞋快跑时的速度感：脚后扬起的小灰尘团，和身体两侧拖在后面的短白线。
/// 都用不透明的材质（透视 MR 里半透明粒子的透明通道会在画面上打洞）。
/// 由 <see cref="Thief"/> 控制开关：有鞋、而且正在地上跑的时候才开。
/// </summary>
public class SprintFx : MonoBehaviour
{
    ParticleSystem _dust;
    TrailRenderer[] _lines;
    bool _on;
    static Material s_White, s_Dust;

    public static SprintFx Create(Transform minion)
    {
        var go = new GameObject("SprintFx");
        go.transform.SetParent(minion, false);
        var fx = go.AddComponent<SprintFx>();
        fx.Build();
        return fx;
    }

    static Material Unlit(Color c)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        var m = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
        m.SetColor("_BaseColor", c);
        m.color = c;
        return m;
    }

    void Build()
    {
        if (s_White == null) s_White = Unlit(Color.white);
        if (s_Dust == null) s_Dust = Unlit(new Color(0.86f, 0.84f, 0.8f));

        // 灰尘：小球，从脚后冒出来、往上飘一点、越来越小
        var dustGo = new GameObject("Dust");
        dustGo.transform.SetParent(transform, false);
        dustGo.transform.localPosition = new Vector3(0f, 0.15f, -0.25f);
        _dust = dustGo.AddComponent<ParticleSystem>();
        var main = _dust.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Hierarchy;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.18f, 0.32f);   // 小人自己的单位，跟着整体缩放
        main.gravityModifier = -0.15f;
        main.maxParticles = 24;
        var emission = _dust.emission;
        emission.rateOverTime = 0f;
        emission.rateOverDistance = 14f;
        var shape = _dust.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 28f;
        shape.radius = 0.08f;
        shape.rotation = new Vector3(-70f, 0f, 0f);   // 朝后上方喷
        var size = _dust.sizeOverLifetime;
        size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));
        var renderer = dustGo.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Mesh;
        renderer.mesh = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        renderer.sharedMaterial = s_Dust;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // 刚加上的粒子系统在运行时会自己开始播放，这里先停掉，等 Set(true) 再开
        _dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        // 速度线：身体两侧各一条，另外头顶后面一条
        Vector3[] at = { new Vector3(-0.55f, 1.5f, -0.1f), new Vector3(0.55f, 1.2f, -0.1f), new Vector3(0f, 2.1f, -0.2f) };
        _lines = new TrailRenderer[at.Length];
        for (int i = 0; i < at.Length; i++)
        {
            var t = new GameObject("Line" + i).AddComponent<TrailRenderer>();
            t.transform.SetParent(transform, false);
            t.transform.localPosition = at[i];
            t.time = 0.12f;
            t.minVertexDistance = 0.01f;
            t.startWidth = 0.008f;
            t.endWidth = 0f;
            t.numCapVertices = 0;
            t.sharedMaterial = s_White;
            t.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.emitting = false;
            _lines[i] = t;
        }
    }

    SfxLoop _sfx;

    public void Set(bool on)
    {
        if (_on == on)
            return;
        _on = on;
        // 冲刺的脚步声：跟着小人，小人被回收（物体隐藏）时自己停
        if (on) _sfx = Sfx.Loop("sprint_loop", transform);
        else _sfx?.Stop();
        if (on) _dust.Play();
        else _dust.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        foreach (var l in _lines)
        {
            if (on) l.Clear();
            l.emitting = on;
        }
    }

    void OnDisable()
    {
        _on = false;
        if (_dust != null) _dust.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (_lines != null)
            foreach (var l in _lines)
            {
                l.emitting = false;
                l.Clear();
            }
    }
}
