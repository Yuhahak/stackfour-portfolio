using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 로비 마을 시민 1명. 지정된 WanderPoint를 랜덤으로 골라 이동/대기 반복.
/// NavMesh 없이도 동작하도록 단순 이동으로 구현했습니다.
/// </summary>
[DisallowMultipleComponent]
public class VillageCitizenAgent : MonoBehaviour
{
    [Header("이동")]
    [Tooltip("개체별 기본 이동속도 범위(스폰 시 시드 기반으로 고정 랜덤).")]
    [SerializeField] float moveSpeedMin = 0.3f;
    [SerializeField] float moveSpeedMax = 0.5f;
    float moveSpeed = 0.4f;
    float arriveDistance = 0.05f;

    [Header("배고픔 이동 % (0.5 = 50%)")]
    float hungryMoveSpeedMultiplier = 0.5f;

    [Header("애니메이션")]
    Animator animatorRef;
    string paramIsWalking = "move";
    string paramIsHungry = "hunger";
    int _paramIsWalkingHash;
    int _paramIsHungryHash;
    bool _hasParamIsWalking;
    bool _hasParamIsHungry;
    bool _lastIsWalking;
    bool _lastIsHungry;
    bool _animatorWasDisabledForCull;

    [Header("좌우 방향")]
    [Tooltip("여러 파츠(자식 SpriteRenderer/본)가 있는 경우, 뒤집을 그래픽 루트를 지정하세요. 비우면 자기 자신을 뒤집습니다.")]
    Transform graphicsRoot;
    [Tooltip("기본 스프라이트가 오른쪽을 보고 있으면 true, 왼쪽을 보고 있으면 false.")]
    bool defaultFacingRight = false;
    float faceFlipEpsilonX = 0.001f;

    [Header("대기")]
    [SerializeField] float idleSecondsMin = 0.25f;
    [SerializeField] float idleSecondsMax = 1.2f;

    [Header("출발 딜레이")]
    float departDelaySecondsMin = 0.5f;
    float departDelaySecondsMax = 3f;

    [Header("높이(Y) 루틴")]
    [Tooltip("기본 높이(표면). 목표 도착 후 이 높이로 복귀합니다.")]
    float surfaceY = 2.6f;
    [Tooltip("이동 높이. 목표로 이동하기 전에 이 높이로 먼저 이동합니다.")]
    float travelY = 2.3f;
    [Tooltip("자유 배회 시 목표마다 고정할 Y의 최솟값(월드 좌표). 최댓값은 travelY 입니다.")]
    [SerializeField] float roamMinY = 0.5f;
    float yArriveEpsilon = 0.02f;

    [Header("도착 작업(스프라이트 on/off)")]
    [Tooltip("surfaceY 도착 시 스프라이트를 끄고, 잠시 작업(대기) 후 다시 켭니다.")]
    [SerializeField] bool enableArriveWorkSpriteToggle = true;
    [Tooltip("graphicsRoot 아래의 SpriteRenderer를 대상으로 합니다.")]
    [SerializeField] bool includeInactiveSpriteRenderers = true;
    [Tooltip("surfaceY 도착 후(스프라이트 OFF) 작업 시간(초). 이후 ON으로 복구하고 travelY로 이동합니다.")]
    [SerializeField] float surfaceWorkSeconds = 5f;

    [Header("시민 정렬(SortingGroup)")]
    [Tooltip("graphicsRoot(또는 그 자식)의 SortingGroup을 할당하세요. Y에 따라 sortingOrder가 갱신됩니다.")]
    [SerializeField] SortingGroup citizenSortingGroup;
    [Tooltip("travelY 기준 (현재Y - travelY)에 비례해 sortingOrder를 조절합니다. Y가 높을수록 뒤로 갑니다.")]
    [SerializeField] float citizenSortingYScale = 10f;
    [Tooltip("Y 변화가 이 값 미만이면 sortingOrder 갱신을 건너뜁니다.")]
    [SerializeField] float sortingYChangeEpsilon = 0.02f;

