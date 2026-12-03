using UnityEngine;

/// <summary>
/// 炸药爆炸的特效：一团往外鼓、马上缩回去的火球，一圈飞出去的火星，几团往上飘的黑烟。
/// 全部用不透明材质的小球（透视 MR 里半透明粒子的透明通道会在画面上打洞），用完自己销毁。
/// </summary>
public class BombFx : MonoBehaviour
{
    static Material s_Core, s_Fire, s_Smoke;
    Transform _ball;
    float _t, _size;

    static Material Unlit(Color c)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit");
        var m = new Material(shader != null ? shader : Shader.Find("Sprites/Default")) { hideFlags = HideFlags.DontSave };
        m.SetColor("_BaseColor", c);
        m.color = c;
        return m;
    }

    /// <param name="size">火球最大直径（米）。</param>
    public static void Spawn(Vector3 position, float size)
    {
        Sfx.Play("explosion", position);
        if (s_Core == null) s_Core = Unlit(new Color(1f, 0.95f, 0.6f));
        if (s_Fire == null) s_Fire = Unlit(new Color(1f, 0.5f, 0.1f));
        if (s_Smoke == null) s_Smoke = Unlit(new Color(0.3f, 0.29f, 0.3f));
        var go = new GameObject("BombFx");
        go.transform.position = position;
        var fx = go.AddComponent<BombFx>();
        fx._size = size;
        var sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");

        // 火球：中间一个亮黄的球，外面一圈橙色的尖刺（卡通爆炸的样子），整体随机转一个角度
        var ball = new GameObject("Ball");
        ball.transform.SetParent(go.transform, false);
        ball.transform.localRotation = Random.rotation;
        ball.transform.localScale = Vector3.zero;
        Part(ball.transform, "Core", sphere, s_Core, 0.31f);   // 内置的 Sphere.fbx 半径是 1
        Part(ball.transform, "Spikes", Spikes(), s_Fire, 1f);
        fx._ball = ball.transform;

        Burst(go.transform, "Sparks", s_Fire, sphere, 16, size * 0.16f, size * 0.3f, size * 3.5f, size * 7f, 0.25f, 0.45f, 1.2f);
        Burst(go.transform, "Smoke", s_Smoke, sphere, 6, size * 0.3f, size * 0.5f, size * 1.2f, size * 2.6f, 0.45f, 0.8f, -0.3f);
        Destroy(go, 1.2f);
    }

    /// <summary>一小团往四周散开的东西（鹅被打下来时的羽毛），没有火球。</summary>
    public static void Puff(Vector3 position, float size, Color color)
    {
        if (s_PuffMat == null)
            s_PuffMat = Unlit(Color.white);
        s_PuffMat.SetColor("_BaseColor", color);
        s_PuffMat.color = color;
        var go = new GameObject("PuffFx");
        go.transform.position = position;
        Burst(go.transform, "Puff", s_PuffMat, Resources.GetBuiltinResource<Mesh>("Sphere.fbx"), 12, size * 0.25f, size * 0.5f, size * 2.5f, size * 5f, 0.3f, 0.6f, 0.5f);
        Destroy(go, 1f);
    }

    static Material s_PuffMat, s_VanishMat;

    /// <summary>一团慢慢散开、往上飘的浅色烟（火车到终点时敌人原地消失留下的，用户 2026-11-23）。</summary>
    public static void Smoke(Vector3 position, float size)
    {
        if (s_VanishMat == null)
            s_VanishMat = Unlit(new Color(0.86f, 0.86f, 0.84f));
        var go = new GameObject("VanishSmokeFx");
        go.transform.position = position;
        Burst(go.transform, "Smoke", s_VanishMat, Resources.GetBuiltinResource<Mesh>("Sphere.fbx"), 10, size * 0.4f, size * 0.7f, size * 0.9f, size * 2.2f, 0.5f, 0.95f, -0.3f);
        Destroy(go, 1.4f);
    }

    static void Part(Transform parent, string name, Mesh mesh, Material mat, float scale)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * scale;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static Mesh s_Spikes;

    /// <summary>一圈尖刺：16 个四棱锥均匀朝外，尖端离中心 0.5 到 0.62（直径约 1）。</summary>
    static Mesh Spikes()
    {
        if (s_Spikes != null)
            return s_Spikes;
        const int count = 16;
        var verts = new System.Collections.Generic.List<Vector3>();
        var tris = new System.Collections.Generic.List<int>();
        for (int i = 0; i < count; i++)
        {
            // 斐波那契球面上均匀取方向
            float y = 1f - 2f * (i + 0.5f) / count, r = Mathf.Sqrt(1f - y * y), a = i * 2.399963f;
            var dir = new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r);
            Vector3 u = Vector3.Cross(dir, Mathf.Abs(dir.y) < 0.9f ? Vector3.up : Vector3.right).normalized, v = Vector3.Cross(dir, u);
            Vector3 tip = dir * (i % 2 == 0 ? 0.62f : 0.5f), c = dir * 0.18f;
            const float w = 0.17f;
            Vector3[] b = { c + u * w, c + v * w, c - u * w, c - v * w };
            for (int k = 0; k < 4; k++)
            {
                int n = verts.Count;
                verts.Add(b[k]); verts.Add(b[(k + 1) % 4]); verts.Add(tip);
                tris.Add(n); tris.Add(n + 1); tris.Add(n + 2);
            }
        }
        s_Spikes = new Mesh { name = "BombFx.Spikes", hideFlags = HideFlags.DontSave };
        s_Spikes.SetVertices(verts);
        s_Spikes.SetTriangles(tris, 0);
        s_Spikes.RecalculateNormals();
        s_Spikes.RecalculateBounds();
        return s_Spikes;
    }

    static void Burst(Transform parent, string name, Material mat, Mesh mesh, int count, float sizeMin, float sizeMax,
        float speedMin, float speedMax, float lifeMin, float lifeMax, float gravity)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.loop = false;
        main.playOnAwake = false;
        main.duration = 0.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
        main.startSize = new ParticleSystem.MinMaxCurve(sizeMin * 0.5f, sizeMax * 0.5f);   // 内置的 Sphere.fbx 半径是 1，直径要减半
        main.gravityModifier = gravity;
        main.startDelay = gravity < 0f ? 0.09f : 0f;   // 烟（往上飘的）晚一点出来，先让人看清火球
        main.maxParticles = count;
        var emission = ps.emission;
        emission.rateOverTime = 0f;
        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)count) });
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Hemisphere;
        shape.radius = sizeMax * 0.3f;
        shape.rotation = new Vector3(-90f, 0f, 0f);   // 往上半球喷
        var limit = ps.limitVelocityOverLifetime;
        limit.enabled = true;
        limit.dampen = 0.12f;
        limit.limit = speedMin * 0.3f;
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.6f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0f)));
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh;
        r.mesh = mesh;
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        ps.Play();
    }

    void Update()
    {
        // 火球：0.06 秒鼓到最大，停 0.06 秒，再用 0.2 秒缩没
        _t += Time.deltaTime;
        float s = _t < 0.06f ? _t / 0.06f : Mathf.Clamp01(1f - (_t - 0.12f) / 0.2f);
        _ball.localScale = Vector3.one * (_size * s);
    }
}
