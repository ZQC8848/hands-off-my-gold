using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 笨鹅：会飞的运输单位。脚下挂一个小人（小人两只手抓着鹅脚），从房间边上飞进来，在高处歪歪扭扭地飞向落点，
/// 快到时降到贴地的高度把小人放下，然后飞走，不再回来。
///  - 落点：乘客是要上车的小人（小偷、飞毛腿、炸药手）就落在矿车旁边；是拾荒者就落在最近的一枚散落金币旁边。
///  - 一发法术就死：鹅掉下来，脚上的小人当场松开，按下落的高度受伤（巡航高度掉下来直接摔倒，见 <see cref="Minion.DropDamage"/>）。
///  - 可以用手抓：一抓住小人就被甩下来；轻轻松手鹅自己飞走，用力扔出去就摔死。
/// 飞行不做三维寻路：飞直线，脚下的小人始终比下面的家具高一截；离玩家的头太近时往旁边绕。
/// 高度都按"乘客的脚离地板多高"来说（<see cref="cruiseHeight"/>、<see cref="dropHeight"/>），鹅自己在乘客上面。
/// </summary>
public class Goose : MonoBehaviour, ISpellDamageable, IHandGrabbable
{
    public enum State { Cruise, Descend, Leave, Falling, Held }

    [Header("飞行")]
    [Tooltip("巡航和俯冲时的水平速度（米/秒）。")]
    public float cruiseSpeed = 1f, descendSpeed = 0.6f;
    [Tooltip("巡航时乘客的脚离地板多高（米）。从这个高度掉下来小人直接摔倒。")]
    public float cruiseHeight = 1.5f;
    [Tooltip("放下小人时乘客的脚离地板多高（米）。")]
    public float dropHeight = 0.1f;
    [Tooltip("离落点多远开始下降（米，水平距离）。")]
    public float descendDistance = 1.1f;
    [Tooltip("上升和下降的速度（米/秒）。")]
    public float climbSpeed = 1.2f;
    [Tooltip("歪歪扭扭：左右晃的幅度（米）和频率（赫兹），上下颠的幅度（米）。")]
    public float swayAmplitude = 0.14f, swayFrequency = 0.55f, bobAmplitude = 0.04f;
    [Tooltip("离玩家的头至少这么远（米）。")]
    public float headClearance = 0.6f;
    [Tooltip("比下面的家具至少高这么多（米），以及最高飞多高（乘客的脚离地板，米）。")]
    public float furnitureClearance = 0.2f, maxHeight = 2.1f;

    [Header("模型（由 GooseSetup 填）")]
    [Tooltip("左右翅膀（各自的原点在肩膀上）。")]
    public Transform wingLeft, wingRight;
    [Tooltip("乘客抓的位置（两只脚中间）。")]
    public Transform feetAnchor;
    [Tooltip("整个模型（飞的时候身体往前倾）。")]
    public Transform model;
    [Tooltip("扇翅膀：每秒几下、上下各多少度。带着小人时扇得更快。")]
    public float flapRate = 4f, flapAngle = 38f;
    [Tooltip("飞行时身体往前倾多少度。")]
    public float flightPitch = 50f;

    public static readonly List<Goose> Live = new();

    public State Current { get; private set; }
    public Minion Passenger { get; private set; }
    public bool Dead => Current == State.Falling;
    public bool Held => Current == State.Held;
    public bool CanBeGrabbed => Current == State.Cruise || Current == State.Descend || Current == State.Leave;
    public Vector3 GrabCenter => transform.position;

    MinionDirector _director;
    Collider _collider;
    Transform _handAnchor;
    Vector2 _pos, _target, _exit, _heading = Vector2.up;   // 房间坐标（不含左右晃）
    float _feet, _time, _retarget, _scale = 1f, _fade = 1f, _fallTime;
    Vector3 _velocity, _spinAxis, _lastWorld;
    bool _hasTarget;
    float _exitFeet = -1f;   // 从天花板的洞离开时要升到的高度；小于 0 表示从墙边离开
    bool _approach;          // 还在房间外面，正从镇上飞向天花板的洞
    Vector2 _approachTo;
    float _approachFeet;

