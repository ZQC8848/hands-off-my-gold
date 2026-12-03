using UnityEngine;

/// <summary>
/// 火车司机：不参与玩法，只对局面做出反应（表情、回头、庆祝），让火车看起来是活的。
///   平时            平静微笑，隔一阵回头看一眼金币
///   小偷跳上车      惊讶，回头看着，直到车上没有小偷
///   金币被偷走      难过几秒；车上只剩几枚时流泪
///   打倒车上的小偷  朝玩家眨眼
///   进站装金币      大笑，播 Win 动作
///   到终点          大笑，播 Win；金币被偷光（失败）流泪，播 Lose。重新开局时恢复
/// 挂在火车头 Driver 节点下的小人上，由 DriverHatBuilder.Dress 配好（Animator 用 Driver.controller，带 MinionFace）。
/// </summary>
public class TrainDriver : MonoBehaviour
{
    [Tooltip("回头时身体转多少度、转多快（度/秒）。")]
    public float lookBackAngle = 150f, turnSpeed = 420f;
    [Tooltip("车上的金币不多于这么多枚（而且已经被偷过）时流泪。")]
    public int lowCoins = 3;
    [Tooltip("平时隔多久回头看一眼金币（秒，随机范围），每次看多久（秒）。")]
    public Vector2 glanceInterval = new Vector2(22f, 38f);
    public float glanceSeconds = 0.7f;
    [Tooltip("回头一次之后，至少隔这么久才会再回头（秒）。小偷不断上车、金币不断被偷时不会一直扭着头（用户 2026-11-12：回头太勤、太久）。")]
    public float lookCooldown = 8f;
    [Tooltip("被偷之后难过多久、进站之后高兴多久（秒）。")]
    public float sadSeconds = 3f, happySeconds = 2.6f;

    MinionDirector _director;
    TrackStations _stations;
    Animator _anim;
    MinionFace _face;
    Quaternion _rest;
    float _yaw, _lookSign = 1f;
    float _look, _mood, _nextGlance, _cartRecent, _animBack, _search;
    MinionExpression _moodFace;
    int _stolen, _killed;
    bool _thiefOnCart, _ended;

    void Awake()
    {
        _anim = GetComponent<Animator>();
        _face = GetComponent<MinionFace>();
        _rest = transform.localRotation;
        _nextGlance = Random.Range(glanceInterval.x, glanceInterval.y);
    }

    void OnDestroy() => Unhook();

    void Hook()
    {
        _director = FindFirstObjectByType<MinionDirector>();
        var stations = FindFirstObjectByType<TrackStations>();
        if (stations != _stations)
        {
            Unhook();
            _stations = stations;
            if (_stations != null)
            {
                _stations.StationPoured += OnStationPoured;
                _stations.Finished += OnFinished;
                _stations.Failed += OnFailed;
                _stations.RunRestarted += OnRestarted;
            }
        }
    }

    void Unhook()
    {
        if (_stations == null)
            return;
        _stations.StationPoured -= OnStationPoured;
        _stations.Finished -= OnFinished;
        _stations.Failed -= OnFailed;
        _stations.RunRestarted -= OnRestarted;
        _stations = null;
    }

    void OnStationPoured()
    {
        if (_ended)
            return;
        SetMood(MinionExpression.Happy, happySeconds);
        Sfx.Play("driver_cheer", transform.position);
        PlayOnce("Win", happySeconds);
    }

    void OnFinished()
    {
        _ended = true;
        SetMood(MinionExpression.Happy, float.MaxValue);
        Sfx.Play("driver_cheer", transform.position);
        PlayOnce("Win", float.MaxValue);
    }

    void OnFailed()
    {
        _ended = true;
        SetMood(MinionExpression.Crying, float.MaxValue);
        PlayOnce("Lose", float.MaxValue);
    }

