using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 按车身实际走过的距离转动车轮：每帧取车身位移在自身前进方向（局部 +Z）上的分量，
/// 车轮转角 = 距离 / 半径，所以不管车是被 <see cref="TrackRunner"/>、以后的样条轨道还是物理推着走，轮子都不会打滑。
/// 倒车时距离为负，轮子反转。
///
/// 轮对（Wheelsets）绕自身局部 X 轴转；连杆（Rods）不转，只跟着曲柄销画圆平移，所以一直保持水平。
/// 这两组数据由火车头、车厢的生成器在重建时填好，不用手动配。
/// </summary>
public class WheelSpin : MonoBehaviour
{
    [Serializable]
    public struct Wheelset
    {
        public Transform axle;
        public float radius;
    }

    [Serializable]
    public struct Rod
    {
        public Transform rod;
        [Tooltip("连杆在曲柄转角为 0、曲柄朝 +Z 之前的中心位置（父物体局部坐标），也就是两根轴中点的连线。")]
        public Vector3 center;
        public float crank;
        [Tooltip("这一侧曲柄的相位（度）。两侧差 90° 是真实蒸汽机车的做法。")]
        public float phaseDeg;
        [Tooltip("带动这根连杆的轮对在 Wheelsets 里的序号。")]
        public int wheelset;
    }

    public List<Wheelset> wheelsets = new();
    public List<Rod> rods = new();
    [Tooltip("一帧位移超过这个值（米）就当作瞬移（比如循环回到起点），不转轮子。")]
    public float teleportThreshold = 0.5f;

    float[] _angles = Array.Empty<float>();
    Vector3 _lastPosition;
    bool _hasLast;

    /// <summary>累计行驶距离（米，局部尺度），倒车为负。</summary>
    public float Distance { get; private set; }

    void OnEnable() => _hasLast = false;

    void LateUpdate() => Track();

    /// <summary>读一次车身位移并转动轮子。正常每帧在 LateUpdate 里自动调用；编辑器里手动挪车预览时也可以调。</summary>
    public void Track()
    {
        Vector3 p = transform.position;
        if (_hasLast)
        {
            Vector3 delta = p - _lastPosition;
            if (delta.magnitude < teleportThreshold)
                Advance(transform.InverseTransformVector(delta).z);
        }
        _lastPosition = p;
        _hasLast = true;
    }

    float _chuff, _clack;

    /// <summary>手动推进一段距离（局部单位）。编辑器里预览、测试时用。</summary>
    public void Advance(float distance)
    {
        if (_angles.Length != wheelsets.Count)
            _angles = new float[wheelsets.Count];
        Distance += distance;
        // 音效（方向 B，用户 2026-11-24）：不用循环声，按车轮转动出声。带连杆的是车头：每半圈一口蒸汽；每节车每转一圈一声"咔嗒"。
        if (Application.isPlaying && wheelsets.Count > 0 && wheelsets[0].radius > 0f)
        {
            float turn = Mathf.Abs(distance) / wheelsets[0].radius;
            _chuff += turn;
            _clack += turn;
            if (rods.Count > 0 && _chuff >= Mathf.PI)
            {
                _chuff = Mathf.Repeat(_chuff, Mathf.PI);
                Sfx.Play("train_chuff", transform.position);
            }
            if (_clack >= Mathf.PI * 2f)
            {
                _clack = Mathf.Repeat(_clack, Mathf.PI * 2f);
                Sfx.Play("train_wheel_clack", transform.position);
            }
        }
        for (int i = 0; i < wheelsets.Count; i++)
        {
            var w = wheelsets[i];
            if (w.axle == null || w.radius <= 0f)
                continue;
            // Unity 里绕 +X 转正角度会把顶部转向 +Z：车往前开时轮子顶部往前、接地点往后，正好是滚动方向。
            _angles[i] = Mathf.Repeat(_angles[i] + distance / w.radius * Mathf.Rad2Deg, 360f);
            w.axle.localRotation = Quaternion.Euler(_angles[i], 0f, 0f);
        }
        ApplyRods();
    }

    /// <summary>把轮对和连杆放回某个转角（生成器重建之后调用，保证连杆和曲柄销对得上）。</summary>
    public void ApplyRods()
    {
        foreach (var r in rods)
        {
            if (r.rod == null)
                continue;
            float a = r.wheelset < _angles.Length ? _angles[r.wheelset] : 0f;
            r.rod.localPosition = r.center + Quaternion.Euler(a + r.phaseDeg, 0f, 0f) * Vector3.forward * r.crank;
        }
    }
}