    // ---------------------------------------------------------------- 进场和离场

    /// <param name="fromFeet">进场时乘客的脚离地板多高；小于 0 用巡航高度。从天花板的洞进来时是洞上面一点。</param>
    public void Init(MinionDirector director, Vector2 from, Minion passenger, float scale, float fromFeet = -1f)
    {
        _director = director;
        _collider = GetComponent<Collider>();
        if (_collider != null)
            _collider.enabled = true;
        _scale = scale;
        _fade = 0f;
        transform.SetParent(director.Room, false);
        transform.localScale = Vector3.zero;
        _pos = from;
        _feet = fromFeet >= 0f ? fromFeet : cruiseHeight;
        _exitFeet = -1f;
        _approach = false;
        _time = Random.value * 10f;
        _retarget = 0f;
        _hasTarget = false;
        Passenger = passenger;
        Current = State.Cruise;
        gameObject.SetActive(true);
        Place(0f);
        _lastWorld = transform.position;
        if (passenger != null)
            passenger.HangFrom(feetAnchor != null ? feetAnchor : transform);
        if (!Live.Contains(this))
            Live.Add(this);
    }

    /// <summary>
    /// Init 之后调用：改成从房间外面的 start（房间坐标：x、离地高度、z）出发，先飞到 Init 给的进场点上方，再照常进场。
    /// </summary>
    public void ApproachFrom(Vector3 start)
    {
        _approach = true;
        _approachTo = _pos;
        _approachFeet = _feet;
        _pos = new Vector2(start.x, start.z);
        _feet = Mathf.Max(start.y, _approachFeet + 0.5f);
        Vector2 to = _approachTo - _pos;
        if (to.sqrMagnitude > 1e-4f)
            _heading = to.normalized;
        Place(0f);
        _lastWorld = transform.position;
    }

    void Approach(float dt)
    {
        Vector2 to = _approachTo - _pos;
        float dist = to.magnitude;
        if (dist > 1e-3f)
        {
            _heading = Vector2.Lerp(_heading, to / dist, 1f - Mathf.Exp(-4f * dt)).normalized;
            _pos += to / dist * Mathf.Min(dist, cruiseSpeed * 1.6f * dt);
        }
        // 一路保持高度，最后 3 米降到洞口上方
        float want = dist > 3f ? _feet : _approachFeet;
        _feet = Mathf.MoveTowards(_feet, want, 1.8f * dt);
        if (dist < 0.05f && Mathf.Abs(_feet - _approachFeet) < 0.05f)
            _approach = false;
    }

    void OnDisable() => Live.Remove(this);

    void Remove()
    {
        ReleasePassenger(Vector3.zero);
        Live.Remove(this);
        gameObject.SetActive(false);
        if (_director != null)
            _director.OnGooseGone(this);
    }

    /// <summary>重新开局时由总管调用：连同乘客一起清掉（乘客由总管自己回收）。</summary>
    public void Clear()
    {
        Passenger = null;
        Live.Remove(this);
        gameObject.SetActive(false);
    }

    void ReleasePassenger(Vector3 velocity)
    {
        if (Passenger != null && Passenger.Carried)
            Passenger.DropFromCarry(velocity);
        Passenger = null;
    }

    // ---------------------------------------------------------------- 每帧