    Transform _target;
    float _idleRemain;
    int _citizenIndex;
    int _villageSeed;
    int _wanderSalt;
    int _idlePick;
    /// <summary>프리팹 에셋 <see cref="Object.GetInstanceID"/> 등 풀 분리용 키.</summary>
    int _variantPoolKey = -1;

    Transform _routeA;
    Transform _routeB;
    bool _useRoute;
    bool _routeNextIsB;

    Transform _commuteWork;
    Transform _commuteHome;
    bool _hasCommutePair;
    bool _commuteActive;

    enum MovePhase
    {
        Idle = 0,
        ToTravelY = 1,
        ToTargetX = 2,
        ToSurfaceY = 3,
        WaitAtSurfaceWork = 4,
        DirectToTarget = 5
    }

    MovePhase _phase;
    Vector3 _targetPosCache;
    float _departDelayRemain;
    int _departPick;
    bool _directLockToTravelY;
    float _roamY;
    float _surfaceWorkRemain;
    SpriteRenderer[] _spriteRenderers;
    int _citizenBaseSortingOrder;
    int _lastAppliedSortingOrder = int.MinValue;
    float _lastSortingAppliedY = float.NaN;
    bool _warnedMissingSortingGroup;
    int _lastWanderPointIndex = -1;

    [Header("배고픔(전역)")]
    [Tooltip("true면 전역 배고픔 시스템 대신 항상 배고픔 상태로 고정(테스트용).")]
    [SerializeField] bool forceHungry;
    float _graphicsBaseScaleXAbs;
    Vector3 _graphicsBaseScale;

    public int CitizenIndex => _citizenIndex;
    public int VariantPoolKey => _variantPoolKey;
    public bool UsesRoute => _useRoute;
    public bool HasCommutePair => _hasCommutePair;
    public bool IsInMoveRoutine => _phase != MovePhase.Idle;
    public bool IsWalking =>
        _phase != MovePhase.Idle &&
        _phase != MovePhase.WaitAtSurfaceWork &&
        _departDelayRemain <= 0f;
    public bool IsHungry => forceHungry || (VillageHungerSystem.Instance != null && VillageHungerSystem.Instance.IsHungry);

    bool _viewCulled;

    public bool IsViewCulled => _viewCulled;

    /// <summary>카메라 밖이면 이동·애니·렌더를 멈춥니다.</summary>
    public void SetViewCulled(bool culled)
    {
        if (_viewCulled == culled)
            return;
        _viewCulled = culled;

        enabled = !culled;
        if (animatorRef != null)
        {
            if (culled)
            {
                _animatorWasDisabledForCull = true;
                animatorRef.enabled = false;
            }
            else
            {
                animatorRef.enabled = true;
                if (_animatorWasDisabledForCull)
                {
                    _animatorWasDisabledForCull = false;
                    ForceApplyAnimatorParams();
                }
            }
        }

        if (_spriteRenderers == null)
            _spriteRenderers = GetComponentsInChildren<SpriteRenderer>(includeInactiveSpriteRenderers);

        if (_spriteRenderers != null)
        {
            for (int i = 0; i < _spriteRenderers.Length; i++)
            {
                if (_spriteRenderers[i] != null)
                    _spriteRenderers[i].enabled = !culled;
            }
        }
    }

    float EffectiveMoveSpeed =>
        Mathf.Max(0f, moveSpeed) *
        (IsHungry ? Mathf.Clamp(hungryMoveSpeedMultiplier, 0.01f, 1f) : 1f);

    void RerollMoveSpeedForThisCitizen()
    {
        float min = Mathf.Max(0f, moveSpeedMin);
        float max = Mathf.Max(min, moveSpeedMax);
        float t01 = VillageCitizenDeterminism.UnitFloat01(_villageSeed, _citizenIndex * 1103515245 + 12345);
        moveSpeed = Mathf.Lerp(min, max, t01);
    }

