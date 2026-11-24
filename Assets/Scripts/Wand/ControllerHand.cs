using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// 读一只手柄：位置、朝向、速度（都换算到世界坐标），扳机、握键、主按键，以及震动。
/// 用 Unity 通用的 XR 输入接口（InputDevices），不依赖具体的 SDK。
/// 每只手全局只有一个实例（<see cref="Get"/>），法杖、抓小人、捏金币共用；一帧内多次 Read 只读一次设备。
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
        /// <summary>菜单键（PICO 左手柄上的那个）。</summary>
        public bool menuButton;
        /// <summary>扳机 / 握键算不算按下（带滞后：按到 0.6 算按下，松到 0.35 算松开）。</summary>
        public bool triggerDown, gripDown;
    }

    const float PressOn = 0.6f, PressOff = 0.35f;

    public readonly bool left;
    /// <summary>测试用：不为 null 时用它代替真实手柄的数据。</summary>
    public State? Override;

    InputDevice _device;
    Transform _space;
    State _cached;
    int _cachedFrame = -1;
    bool _triggerDown, _gripDown;
    static readonly List<InputDevice> s_Devices = new();
    static ControllerHand s_Left, s_Right;

    ControllerHand(bool left) => this.left = left;

    public static ControllerHand Get(bool left) =>
        left ? (s_Left ??= new ControllerHand(true)) : (s_Right ??= new ControllerHand(false));

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        s_Left = s_Right = null;
        UiCapture = false;
    }

    /// <summary>
    /// 界面占着手柄（暂停菜单开着）：游戏读到的扳机、握键、按键停在占用那一刻的值，位置和朝向照常更新 ——
    /// 握着的法杖不会掉、也不会开火，还跟着手走。界面自己用 <see cref="ReadRaw"/> 读真实的按键。
    /// 放开占用时，如果扳机还按着（刚用它点了按钮），游戏要等它松开一次才重新读到真实的扳机。
    /// </summary>
    public static bool UiCapture;

    State _raw, _held;
    bool _rawTriggerDown, _rawGripDown, _capturing, _waitRelease;

    public State Read()
    {
        if (_cachedFrame == Time.frameCount)
            return _cached;
        var s = Override ?? ReadDevice();
        _rawTriggerDown = s.tracked && (_rawTriggerDown ? s.trigger > PressOff : s.trigger > PressOn);
        _rawGripDown = s.tracked && (_rawGripDown ? s.grip > PressOff : s.grip > PressOn);
        _raw = s;
        _raw.triggerDown = _rawTriggerDown;
        _raw.gripDown = _rawGripDown;

        if (UiCapture)
        {
            if (!_capturing)
            {
                _capturing = true;
                _held = _cached;   // 占用前最后一帧游戏读到的按键
            }
            s.trigger = _held.trigger;
            s.grip = _held.grip;
            s.primaryButton = _held.primaryButton;
            s.secondaryButton = _held.secondaryButton;
        }
        else
        {
            if (_capturing)
            {
                _capturing = false;
                _waitRelease = _raw.trigger > PressOff;
            }
            if (_waitRelease)
            {
                if (_raw.trigger <= PressOff)
                    _waitRelease = false;
                else
                    s.trigger = _held.trigger;
            }
        }
        _triggerDown = s.tracked && (_triggerDown ? s.trigger > PressOff : s.trigger > PressOn);
        _gripDown = s.tracked && (_gripDown ? s.grip > PressOff : s.grip > PressOn);
        s.triggerDown = _triggerDown;
        s.gripDown = _gripDown;
        _cached = s;
        _cachedFrame = Time.frameCount;
        return s;
    }

    /// <summary>真实的手柄状态，不受 <see cref="UiCapture"/> 影响（界面用）。</summary>
    public State ReadRaw()
    {
        Read();
        return _raw;
    }

    State ReadDevice()
    {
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
        if (!_device.TryGetFeatureValue(CommonUsages.isTracked, out s.tracked))
            s.tracked = true;   // 有位姿但设备不报 isTracked：当作在追踪
        s.position = _space.TransformPoint(p);
        s.rotation = _space.rotation * r;
        if (_device.TryGetFeatureValue(CommonUsages.deviceVelocity, out Vector3 v))
            s.velocity = _space.TransformDirection(v);
        _device.TryGetFeatureValue(CommonUsages.trigger, out s.trigger);
        if (!_device.TryGetFeatureValue(CommonUsages.grip, out s.grip) || s.grip <= 0f)
        {
            // 有的设备握键只报按钮不报模拟量
            if (_device.TryGetFeatureValue(CommonUsages.gripButton, out bool gb) && gb)
                s.grip = 1f;
        }
        _device.TryGetFeatureValue(CommonUsages.primaryButton, out s.primaryButton);
        _device.TryGetFeatureValue(CommonUsages.secondaryButton, out s.secondaryButton);
        _device.TryGetFeatureValue(CommonUsages.menuButton, out s.menuButton);
        return s;
    }

    /// <summary>震一下：amplitude 0–1，duration 秒。</summary>
    public void Haptic(float amplitude, float duration) => Haptic(amplitude, duration, HapticFrequency);

    /// <summary>震一下，指定频率（Hz，PICO 的接口收 50–500）：低的闷，高的脆。编辑器和别的设备上频率不起作用。</summary>
    public void Haptic(float amplitude, float duration, int frequency)
    {
        LastHaptic = Time.time;
        LastHapticFrequency = frequency;
#if UNITY_ANDROID && !UNITY_EDITOR
        // 真机上走 PICO SDK 自己的震动接口：Unity 通用的 SendHapticImpulse 在 Swan 上实测没有震动
        ByteDance.PICO.XR.PXR_Input.SendHapticImpulse(
            left ? ByteDance.PICO.XR.PXR_Input.VibrateType.LeftController : ByteDance.PICO.XR.PXR_Input.VibrateType.RightController,
            Mathf.Clamp01(amplitude), Mathf.Max(1, Mathf.RoundToInt(duration * 1000f)), Mathf.Clamp(frequency, 50, 500));
#else
        if (_device.isValid)
            _device.SendHapticImpulse(0, Mathf.Clamp01(amplitude), duration);
#endif
    }

    /// <summary>震动频率（Hz），PICO 的接口要这个参数。</summary>
    public const int HapticFrequency = 150;

    /// <summary>上一次震动的时间（测试用）。</summary>
    public float LastHaptic { get; private set; } = -1f;
    public int LastHapticFrequency { get; private set; }
}