    void Update()
    {
        float dt = Time.deltaTime;
        _time += dt;
        _fade = Mathf.MoveTowards(_fade, 1f, dt * 3f);
        if (_approach && (Current == State.Cruise || Current == State.Descend))
        {
            if (Passenger == null || !Passenger.Carried || Passenger.Dead)
                _approach = false;
            else
            {
                Approach(dt);
                Place(dt);
                Flap(dt, 1.5f);
                return;
            }
        }
        switch (Current)
        {
            case State.Cruise:
            case State.Descend:
                FlyToDrop(dt);
                break;
            case State.Leave:
                FlyAway(dt);
                break;
            case State.Falling:
                Fall(dt);
                return;
            case State.Held:
                if (_handAnchor == null)
                {
                    Release(Vector3.zero);
                    break;
                }
                transform.SetPositionAndRotation(_handAnchor.position, _handAnchor.rotation);
                transform.localScale = Vector3.one * _scale;
                Flap(dt, 2.2f);
                return;
        }
        if (Current == State.Falling || Current == State.Held || !gameObject.activeSelf)
            return;
        Place(dt);
        Flap(dt, Passenger != null ? 1.5f : 1f);
        // 鹅叫：进房间时叫一声，之后隔几秒叫一声
        if (!_approach && (_honk -= dt) <= 0f)
        {
            _honk = Random.Range(3.5f, 7f);
            Sfx.Play("goose_honk", transform.position);
        }
    }

    float _honk;

    void FlyToDrop(float dt)
    {
        // 乘客没了（被打下来、被炸飞）：空着飞走
        if (Passenger == null || !Passenger.Carried || Passenger.Dead)
        {
            Passenger = null;
            BeginLeave();
            return;
        }
        _retarget -= dt;
        if (_retarget <= 0f || !_hasTarget)
        {
            _retarget = 0.5f;
            _hasTarget = _director.GooseDropPoint(Passenger, _pos, out _target);
        }
        if (!_hasTarget)
        {
            // 暂时没有能落的地方：原地盘旋
            _heading = Rotate(_heading, 60f * dt);
            _pos += _heading * (cruiseSpeed * 0.5f * dt);
            Climb(dt, cruiseHeight);
            return;
        }
        Vector2 to = _target - _pos;
        float dist = to.magnitude;
        bool near = dist < descendDistance;
        Current = near ? State.Descend : State.Cruise;
        float speed = near ? descendSpeed : cruiseSpeed;
        if (dist > 1e-3f)
        {
            _heading = Vector2.Lerp(_heading, to / dist, 1f - Mathf.Exp(-4f * dt)).normalized;
            _pos += to / dist * Mathf.Min(dist, speed * dt);
        }
        // 快到了才降：离得越近降得越低，脚下有家具就先保持在家具上面
        float want = near ? Mathf.Lerp(dropHeight, cruiseHeight, Mathf.Clamp01((dist - 0.25f) / (descendDistance - 0.25f))) : cruiseHeight;
        Climb(dt, want);
        if (dist < 0.06f && _feet <= dropHeight + 0.05f)
        {
            ReleasePassenger(Vector3.zero);
            BeginLeave();
        }
    }

    void BeginLeave()
    {
        Current = State.Leave;
        if (!_director.TryGetGooseExit(_pos, out _exit, out _exitFeet))
            _exit = _pos + _heading * 3f;
    }

    void FlyAway(float dt)
    {
        Vector2 to = _exit - _pos;
        float dist = to.magnitude;
        if (dist > 1e-3f)
        {
            _heading = Vector2.Lerp(_heading, to / dist, 1f - Mathf.Exp(-4f * dt)).normalized;
            _pos += to / dist * Mathf.Min(dist, cruiseSpeed * 1.3f * dt);
        }
        if (_exitFeet >= 0f)
        {
            // 从天花板的洞出去：飞到洞下面，再往上钻出去
            bool under = dist < 0.25f;
            Climb(dt, under ? _exitFeet + 0.2f : Mathf.Max(cruiseHeight, _exitFeet - 0.9f));
            if (under && _feet >= _exitFeet)
                Remove();
            return;
        }
        Climb(dt, cruiseHeight);
        // 飞到墙边，缩小消失
        if (dist < 0.4f)
        {
            _fade = Mathf.MoveTowards(_fade, 0f, dt * 6f);
            if (_fade <= 0.01f)
                Remove();
        }
    }