    void Awake()
    {
        ResolveAnimatorRefIfNeeded();
        EnsureAnimatorParamHashes();

        if (graphicsRoot == null)
            graphicsRoot = transform;
        _graphicsBaseScale = graphicsRoot.localScale;
        _graphicsBaseScaleXAbs = Mathf.Abs(_graphicsBaseScale.x);
        CacheSpriteRenderers();
        SetGraphicsSpritesVisible(true);
        // (villageSeed/citizenIndex 는 아직 없을 수 있어) ConfigureForSpawn/ResetAgent 에서 다시 결정합니다.
    }

    void OnEnable()
    {
        VillageHungerSystem.OnHungerChanged += OnGlobalHungerChanged;
        ForceApplyAnimatorParams();
    }

    void OnDisable()
    {
        VillageHungerSystem.OnHungerChanged -= OnGlobalHungerChanged;
    }

    void OnGlobalHungerChanged(bool _)
    {
        ForceApplyAnimatorParams();
    }

    void ResolveAnimatorRefIfNeeded()
    {
        if (animatorRef != null)
            return;
        animatorRef = GetComponent<Animator>();
        if (animatorRef == null)
            animatorRef = GetComponentInChildren<Animator>(true);
    }

    void EnsureAnimatorParamHashes()
    {
        ResolveAnimatorRefIfNeeded();
        if (animatorRef == null)
            return;

        if (!_hasParamIsWalking)
        {
            _paramIsWalkingHash = Animator.StringToHash(paramIsWalking);
            _hasParamIsWalking = HasBoolParam(animatorRef, _paramIsWalkingHash, paramIsWalking);
        }

        if (!_hasParamIsHungry)
        {
            _paramIsHungryHash = Animator.StringToHash(paramIsHungry);
            _hasParamIsHungry = HasBoolParam(animatorRef, _paramIsHungryHash, paramIsHungry);
        }
    }

    /// <summary>Animator 비활성/컬링/풀 복귀 후에도 bool 파라미터를 현재 상태로 다시 밀어 넣습니다.</summary>
    public void ForceApplyAnimatorParams()
    {
        EnsureAnimatorParamHashes();
        _lastIsWalking = !IsWalking;
        _lastIsHungry = !IsHungry;
        UpdateAnimatorParams();
    }

    public void ResetAgent()
    {
        _target = null;
        _idleRemain = 0f;
        _wanderSalt = 0;
        _idlePick = 0;
        _routeA = null;
        _routeB = null;
        _useRoute = false;
        _routeNextIsB = false;
        _commuteWork = null;
        _commuteHome = null;
        _hasCommutePair = false;
        _commuteActive = false;
        _phase = MovePhase.Idle;
        _targetPosCache = default;
        _departDelayRemain = 0f;
        _departPick = 0;
        _directLockToTravelY = false;
        _roamY = 0f;
        _surfaceWorkRemain = 0f;
        _lastWanderPointIndex = -1;
        CacheSpriteRenderers();
        RefreshCitizenSortingBaseOrder();
        SetGraphicsSpritesVisible(true);
        RerollMoveSpeedForThisCitizen();
        ForceApplyAnimatorParams();
    }

    /// <summary>스폰 직후: 마을 시드 + 시민 인덱스로 이후 판단(대기 시간 등)을 고정합니다.</summary>
    public void ConfigureForSpawn(int citizenIndex, int villageSeed, int variantPoolKey = -1)
    {
        _citizenIndex = Mathf.Max(0, citizenIndex);
        _villageSeed = villageSeed;
        _variantPoolKey = variantPoolKey;
        _wanderSalt = 0;
        _idlePick = 0;
        _departPick = 0;
        _departDelayRemain = 0f;
        _directLockToTravelY = false;
        _surfaceWorkRemain = 0f;
        _lastWanderPointIndex = -1;
        CacheSpriteRenderers();
        SetGraphicsSpritesVisible(true);
        RerollMoveSpeedForThisCitizen();
        ForceApplyAnimatorParams();
    }

