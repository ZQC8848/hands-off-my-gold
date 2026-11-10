using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// 读一只手柄：位置、朝向、速度（都换算到世界坐标），扳机、握键、主按键，以及震动。
/// 用 Unity 通用的 XR 输入接口（InputDevices），不依赖具体的 SDK。
/// 编辑器里没有手柄时，测试脚本可以用 <see cref="Override"/> 喂假数据。
/// </summary>
public class ControllerHand
{
    public struct State
    {
        public bool tracked;
        public Vector3 position, velocity;
        public Quaternion rotation;
        public float trigger, grip;
        public bool primaryButton, secondaryButton;
    }

    public readonly bool left;
    /// <summary>测试用：不为 null 时用它代替真实手柄的数据。</summary>
    public State? Override;

    InputDevice _device;
    Transform _space;
    static readonly List<InputDevice> s_Devices = new();

    public ControllerHand(bool left) => this.left = left;

    public State Read()
    {
        if (Override.HasValue)
            return Override.Value;
        var s = new State { rotation = Quaternion.identity };
        if (!_device.isValid)
        {
            var want = InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.HeldInHand |
                       (left ? InputDeviceCharacteristics.Left : InputDeviceCharacteristics.Right);
            InputDevices.GetDevicesWithCharacteristics(want, s_Devices);
            if (s_Devices.Count == 0)
                return s;
            _device = s_Devices[0];
        }
        if (_space == null)
        {
            // 手柄的位姿在 XR Origin 的"相机地面偏移"空间里
            var origin = Object.FindFirstObjectByType<XROrigin>();
            if (origin == null)
                return s;
            _space = origin.CameraFloorOffsetObject != null ? origin.CameraFloorOffsetObject.transform : origin.transform;
        }
        if (!_device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 p) ||
            !_device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion r))
            return s;
        _device.TryGetFeatureValue(CommonUsages.isTracked, out s.tracked);
        s.position = _space.TransformPoint(p);
        s.rotation = _space.rotation * r;
        if (_device.TryGetFeatureValue(CommonUsages.deviceVelocity, out Vector3 v))
            s.velocity = _space.TransformDirection(v);
        _device.TryGetFeatureValue(CommonUsages.trigger, out s.trigger);
        _device.TryGetFeatureValue(CommonUsages.grip, out s.grip);
        _device.TryGetFeatureValue(CommonUsages.primaryButton, out s.primaryButton);
        _device.TryGetFeatureValue(CommonUsages.secondaryButton, out s.secondaryButton);
        return s;
    }

    /// <summary>震一下：amplitude 0–1，duration 秒。</summary>
    public void Haptic(float amplitude, float duration)
    {
        if (_device.isValid)
            _device.SendHapticImpulse(0, Mathf.Clamp01(amplitude), duration);
    }
}
