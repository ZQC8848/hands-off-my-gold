using System.Collections;
using System.Collections.Generic;
using UnityEngine;
namespace PixPlays.ElementalVFX
{
    public class BeamVfx : BaseVfx
    {
        [SerializeField] private ParticleSystem _BeamBodyEffect;
        [SerializeField] private ParticleSystem _CastEffect;
        [SerializeField] private ParticleSystem _HitEffect;
        [SerializeField] private ParticleSystem _BodyTip;

        [SerializeField] private float _ScaleSpeed;
        private float _Length;
        private Vector3 _startScale;
        private bool _started;

        public override void Play(VfxData _data)
        {
            base.Play(_data);
            _Length = (_data.Target - _data.Source).magnitude;
            StartCoroutine(Coroutine_Play());
        }

        public override void Stop()
        {
            base.Stop();
            _BeamBodyEffect.Stop();
            _CastEffect.Stop();
            _HitEffect.Stop();
            _BodyTip.Stop();
            // 停止发射后，已经发出去的粒子还要过一会儿才消失。这段时间继续跟着起点终点走，
            // 不然光束的尾巴会停在原地，和还在动的法杖脱开（base.Stop 把跟随的协程停掉了）。
            if (_started && isActiveAndEnabled)
                StartCoroutine(Coroutine_Follow());
        }

        IEnumerator Coroutine_Follow()
        {
            while (true)
            {
                Vector3 direction = _data.Target - _data.Source;
                if (direction.sqrMagnitude > 1e-8f)
                {
                    float length = direction.magnitude;
                    _CastEffect.transform.position = _data.Source;
                    _CastEffect.transform.forward = direction;
                    _BeamBodyEffect.transform.localScale = new Vector3(_startScale.x, _startScale.y, length);
                    _BeamBodyEffect.transform.position = _data.Source;
                    _BeamBodyEffect.transform.forward = direction;
                    _BodyTip.transform.position = _data.Source + direction.normalized * length;
                    _BodyTip.transform.forward = direction;
                    _HitEffect.transform.position = _data.Target;
                    _HitEffect.transform.forward = -direction;
                }
                yield return null;
            }
        }

        IEnumerator Coroutine_Play()
        {
            _HitEffect.gameObject.SetActive(false);
            _CastEffect.gameObject.SetActive(true);
            _BeamBodyEffect.gameObject.SetActive(true);
            _BodyTip.gameObject.SetActive(true);

            float length = (_data.Target - _data.Source).magnitude;
            Vector3 direction = (_data.Target - _data.Source);

            float lerp = 0;
            _CastEffect.transform.position = _data.Source;
            _CastEffect.transform.forward = direction;
            _CastEffect.Play();

            _BeamBodyEffect.transform.position = _data.Source;
            _BeamBodyEffect.transform.forward = direction;
            _BeamBodyEffect.Play();

            _BodyTip.Play();
            Vector3 startScale = _BeamBodyEffect.transform.localScale;
            startScale.z = 0;
            _startScale = startScale;
            _started = true;
            while (lerp < 1)
            {
                length = (_data.Target - _data.Source).magnitude;
                direction = (_data.Target - _data.Source);
                _CastEffect.transform.position = _data.Source;
                _CastEffect.transform.forward = direction;
                _BeamBodyEffect.transform.localScale = Vector3.Lerp(startScale, new Vector3(startScale.x, startScale.y, length), lerp);
                _BeamBodyEffect.transform.position = _data.Source;
                _BeamBodyEffect.transform.forward = direction;
                _BodyTip.transform.position = _data.Source + direction.normalized * _BeamBodyEffect.transform.localScale.z;
                _BodyTip.transform.forward = direction;
                lerp += (Time.deltaTime*_ScaleSpeed)/_Length;
                yield return null;
            }
            _BodyTip.transform.position = _data.Source + direction.normalized * _BeamBodyEffect.transform.localScale.z;
            _HitEffect.gameObject.SetActive(true);
            _HitEffect.transform.position = _data.Target;
            _HitEffect.transform.forward = -direction;
            _HitEffect.Play();

            while (true)
            {
                length = (_data.Target - _data.Source).magnitude;
                direction = (_data.Target - _data.Source);
                _BodyTip.transform.position = _data.Source + direction.normalized * _BeamBodyEffect.transform.localScale.z;
                _CastEffect.transform.position = _data.Source;
                _CastEffect.transform.forward = direction;
                _BeamBodyEffect.transform.localScale = new Vector3(startScale.x, startScale.y, length);
                _BeamBodyEffect.transform.position = _data.Source;
                _BeamBodyEffect.transform.forward = direction;
                _HitEffect.transform.position = _data.Target;
                _HitEffect.transform.forward = -direction;
                yield return null;
            }
        }
    }
}