    float NextIdleSeconds()
    {
        float min = Mathf.Max(0f, idleSecondsMin);
        float max = Mathf.Max(min, idleSecondsMax);
        _idlePick++;
        float t01 = VillageCitizenDeterminism.UnitFloat01(_villageSeed, _citizenIndex * 1664525 + _idlePick * 1013904223);
        return Mathf.Lerp(min, max, t01);
    }

    public void SetTarget(Transform t)
    {
        _target = t;
        if (_target != null)
            BeginMoveToCurrentTarget(useHeightRoutine: true);
    }

    /// <summary>자유 배회용: 목표마다 roamMinY~travelY 중 Y를 한 번 정한 뒤 surfaceY 없이 이동합니다.</summary>
    public void SetWanderTarget(Transform t)
    {
        _target = t;
        if (_target != null)
            BeginMoveToCurrentTarget(useHeightRoutine: false);
    }

    /// <summary>작업장·집 위치를 저장합니다. <see cref="SetCommuteActive"/> 가 true일 때만 왕복 이동합니다.</summary>
    public void SetCommutePair(Transform work, Transform home)
    {
        _commuteWork = work;
        _commuteHome = home;
        _hasCommutePair = work != null && home != null;
        if (!_commuteActive)
        {
            _useRoute = false;
            _routeA = null;
            _routeB = null;
            _target = null;
            _routeNextIsB = false;
            _phase = MovePhase.Idle;
            // 왕복이 꺼져 있을 때는 항상 보이게 유지(숨김 잔상 방지)
            SetGraphicsSpritesVisible(true);
        }
    }

    /// <summary>
    /// true면 작업장↔집 왕복, false면 왕복 해제(배회는 매니저가 WanderPoint로 부여).
    /// </summary>
    public void SetCommuteActive(bool active)
    {
        bool next = active && _hasCommutePair;
        if (next == _commuteActive)
            return;

        _commuteActive = next;
        if (_commuteActive)
        {
            _routeA = _commuteWork;
            _routeB = _commuteHome;
            _useRoute = true;
            _routeNextIsB = false;
            _target = _routeA;
            if (_target != null)
                BeginMoveToCurrentTarget(useHeightRoutine: true);
            else
                _phase = MovePhase.Idle;
        }
        else
        {
            _useRoute = false;
            _routeA = null;
            _routeB = null;
            _target = null;
            _routeNextIsB = false;
            _phase = MovePhase.Idle;
            _surfaceWorkRemain = 0f;
            // 작업 중단 시 숨김 상태로 남지 않게 즉시 표시 복구
            SetGraphicsSpritesVisible(true);
        }
    }

    /// <summary>레거시: 즉시 왕복 시작(작업 중 플래그를 켠 것과 동일).</summary>
    public void SetRoundTripRoute(Transform a, Transform b)
    {
        SetCommutePair(a, b);
        SetCommuteActive(true);
    }

    /// <summary>배회 목적지를 고를 때마다 증가시켜 같은 시민도 목적지가 바뀌게 합니다.</summary>
    public int NextWanderSalt() => ++_wanderSalt;

    public bool HasTarget => _target != null;
    public int LastWanderPointIndex => _lastWanderPointIndex;

    public void SetLastWanderPointIndex(int index) => _lastWanderPointIndex = index;

    /// <summary>스폰/풀 복귀 후 위치가 바뀌었을 때 sorting base를 다시 맞춥니다.</summary>
    public void RefreshCitizenSortingBaseOrder()
    {
        CacheCitizenSortingBaseOrder();
        _lastAppliedSortingOrder = int.MinValue;
        _lastSortingAppliedY = float.NaN;
    }

