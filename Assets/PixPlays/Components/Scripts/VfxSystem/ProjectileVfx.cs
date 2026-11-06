using System.Collections;
using System.Collections.Generic;
using UnityEngine;
namespace PixPlays.ElementalVFX
{
    public class ProjectileVfx : BaseVfx
    {
        [SerializeField] ParticleSystem _CastEffect;
        [SerializeField] ParticleSystem _HitEffect;
        [SerializeField] ParticleSystem _ProjectileEffect;

        /// <summary>供 SpellTrigger 跟随的粒子 Transform</summary>
        public Transform ProjectileEffectTransform => _ProjectileEffect != null ? _ProjectileEffect.transform : null;
        [SerializeField] float _FlySpeed=1;
        [SerializeField] AnimationCurve _FlyCurve;
        [SerializeField] Vector2 _FlyCurveDirection;
        [SerializeField] bool _RandomizeFlyCurveDirection;
        [SerializeField] float _FlyCurveStrength;
        [SerializeField] float _ProjectileFlyDelay;
        [SerializeField] float _ProjectileDeactivateDelay;

        /// <summary>CallMeMerlin：弹体出发前的等待时间（秒）。伤害触发体用它和视觉对齐。</summary>
        public float FlyDelay => _ProjectileFlyDelay;

        // CallMeMerlin 修改：
        // - 飞行时间取 VfxData.Duration（ProjectileBehaviour 按 距离 / 速度 算出，弹体匀速飞行）；
        //   Duration 为 0 时才退回原来的固定时长 _FlySpeed（原版不管多远都用这个时长，越远飞得越快）。
        // - 不再由 BaseVfx 在 Duration 到时调用 Stop：近处目标的 Duration 比出发等待 + 飞行还短，Stop 会把飞行协程
        //   中途停掉，弹体停在半空/墙上直到物体销毁，击中特效也不播。改由协程在击中特效播完后自己 Stop。
        // - 击中时弹体粒子立即清掉（它是本地空间、寿命 5 秒的粒子，只停发射的话球会留在墙上）。
        public override void Play(VfxData data)
        {
            base.Play(data);
            CancelInvoke(nameof(Stop));
            StartCoroutine(Coroutine_Projectile());
        }

        IEnumerator Coroutine_Projectile()
        {
            _CastEffect.gameObject.SetActive(true);
            _CastEffect.transform.position = _data.Source;
            _CastEffect.transform.forward = (_data.Target - _data.Source);
            _CastEffect.Play();

            yield return new WaitForSeconds(_ProjectileFlyDelay);
            _ProjectileEffect.gameObject.SetActive(true);
            _ProjectileEffect.transform.position = _CastEffect.transform.position;
            _ProjectileEffect.Play();

            _FlyCurveDirection = _FlyCurveDirection.normalized;
            if (_RandomizeFlyCurveDirection)
            {
                _FlyCurveDirection = new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)).normalized;
            }

            float flyTime = Mathf.Max(0.01f, _data.Duration > 0f ? _data.Duration : _FlySpeed);
            float lerp = 0;
            Vector3 startPos = _ProjectileEffect.transform.position;
            while (lerp < 1)
            {
                Vector3 pos = Vector3.Lerp(startPos, _data.Target, lerp);
                pos += (Vector3)_FlyCurveDirection * _FlyCurve.Evaluate(lerp) * _FlyCurveStrength;
                if (lerp > 0)
                {
                    _ProjectileEffect.transform.forward = (pos - _ProjectileEffect.transform.position);
                }
                _ProjectileEffect.transform.position = pos;
                lerp += Time.deltaTime / flyTime;
                yield return null;
            }
            _HitEffect.transform.forward = (_ProjectileEffect.transform.position - _data.Target);

            _ProjectileEffect.transform.position = _data.Target;
            _ProjectileEffect.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            _ProjectileEffect.gameObject.SetActive(false);

            _HitEffect.transform.position = _data.Target;
            _HitEffect.gameObject.SetActive(true);
            _HitEffect.Play();

            // 击中特效发射完再收尾（Stop 之后还有 _DestoyDelay 让剩下的粒子消散）。
            yield return new WaitForSeconds(_HitEffect.main.duration);
            Stop();
        }

        public override void Stop()
        {
            base.Stop();
            if (gameObject != null)
            {
                _HitEffect.Stop();
                _ProjectileEffect.Stop();
                _CastEffect.Stop();
            }
        }
    }
}