    void OnRestarted()
    {
        _ended = false;
        _mood = 0f;
        _look = 0f;
        _animBack = 0f;
        _stolen = _killed = 0;
        if (_anim != null)
            _anim.CrossFadeInFixedTime("Idle", 0.2f);
    }

    void SetMood(MinionExpression face, float seconds)
    {
        _moodFace = face;
        _mood = seconds;
    }

    void PlayOnce(string state, float seconds)
    {
        if (_anim == null)
            return;
        // 胜利动作有好几个（Win、Win2……），每次随机挑一个
        if (state == "Win")
            state = MinionAnims.Pick(_anim, MinionAnims.WinStates, null) ?? state;
        _anim.CrossFadeInFixedTime(state, 0.15f);
        _animBack = seconds;
    }

    float _lookReady;

    void Look(float seconds)
    {
        if (Time.time < _lookReady)
            return;
        _lookReady = Time.time + lookCooldown;
        _lookSign = Random.value < 0.5f ? -1f : 1f; // 这次从哪一边回头
        _look = seconds;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        _search -= dt;
        if ((_director == null || _stations == null) && _search <= 0f)
        {
            _search = 1f;
            Hook();
        }

        if (!_ended && _director != null)
        {
            // 车上有没有小偷
            bool onCart = false;
            foreach (var m in _director.Active)
                if (m is Thief t && !t.Dead && (t.Current == Thief.State.JumpOn || t.Current == Thief.State.OnCart))
                {
                    onCart = true;
                    break;
                }
            if (onCart)
            {
                // 小偷刚上车的那一下才回头（以前只要车上有小偷就一直扭着头）
                if (!_thiefOnCart)
                {
                    if (_face != null)
                        _face.Flash(MinionExpression.Surprised, 0.9f);
                    Sfx.Play("driver_gasp", transform.position);
                    Look(0.6f);
                }
                _cartRecent = 2f;
            }
            _thiefOnCart = onCart;
            _cartRecent -= dt;

            // 金币被偷走了
            if (_director.Stolen > _stolen)
            {
                SetMood(MinionExpression.Sad, sadSeconds);
                Sfx.Play("driver_sad", transform.position);
                Look(0.7f);
            }
            _stolen = _director.Stolen;
            // 车上（或者刚从车上下来）的小偷被打倒了
            if (_director.Killed > _killed && _cartRecent > 0f && _face != null)
            {
                _face.Flash(MinionExpression.Wink, 0.9f);
                Sfx.Play("driver_cheer", transform.position, 0.7f);
            }
            _killed = _director.Killed;

            // 平时隔一阵回头看一眼金币
            _nextGlance -= dt;
            if (_nextGlance <= 0f)
            {
                _nextGlance = Random.Range(glanceInterval.x, glanceInterval.y);
                if (_mood <= 0f)
                    Look(glanceSeconds);
            }
        }

        // 表情：临时的心情优先；否则金币快没了流泪，平时平静
        if (_mood > 0f && _mood < float.MaxValue)
            _mood -= dt;
        if (_face != null)
        {
            MinionExpression face = MinionExpression.Calm;
            if (_mood > 0f)
                face = _moodFace;
            else if (_director != null && _director.Coins != null && _director.Stolen > 0 && _director.Coins.Count > 0 && _director.Coins.Count <= lowCoins)
                face = MinionExpression.Crying;
            _face.SetBase(face);
        }

        // 动作播完回到待机
        if (_animBack > 0f && _animBack < float.MaxValue)
        {
            _animBack -= dt;
            if (_animBack <= 0f && _anim != null)
                _anim.CrossFadeInFixedTime("Idle", 0.25f);
        }

        // 回头：整个身体绕竖轴转过去，再转回来
        if (_look > 0f)
            _look -= dt;
        float target = _look > 0f ? lookBackAngle * _lookSign : 0f;
        _yaw = Mathf.MoveTowards(_yaw, target, turnSpeed * dt);
        transform.localRotation = _rest * Quaternion.Euler(0f, _yaw, 0f);
    }
}