    void Update()
    {
        if (!gameObject.activeInHierarchy)
            return;

        UpdateAnimatorParams();
        ApplyCitizenSortingOrderByY();

        if (_idleRemain > 0f)
        {
            _idleRemain -= Time.deltaTime;
            return;
        }

        if (_departDelayRemain > 0f)
        {
            _departDelayRemain -= Time.deltaTime;
            return;
        }

        if (_phase == MovePhase.WaitAtSurfaceWork)
        {
            _surfaceWorkRemain -= Time.deltaTime;
            if (_surfaceWorkRemain > 0f)
                return;

            // 작업(대기) 종료 → 다시 보이게 한 뒤 travelY로 이동
            SetGraphicsSpritesVisible(true);
            _phase = MovePhase.ToTravelY;
            return;
        }

        // 목적지 도착 후 surfaceY로 복귀는 타겟/루트 갱신보다 우선합니다.
        if (_phase == MovePhase.ToSurfaceY)
        {
            Vector3 posY = transform.position;
            float dy = surfaceY - posY.y;
            if (Mathf.Abs(dy) <= Mathf.Max(0.0001f, yArriveEpsilon))
            {
                transform.position = new Vector3(posY.x, surfaceY, posY.z);
                SetGraphicsSpritesVisible(false);
                _surfaceWorkRemain = Mathf.Max(0f, surfaceWorkSeconds);
                _phase = MovePhase.WaitAtSurfaceWork;
                return;
            }

            float stepY = EffectiveMoveSpeed * Time.deltaTime;
            Vector3 yDst = new Vector3(posY.x, surfaceY, posY.z);
            MoveTowards(posY, yDst, stepY);
            return;
        }

        if (_target == null)
        {
            if (_useRoute)
            {
                _target = _routeNextIsB ? _routeB : _routeA;
                if (_target != null)
                    BeginMoveToCurrentTarget(useHeightRoutine: true);
            }
            else
            {
                // 배회 목표(WanderPoint)가 파괴되면 Unity에서 _target 이 유사-null이 됨.
                // 이때 이동 페이즈만 남아 여기서 매 프레임 빠져 나가 제자리 멈춤 → Idle로 돌려 매니저가 새 목표 부여.
                if (_phase != MovePhase.Idle && _phase != MovePhase.WaitAtSurfaceWork)
                {
                    _phase = MovePhase.Idle;
                    _idleRemain = 0f;
                    _departDelayRemain = 0f;
                    _directLockToTravelY = false;
                    SetGraphicsSpritesVisible(true);
                }

                return;
            }

            if (_target == null)
                return;
        }

        Vector3 pos = transform.position;
        Vector3 dst = _targetPosCache;
        dst.z = pos.z;

        float step = EffectiveMoveSpeed * Time.deltaTime;

        if (_phase == MovePhase.ToTravelY)
        {
            float dy = travelY - pos.y;
            if (Mathf.Abs(dy) <= Mathf.Max(0.0001f, yArriveEpsilon))
            {
                _phase = MovePhase.ToTargetX;
            }
            else
            {
                Vector3 yDst = new Vector3(pos.x, travelY, pos.z);
                MoveTowards(pos, yDst, step);
                return;
            }
        }

        if (_phase == MovePhase.ToTargetX)
        {
            // travelY 상태에서 목적지의 X(수평)까지 먼저 이동
            float dx = dst.x - pos.x;
            if (Mathf.Abs(dx) <= Mathf.Max(0.0001f, arriveDistance))
            {
                // 수평 이동 완료 → 반대편 건물로 들어가기 위해 surfaceY로 이동
                if (_useRoute)
                {
                    _routeNextIsB = !_routeNextIsB;
                    _target = _routeNextIsB ? _routeB : _routeA;
                    if (_target != null)
                        _targetPosCache = _target.position;
                }

                _phase = MovePhase.ToSurfaceY;
                return;
            }

            Vector3 xDst = new Vector3(dst.x, travelY, pos.z);
            MoveTowards(pos, xDst, step);
            return;
        }

        if (_phase == MovePhase.DirectToTarget)
        {
            // 자유 배회: X·Y를 동시에 _roamY 높이로 이동 (수직 스냅 없음)
            if (_directLockToTravelY)
                dst.y = _roamY;

            Vector3 d = dst - pos;
            float dist = d.magnitude;
            if (dist <= Mathf.Max(0.0001f, arriveDistance))
            {
                _target = null;
                _idleRemain = NextIdleSeconds();
                _phase = MovePhase.Idle;
                return;
            }

            UpdateFacingFromDelta(d.x);
            transform.position = step >= dist ? dst : (pos + d / dist * step);
            return;
        }

        // MovePhase.ToSurfaceY 는 상단에서 우선 처리됩니다.
    }