    /// <summary>乘客的脚朝 want 这个高度升降，但始终比正下方的家具高一截。</summary>
    void Climb(float dt, float want)
    {
        float under = _director.FurnitureTopUnder(_pos, 0.25f);
        float floor = under > 0.02f ? under + furnitureClearance : 0f;
        want = Mathf.Min(Mathf.Max(want, floor), Mathf.Max(maxHeight, want));
        _feet = Mathf.MoveTowards(_feet, want, climbSpeed * dt);
    }

    /// <summary>按 _pos、_feet 和晃动摆好位置和朝向。</summary>
    void Place(float dt)
    {
        Vector2 side = new Vector2(-_heading.y, _heading.x);
        float sway = Mathf.Sin(_time * swayFrequency * Mathf.PI * 2f) * swayAmplitude + Mathf.Sin(_time * swayFrequency * 4.7f) * swayAmplitude * 0.4f;
        float bob = Mathf.Sin(_time * flapRate * Mathf.PI * 2f) * bobAmplitude + Mathf.Sin(_time * 1.9f) * bobAmplitude;
        Vector2 p = _pos + side * sway;
        float carry = Passenger != null ? Minion.HangLength * Passenger.transform.localScale.y : 0.12f;
        Vector3 world = _director.Room.TransformPoint(new Vector3(p.x, _director.FloorY + _feet + carry + bob, p.y));
        // 鹅脚在挂点上：挂点比鹅的原点低，所以鹅的原点再抬高这一段
        if (feetAnchor != null)
            world += Vector3.up * (transform.position.y - feetAnchor.position.y);
        // 不从玩家脸前飞过：离头太近就往旁边推开
        var cam = Camera.main;
        if (cam != null)
        {
            Vector3 away = world - cam.transform.position;
            float d = away.magnitude;
            if (d < headClearance && d > 1e-3f)
                world += away / d * (headClearance - d);
        }
        transform.position = world;
        Vector3 f = _director.Room.TransformDirection(new Vector3(_heading.x, 0f, _heading.y));
        // 左右晃的时候身体跟着侧倾，再加一点摇头
        float roll = -Mathf.Cos(_time * swayFrequency * Mathf.PI * 2f) * 16f;
        float yaw = Mathf.Sin(_time * 1.3f) * 8f;
        transform.rotation = Quaternion.LookRotation(f, Vector3.up) * Quaternion.Euler(0f, yaw, roll);
        transform.localScale = Vector3.one * (_scale * _fade);
        if (dt > 0f)
            _velocity = (world - _lastWorld) / dt;
        _lastWorld = world;
        if (model != null)
            model.localRotation = Quaternion.Euler(flightPitch, 0f, 0f);
    }

    SfxLoop _flapSfx, _panicSfx;

    void Flap(float dt, float rate)
    {
        // 扑翅声：扇得越快音越高。被抓在手里时还一直急叫
        Sfx.Hold(ref _flapSfx, Current != State.Falling, "goose_flap", transform, 1f, Mathf.Lerp(0.85f, 1.5f, Mathf.InverseLerp(0.4f, 2.2f, rate)));
        Sfx.Hold(ref _panicSfx, Current == State.Held, "goose_panic", transform);
        if (wingLeft == null || wingRight == null)
            return;
        float a = Mathf.Sin(_time * flapRate * rate * Mathf.PI * 2f) * flapAngle;
        wingLeft.localRotation = _wingRestL * Quaternion.AngleAxis(a, _wingAxis);
        wingRight.localRotation = _wingRestR * Quaternion.AngleAxis(-a, _wingAxis);
    }

    Quaternion _wingRestL = Quaternion.identity, _wingRestR = Quaternion.identity;
    [Tooltip("翅膀扇动绕的轴（翅膀自己的局部坐标）。")]
    public Vector3 wingAxis = Vector3.forward;
    Vector3 _wingAxis = Vector3.forward;

    void Awake()
    {
        if (wingLeft != null) _wingRestL = wingLeft.localRotation;
        if (wingRight != null) _wingRestR = wingRight.localRotation;
        _wingAxis = wingAxis.sqrMagnitude > 1e-4f ? wingAxis.normalized : Vector3.forward;
    }