    void MoveTowards(Vector3 current, Vector3 destination, float step)
    {
        Vector3 d = destination - current;
        float dist = d.magnitude;
        if (dist <= Mathf.Max(0.0001f, arriveDistance))
        {
            UpdateFacingFromDelta(destination.x - current.x);
            transform.position = destination;
            return;
        }
        UpdateFacingFromDelta(d.x);
        transform.position = step >= dist ? destination : (current + d / dist * step);
    }

    void UpdateFacingFromDelta(float dx)
    {
        if (graphicsRoot == null)
            return;
        if (Mathf.Abs(dx) <= faceFlipEpsilonX)
            return;

        int dir = dx > 0f ? 1 : -1;
        if (!defaultFacingRight)
            dir *= -1;

        var s = _graphicsBaseScale;
        float x = Mathf.Max(0.0001f, _graphicsBaseScaleXAbs) * dir;
        graphicsRoot.localScale = new Vector3(x, s.y, s.z);
    }

    void BeginMoveToCurrentTarget(bool useHeightRoutine)
    {
        if (_target == null)
            return;
        _targetPosCache = _target.position;
        _directLockToTravelY = !useHeightRoutine;
        if (useHeightRoutine)
        {
            // 수확/왕복 루틴은 항상:
            // travelY 정렬 → 가로 이동(ToTargetX) → surfaceY 도착(작업/숨김)
            // 순서로만 진행합니다. (시작하자마자 surfaceY로 올려서 작업 처리하는 흐름 방지)
            float yEps = Mathf.Max(0.0001f, yArriveEpsilon);
            _phase = Mathf.Abs(transform.position.y - travelY) <= yEps
                ? MovePhase.ToTargetX
                : MovePhase.ToTravelY;

            // 풀/초기화 상태에서 숨김이 남아있어도 시작은 항상 보이게.
            SetGraphicsSpritesVisible(true);
        }
        else
        {
            RerollRoamYForCurrentWander();
            _phase = MovePhase.DirectToTarget;
        }

        _departDelayRemain = NextDepartDelaySeconds();
        _surfaceWorkRemain = 0f;

        // 자유 배회로 전환되는 순간에도 숨김 잔상이 남지 않게 보이게 복구
        if (!useHeightRoutine)
            SetGraphicsSpritesVisible(true);
    }

    void RerollRoamYForCurrentWander()
    {
        float min = roamMinY;
        float max = travelY;
        if (max < min)
            max = min;
        float t01 = VillageCitizenDeterminism.UnitFloat01(
            _villageSeed,
            VillageCitizenDeterminism.Mix(_citizenIndex, _wanderSalt * 1013904223));
        // "가운데 값이 더 자주" 나오게 하기 위해 삼각형(정중앙 피크) 형태로 가공합니다.
        // - t01=0.5 근처: 1에 가깝게 나와서 roamY가 중앙에 몰립니다.
        // - t01=0/1: 0에 가깝게 나와서 극단값은 덜 나옵니다.
        float t01Centered = 1f - Mathf.Abs(2f * t01 - 1f); // 0..1, 중앙 피크
        _roamY = Mathf.Lerp(min, max, t01Centered);
    }

    float NextDepartDelaySeconds()
    {
        float min = Mathf.Max(0f, departDelaySecondsMin);
        float max = Mathf.Max(min, departDelaySecondsMax);
        _departPick++;
        float t01 = VillageCitizenDeterminism.UnitFloat01(_villageSeed, _citizenIndex * 1103515245 + _departPick * 12345);
        return Mathf.Lerp(min, max, t01);
    }

    void UpdateAnimatorParams()
    {
        ResolveAnimatorRefIfNeeded();
        if (animatorRef == null || !animatorRef.isActiveAndEnabled)
            return;

        EnsureAnimatorParamHashes();

        bool walking = IsWalking;
        bool hungry = IsHungry;

        if (_hasParamIsWalking && walking != _lastIsWalking)
        {
            _lastIsWalking = walking;
            animatorRef.SetBool(_paramIsWalkingHash, walking);
        }

        if (_hasParamIsHungry && hungry != _lastIsHungry)
        {
            _lastIsHungry = hungry;
            animatorRef.SetBool(_paramIsHungryHash, hungry);
        }
    }

    static bool HasBoolParam(Animator a, int hash, string name)
    {
        if (a == null)
            return false;
        var ps = a.parameters;
        for (int i = 0; i < ps.Length; i++)
        {
            if (ps[i].type != AnimatorControllerParameterType.Bool)
                continue;
            if (ps[i].nameHash == hash)
                return true;
            if (!string.IsNullOrEmpty(name) && ps[i].name == name)
                return true;
        }
        return false;
    }

    void CacheSpriteRenderers()
    {
        if (graphicsRoot == null)
            return;
        _spriteRenderers = graphicsRoot.GetComponentsInChildren<SpriteRenderer>(includeInactiveSpriteRenderers);
        CacheCitizenSortingBaseOrder();
    }

    void CacheCitizenSortingBaseOrder()
    {
        if (citizenSortingGroup == null)
            return;

        // 캐싱 시점의 현재 Y에서 sortingOrder 점프가 없도록 base를 오프셋 보정합니다.
        int offsetNow = Mathf.RoundToInt(-(transform.position.y - travelY) * citizenSortingYScale);
        _citizenBaseSortingOrder = citizenSortingGroup.sortingOrder - offsetNow;
    }

    void ApplyCitizenSortingOrderByY()
    {
        if (citizenSortingGroup == null)
        {
            if (!_warnedMissingSortingGroup)
            {
                _warnedMissingSortingGroup = true;
                Debug.LogError(
                    "[VillageCitizenAgent] citizenSortingGroup 이 할당되지 않았습니다. 프리팹에 SortingGroup을 추가하고 인스펙터에 연결하세요.",
                    this);
            }
            return;
        }

        float y = transform.position.y;
        int offset = Mathf.RoundToInt(-(y - travelY) * citizenSortingYScale);
        int order = _citizenBaseSortingOrder + offset;

        float yEps = Mathf.Max(0.0001f, sortingYChangeEpsilon);
        if (order == _lastAppliedSortingOrder &&
            !float.IsNaN(_lastSortingAppliedY) &&
            Mathf.Abs(y - _lastSortingAppliedY) < yEps)
            return;

        _lastAppliedSortingOrder = order;
        _lastSortingAppliedY = y;
        citizenSortingGroup.sortingOrder = order;
    }

    void SetGraphicsSpritesVisible(bool visible)
    {
        if (!enableArriveWorkSpriteToggle)
            return;
        if (_spriteRenderers == null)
            CacheSpriteRenderers();
        if (_spriteRenderers == null)
            return;

        for (int i = 0; i < _spriteRenderers.Length; i++)
        {
            var sr = _spriteRenderers[i];
            if (sr == null)
                continue;
            sr.enabled = visible;
        }
    }

}