    static Vector2 Rotate(Vector2 v, float degrees)
    {
        float r = degrees * Mathf.Deg2Rad, c = Mathf.Cos(r), s = Mathf.Sin(r);
        return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
    }

    // ---------------------------------------------------------------- 被打、被抓

    public void TakeSpellImpact(SpellImpact impact)
    {
        if (Current == State.Falling || !gameObject.activeInHierarchy)
            return;
        if (impact.DamageAt(Vector3.Distance(impact.Center, transform.position)) <= 0.01f)
            return;
        Vector3 away = transform.position - impact.Center;
        Kill(_velocity * 0.5f + away.normalized * 0.8f + Vector3.up * 0.6f);
    }

    /// <summary>被打下来：松开乘客，自己翻着跟头掉下去，落地后消失。</summary>
    public void Kill(Vector3 velocity)
    {
        if (Current == State.Falling)
            return;
        Sfx.Play("goose_hit", transform.position);
        ReleasePassenger(new Vector3(_velocity.x, 0f, _velocity.z) * 0.5f);
        _handAnchor = null;
        Current = State.Falling;
        _velocity = velocity;
        _fallTime = 0f;
        _spinAxis = Random.onUnitSphere;
        transform.localScale = Vector3.one * _scale;
        if (_collider != null)
            _collider.enabled = false;
        BombFx.Puff(transform.position, 0.22f, new Color(0.97f, 0.97f, 0.95f));   // 一团羽毛
        if (_director != null)
            _director.OnGooseDowned(this);
    }

    void Fall(float dt)
    {
        _fallTime += dt;
        _velocity += Physics.gravity * dt;
        Vector3 step = _velocity * dt;
        if (step.sqrMagnitude > 1e-8f && Physics.SphereCast(transform.position, 0.05f, step.normalized, out RaycastHit hit, step.magnitude + 0.01f,
                SpellLayers.ProjectileAimMask, QueryTriggerInteraction.Ignore)
            && hit.collider.GetComponentInParent<Minion>() == null && hit.collider.GetComponentInParent<Goose>() == null)
        {
            if (hit.normal.y > 0.5f)
            {
                BombFx.Puff(hit.point + Vector3.up * 0.05f, 0.18f, new Color(0.97f, 0.97f, 0.95f));
                Sfx.Play("goose_ground", hit.point);
                Remove();
                return;
            }
            _velocity = Vector3.Reflect(_velocity, hit.normal) * 0.3f;
            step = hit.normal * 0.02f;
        }
        transform.position += step;
        transform.rotation = Quaternion.AngleAxis(520f * dt, _spinAxis) * transform.rotation;
        Flap(dt, 0.4f);
        if (_fallTime > 4f || transform.position.y < _director.FloorWorld(Vector2.zero).y - 0.5f)
            Remove();
    }

    public void Grab(Transform anchor)
    {
        if (!CanBeGrabbed)
            return;
        // 一抓住，脚上的小人就被甩下来
        ReleasePassenger(Vector3.zero);
        _handAnchor = anchor;
        Current = State.Held;
        if (_collider != null)
            _collider.enabled = false;
    }

    public void Release(Vector3 velocity)
    {
        if (Current != State.Held)
            return;
        _handAnchor = null;
        if (velocity.magnitude < 0.8f)
        {
            // 轻轻放开：它自己扑腾着飞走
            if (_collider != null)
                _collider.enabled = true;
            _pos = _director.ToRoom(transform.position);
            _feet = Mathf.Max(0.1f, _director.HeightOf(transform.position) - 0.12f);
            Vector3 f = _director.Room.InverseTransformDirection(transform.forward);
            _heading = new Vector2(f.x, f.z).sqrMagnitude > 1e-4f ? new Vector2(f.x, f.z).normalized : Vector2.up;
            BeginLeave();
            return;
        }
        Kill(velocity);
    }
}
