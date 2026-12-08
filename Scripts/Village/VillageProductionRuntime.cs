using System.Collections.Generic;
using UnityEngine;
using System;

/// <summary>
/// 1단계: 점유 슬롯마다 생산 규칙(BuildingDef 레벨)에 따라 <b>저장량(stored)</b>만 시간으로 누적합니다.
/// UI/수확/저장은 다음 단계에서 연결합니다.
/// </summary>
[DisallowMultipleComponent]
public class VillageProductionRuntime : MonoBehaviour
{
    const string LogTag = "[VillageProduction]";
    static VillageProductionRuntime _instance;
    public static VillageProductionRuntime Instance => _instance;

    readonly Dictionary<int, SlotProductionState> _stateBySlotId = new();
    readonly Dictionary<int, bool> _lastWorkBySlotId = new();
    readonly HashSet<int> _workTrackedSlotIds = new();
    readonly List<int> _workTrackedSnapshot = new();
    WaitForSeconds _workTickWait;

    [Header("Work 애니 갱신 틱")]
    [Tooltip("건물 애니메이션(isWork) 업데이트용 틱 간격(초). 생산량 전체를 매 프레임 돌지 않기 위한 장치입니다.")]
    [SerializeField] float workTickSeconds = 1f;
    [Tooltip("한 틱에서 한 프레임에 처리할 최대 슬롯 수(스파이크 방지). 0이면 한 번에 다 처리합니다.")]
    [SerializeField] int workTickMaxSlotsPerFrame = 4;
    [Header("디버그/성능 로그")]
    [Tooltip("work tick 처리 시간이 길 때만 로그를 출력합니다. (에디터/개발 빌드 전용)")]
    [SerializeField] bool enableWorkTickPerfLogs;
    [SerializeField] float workTickPerfThresholdMs = 8f;

    /// <summary>
    /// 슬롯의 작업(생산) 상태가 바뀔 때 호출됩니다. (stored &lt; cap)
    /// </summary>
    public event Action<int, bool> SlotWorkStateChanged;

    /// <summary>
    /// 이벤트/초기 동기화용: 마지막으로 계산된 작업 상태를 캐시에서 반환합니다.
    /// 아직 한 번도 계산되지 않았으면 false를 반환합니다.
    /// </summary>
    public bool TryGetCachedWorkState(int slotId, out bool isWork)
    {
        return _lastWorkBySlotId.TryGetValue(slotId, out isWork);
    }

    [Header("전역 배고픔 디버프")]
    [Tooltip("배고픔 상태일 때 생산 속도 배율(0.5 = 50% 속도).")]
    [Range(0.05f, 1f)]
    [SerializeField] float hungryProductionSpeedMultiplier = 0.5f;

    struct SlotProductionState
    {
        /// <summary>다음 생산까지 쌓인 시간(초).</summary>
        public float accSeconds;
        /// <summary>건물에 쌓여 있는 생산품 개수.</summary>
        public int storedAmount;
        /// <summary>마지막으로 생산 누적을 계산한 시간(Time.time).</summary>
        public float lastUpdateTime;
    }

    void Awake()
    {
        _instance = this;
    }

    void OnEnable()
    {
        VillageSlotOccupancy.OnSlotOccupied += OnSlotOccupied;
        VillageSlotOccupancy.OnSlotReleased += OnSlotReleased;
        VillageSlotOccupancy.OnOccupancyRebuilt += OnOccupancyRebuilt;
        VillageSlotOccupancy.OnSlotLevelChanged += OnSlotLevelChanged;
        VillageHungerSystem.OnHungerChanged += OnHungerChanged;

        RebuildWorkTickWait();
        StartCoroutine(CoWorkTick());
    }

    void OnDisable()
    {
        VillageSlotOccupancy.OnSlotOccupied -= OnSlotOccupied;
        VillageSlotOccupancy.OnSlotReleased -= OnSlotReleased;
        VillageSlotOccupancy.OnOccupancyRebuilt -= OnOccupancyRebuilt;
        VillageSlotOccupancy.OnSlotLevelChanged -= OnSlotLevelChanged;
        VillageHungerSystem.OnHungerChanged -= OnHungerChanged;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    /// <summary>슬롯에 쌓인 생산품 수. 없으면 0.</summary>
    public int GetStoredAmount(int slotId)
    {
        EnsureSlotUpToDate(slotId);
        return _stateBySlotId.TryGetValue(slotId, out var st) ? st.storedAmount : 0;
    }

    /// <summary>
    /// 해당 슬롯이 생산 건물이고 저장이 가득 차지 않아 생산 타이머가 돌아가는 상태면 true.
    /// (저장 가득 = 수확 전까지 생산 중단 → 시민 작업 중 아님으로 쓰기 위함)
    /// </summary>
    public bool IsSlotActivelyProducing(int slotId)
    {
        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;
        long utc = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utc))
            return false;
        if (s.productionState != VillageSlotOccupancy.ProductionState.Producing)
            return false;

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        int cap = Mathf.Max(1, lv.storageCapacity);
        EnsureSlotUpToDate(slotId);
        int stored = _stateBySlotId.TryGetValue(slotId, out var st) ? st.storedAmount : 0;
        if (stored >= cap)
            return false;

        // 재료가 필요한 생산 건물은 재료가 없으면 작업 중이 아님(애니/시민 출근 등).
        if (TryGetInputCost(def.id, s.level, out var inputGood, out int inputAmount))
        {
            var w = VillageWallet.Instance;
            if (w == null)
                return false;
            if (w.Get(inputGood) < inputAmount)
                return false;
        }

        return true;
    }

    /// <summary>
    /// 생산 저장이 최대치인지 계산할 수 있으면 true와 함께 반환합니다.
    /// 점유·카탈로그·레벨 조회 실패 시 false(호출부에서 ‘가득 여부 불명’으로 처리).
    /// </summary>
    public bool TryQueryProductionStorageFull(int slotId, out bool storageFull)
    {
        storageFull = false;
        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;

        long utc = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utc))
            return false;

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        int cap = Mathf.Max(1, lv.storageCapacity);
        EnsureSlotUpToDate(slotId);
        int stored = _stateBySlotId.TryGetValue(slotId, out var st) ? st.storedAmount : 0;
        storageFull = stored >= cap;
        return true;
    }

    /// <summary>
    /// 건물 Animator "작업 중" bool.
    /// 생산 상태가 Producing 이고 실제로 생산 타이머가 도는 경우에만 true 입니다.
    /// </summary>
    public bool GetAnimatorWorkBool(int slotId)
    {
        return IsSlotActivelyProducing(slotId);
    }

    /// <summary>현재 레벨 기준 최대 저장량. 알 수 없으면 0.</summary>
    public int GetStorageCapacity(int slotId)
    {
        var cat = VillageBuildingCatalog.Instance;
        if (cat == null)
            return 0;

        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return 0;
        if (!cat.TryGetById(s.buildingId, out var def) || def == null)
            return 0;
        if (!def.TryGetLevel(s.level, out var lv))
            return 0;
        return Mathf.Max(1, lv.storageCapacity);
    }

    /// <summary>
    /// UI용: 현재 저장량, 최대, 다음 생산까지 남은 시간(초).
    /// 저장이 가득이면 <paramref name="secondsUntilNext"/>는 의미 없고 <paramref name="isStorageFull"/>이 true.
    /// </summary>
    public bool TryGetProductionUi(int slotId, out int stored, out int capacity, out float intervalSeconds, out float secondsUntilNext, out bool isStorageFull)
    {
        stored = 0;
        capacity = 0;
        intervalSeconds = 0f;
        secondsUntilNext = 0f;
        isStorageFull = false;

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null)
            return false;

        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;
        long utcUi = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utcUi))
            return false;
        if (!cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        capacity = Mathf.Max(1, lv.storageCapacity);
        float baseInterval = Mathf.Max(0.1f, lv.produceIntervalSeconds);

        // UI 표시는 "실제 시간" 기준으로 맞춥니다.
        // accSeconds 는 EnsureSlotUpToDate에서 속도 배수(허기/특수건물)를 곱한 dt가 누적된 값이라
        // (baseInterval - accSeconds) 는 "배수 적용된 내부 시간"입니다.
        // 따라서 UI의 남은 초/주기는 배수로 나눠서 실시간으로 환산해야 합니다.
        float speedMult = 1f;
        var hunger = VillageHungerSystem.Instance;
        if (hunger != null && hunger.IsHungry)
            speedMult *= Mathf.Clamp(hungryProductionSpeedMultiplier, 0.01f, 1f);
        speedMult *= GetAuxProductionSpeedMultiplierForBuilding(def);
        if (speedMult <= 0.0001f)
            speedMult = 1f;

        intervalSeconds = baseInterval / speedMult;

        EnsureSlotUpToDate(slotId);
        if (!_stateBySlotId.TryGetValue(slotId, out var st))
            st = default;

        stored = Mathf.Clamp(st.storedAmount, 0, capacity);
        if (stored >= capacity)
        {
            isStorageFull = true;
            return true;
        }

        isStorageFull = false;
        float baseRemaining = Mathf.Max(0f, baseInterval - st.accSeconds);
        secondsUntilNext = baseRemaining / speedMult;
        return true;
    }

    /// <summary>저장이 가득 찰 때까지 필요한 실시간(벽시계) 초. 이미 가득이면 0.</summary>
    public bool TryGetWallSecondsUntilStorageFull(int slotId, out float wallSeconds)
    {
        wallSeconds = 0f;
        if (!TryGetProductionUi(slotId, out int stored, out int capacity, out float intervalSeconds, out float untilNext, out bool isStorageFull))
            return false;
        if (isStorageFull || stored >= capacity)
            return true;

        var occ = VillageSlotOccupancy.Instance;
        var cat = VillageBuildingCatalog.Instance;
        if (occ == null || cat == null || !occ.TryGetState(slotId, out var s))
            return false;
        if (!cat.TryGetById(s.buildingId, out var def) || def == null || !def.TryGetLevel(s.level, out var lv))
            return false;

        int perCycle = Mathf.Max(1, lv.produceAmountPerCycle);
        int remaining = capacity - stored;
        float total = Mathf.Max(0f, untilNext);
        int fromCurrent = Mathf.Min(perCycle, remaining);
        remaining -= fromCurrent;
        if (remaining <= 0)
        {
            wallSeconds = total;
            return true;
        }

        int cycles = Mathf.CeilToInt(remaining / (float)perCycle);
        wallSeconds = total + cycles * intervalSeconds;
        return true;
    }

    /// <summary>실시간 <paramref name="skipWallSeconds"/>만큼 생산 진행(광고 5분 단축 등).</summary>
    public bool TrySkipProductionWallSeconds(int slotId, float skipWallSeconds)
    {
        if (skipWallSeconds <= 0f)
            return false;

        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;
        long utc = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utc))
            return false;
        if (s.productionState != VillageSlotOccupancy.ProductionState.Producing)
            return false;
        if (IsAuxOccupiedBuilding(s.buildingId))
            return false;

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        EnsureSlotUpToDate(slotId);
        if (!_stateBySlotId.TryGetValue(slotId, out var st))
            return false;

        int cap = Mathf.Max(1, lv.storageCapacity);
        if (st.storedAmount >= cap)
            return false;

        float speedMult = 1f;
        var hunger = VillageHungerSystem.Instance;
        if (hunger != null && hunger.IsHungry)
            speedMult *= Mathf.Clamp(hungryProductionSpeedMultiplier, 0.01f, 1f);
        speedMult *= GetAuxProductionSpeedMultiplierForBuilding(def);
        if (speedMult <= 0.0001f)
            speedMult = 1f;

        float interval = Mathf.Max(0.1f, lv.produceIntervalSeconds);
        int perCycle = Mathf.Max(1, lv.produceAmountPerCycle);
        bool hasInput = TryGetInputCost(def.id, s.level, out var inputGood, out int inputAmount);

        st.accSeconds += skipWallSeconds * speedMult;
        st.lastUpdateTime = Time.time;

        while (st.accSeconds >= interval && st.storedAmount < cap)
        {
            st.accSeconds -= interval;
            int room = cap - st.storedAmount;
            if (room <= 0)
                break;

            if (hasInput)
            {
                var w = VillageWallet.Instance;
                if (w == null || w.Get(inputGood) < inputAmount)
                {
                    st.accSeconds += interval;
                    break;
                }

                if (!w.TrySpend(inputGood, inputAmount))
                {
                    st.accSeconds += interval;
                    break;
                }
            }

            int add = Mathf.Min(perCycle, room);
            st.storedAmount += add;
            if (st.storedAmount >= cap)
            {
                occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Stopped);
                break;
            }
        }

        _stateBySlotId[slotId] = st;
        UpdateWorkStateIfChanged(slotId, isWork: st.storedAmount < cap);
        VillageSaveSystem.RequestSave();
        return true;
    }

    /// <summary>저장량을 최대까지 채웁니다(골드 즉시 완료). 생산 중이면 종료 상태로 전환합니다.</summary>
    public bool TryFillProductionStorage(int slotId)
    {
        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;
        long utc = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utc))
            return false;
        if (s.productionState != VillageSlotOccupancy.ProductionState.Producing)
            return false;
        if (IsAuxOccupiedBuilding(s.buildingId))
            return false;

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        EnsureSlotUpToDate(slotId);
        if (!_stateBySlotId.TryGetValue(slotId, out var st))
            return false;

        int cap = Mathf.Max(1, lv.storageCapacity);
        if (st.storedAmount >= cap)
            return false;

        st.storedAmount = cap;
        st.accSeconds = 0f;
        st.lastUpdateTime = Time.time;
        _stateBySlotId[slotId] = st;
        occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Stopped);
        UpdateWorkStateIfChanged(slotId, isWork: false);
        VillageSaveSystem.RequestSave();
        return true;
    }

    /// <summary>
    /// 저장된 생산품을 수확합니다. 성공 시 storedAmount를 0으로 만들고, 수확량을 반환합니다.
    /// (재화 반영은 UI/상위 시스템에서 처리)
    /// </summary>
    public bool TryHarvest(int slotId, out VillageGoodType harvestedGood, out int harvestedAmount)
    {
        harvestedGood = VillageGoodType.Wood;
        harvestedAmount = 0;

        var occPre = VillageSlotOccupancy.Instance;
        if (occPre != null && occPre.TryGetState(slotId, out var preSt))
        {
            if (IsAuxOccupiedBuilding(preSt.buildingId))
                return false;
            long utc = VillageConstructionFinalizer.UtcNowSeconds();
            if (VillageSlotOccupancy.IsActivelyConstructing(preSt, utc))
                return false;
        }

        EnsureSlotUpToDate(slotId);
        if (!_stateBySlotId.TryGetValue(slotId, out var st))
            return false;
        if (st.storedAmount <= 0)
            return false;

        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return false;
        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return false;
        if (!def.TryGetLevel(s.level, out var lv))
            return false;

        // 생산 건물은 "저장 가득(생산 종료)" 상태에서만 수확을 허용합니다.
        // (생산 중/저장 미만일 때 수확 버튼은 시간 단축 UI로 동작)
        int cap = Mathf.Max(1, lv.storageCapacity);
        if (st.storedAmount < cap)
            return false;

        harvestedGood = def.producesGood;
        harvestedAmount = st.storedAmount;
        st.storedAmount = 0;
        st.accSeconds = 0f;
        st.lastUpdateTime = Time.time;
        _stateBySlotId[slotId] = st;
        // 수확 후: '가득참으로 인해 생산 종료'였던 슬롯은 다시 대기 상태로 돌려,
        // 버튼을 눌러야만 생산을 재개하도록 합니다.
        if (occ.TryGetState(slotId, out var occState) &&
            occState.productionState == VillageSlotOccupancy.ProductionState.Stopped)
            occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Waiting);

        UpdateWorkStateIfChanged(slotId, isWork: false);

        PlayerProgress.IncrementVillageHarvestSuccessCountAndSave();
        if (def.IsDreamTowerDreamShardProducer())
            PlayerProgress.AddLifeDreamTowerDreamShardsHarvestedAndSave(harvestedAmount);
        AuxQuestProgressSync.ApplyFromPlayerProgressState();

        return true;
    }

    /// <summary>
    /// 건물 애니메이션(isWork) 갱신 대상으로 등록합니다.
    /// 생산량 전체를 매 프레임 돌지 않고, 등록된 슬롯만 틱으로 업데이트합니다.
    /// (왼쪽 토지 확장 시 <see cref="VillageSlot.ComputeGlobalSlotId"/> 가 음수 ID를 쓰므로 음수 slotId 를 정상으로 봅니다.)
    /// </summary>
    public void RegisterWorkTracking(int slotId)
    {
        _workTrackedSlotIds.Add(slotId);

        // 첫 등록 시 즉시 한 번 동기화해서 애니가 늦게 따라오지 않게
        EnsureSlotUpToDate(slotId);
        bool isWork = IsSlotActivelyProducing(slotId);
        UpdateWorkStateIfChanged(slotId, isWork);
    }

    public void UnregisterWorkTracking(int slotId)
    {
        _workTrackedSlotIds.Remove(slotId);
    }

    System.Collections.IEnumerator CoWorkTick()
    {
        while (true)
        {
            if (_workTickWait == null)
                RebuildWorkTickWait();
            yield return _workTickWait;

            if (_workTrackedSlotIds.Count == 0)
                continue;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            float tickT0 = Time.realtimeSinceStartup;
            int processed = 0;
            int yieldedFrames = 0;
#endif
            // 등록된 슬롯만 업데이트(지연 계산)
            // HashSet 직접 순회는 순서가 불안정하므로 스냅샷으로 잡고, 프레임 분산 처리
            _workTrackedSnapshot.Clear();
            foreach (var id in _workTrackedSlotIds)
                _workTrackedSnapshot.Add(id);

            int budget = workTickMaxSlotsPerFrame;
            for (int i = 0; i < _workTrackedSnapshot.Count; i++)
            {
                int slotId = _workTrackedSnapshot[i];
                EnsureSlotUpToDate(slotId);
                bool isWork = IsSlotActivelyProducing(slotId);
                UpdateWorkStateIfChanged(slotId, isWork);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                processed++;
#endif

                if (budget > 0)
                {
                    budget--;
                    if (budget == 0 && i < _workTrackedSnapshot.Count - 1)
                    {
                        budget = workTickMaxSlotsPerFrame;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                        yieldedFrames++;
#endif
                        yield return null; // 프레임 분산
                    }
                }
            }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (enableWorkTickPerfLogs)
            {
                float ms = (Time.realtimeSinceStartup - tickT0) * 1000f;
                if (workTickPerfThresholdMs <= 0f || ms >= workTickPerfThresholdMs)
                    Debug.Log($"{LogTag} workTick {ms:0.00}ms processed={processed} yieldedFrames={yieldedFrames}", this);
            }
#endif
        }
    }

    void RebuildWorkTickWait()
    {
        float t = Mathf.Max(0.05f, workTickSeconds);
        _workTickWait = new WaitForSeconds(t);
    }

    void EnsureSlotUpToDate(int slotId)
    {
        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out var s))
            return;
        long utc = VillageConstructionFinalizer.UtcNowSeconds();
        if (VillageSlotOccupancy.IsActivelyConstructing(s, utc))
        {
            float nowTs = Time.time;
            if (_stateBySlotId.TryGetValue(slotId, out var pausedSt))
            {
                pausedSt.lastUpdateTime = nowTs;
                _stateBySlotId[slotId] = pausedSt;
            }
            UpdateWorkStateIfChanged(slotId, isWork: false);
            return;
        }
        if (IsAuxOccupiedBuilding(s.buildingId))
            return;
        if (s.productionState != VillageSlotOccupancy.ProductionState.Producing)
        {
            // 생산 대기/종료: 저장량은 유지, 타이머만 정지.
            float nowTs = Time.time;
            if (_stateBySlotId.TryGetValue(slotId, out var pausedSt))
                pausedSt.lastUpdateTime = nowTs;
            _stateBySlotId[slotId] = pausedSt;
            UpdateWorkStateIfChanged(slotId, isWork: false);
            return;
        }

        var cat = VillageBuildingCatalog.Instance;
        if (cat == null || !cat.TryGetById(s.buildingId, out var def) || def == null)
            return;
        if (!def.TryGetLevel(s.level, out var lv))
            return;

        int cap = Mathf.Max(1, lv.storageCapacity);
        float interval = Mathf.Max(0.1f, lv.produceIntervalSeconds);
        int perCycle = Mathf.Max(1, lv.produceAmountPerCycle);

        float now = Time.time;
        float dt = 0f;
        if (_stateBySlotId.TryGetValue(slotId, out var st))
        {
            dt = st.lastUpdateTime > 0f ? Mathf.Max(0f, now - st.lastUpdateTime) : 0f;
        }
        else
        {
            st = default;
            dt = 0f;
        }

        // 첫 계산은 타임스탬프만 찍고 종료(점프 생산 방지)
        if (st.lastUpdateTime <= 0f)
        {
            st.lastUpdateTime = now;
            st.storedAmount = Mathf.Clamp(st.storedAmount, 0, cap);
            _stateBySlotId[slotId] = st;
            // 첫 틱: 가득이면 수확 버블 등이 맞게 SlotWorkStateChanged(…, false)가 나가야 함
            UpdateWorkStateIfChanged(slotId, isWork: st.storedAmount < cap);
            return;
        }

        // 가득 찼으면 타임스탬프만 갱신
        st.storedAmount = Mathf.Clamp(st.storedAmount, 0, cap);
        if (st.storedAmount >= cap)
        {
            st.lastUpdateTime = now;
            _stateBySlotId[slotId] = st;
            UpdateWorkStateIfChanged(slotId, isWork: false);
            return;
        }

        // 재료가 필요한 생산 건물: 재료가 없으면 타이머 진행을 멈춥니다.
        // (accSeconds 는 유지해, 재료가 생기면 이어서 생산됩니다.)
        if (TryGetInputCost(def.id, s.level, out var inputGood, out int inputAmount))
        {
            var w = VillageWallet.Instance;
            if (w == null || w.Get(inputGood) < inputAmount)
            {
                st.lastUpdateTime = now;
                _stateBySlotId[slotId] = st;
                UpdateWorkStateIfChanged(slotId, isWork: false);
                return;
            }
        }

        var hunger = VillageHungerSystem.Instance;
        if (hunger != null && hunger.IsHungry)
            dt *= Mathf.Clamp(hungryProductionSpeedMultiplier, 0.01f, 1f);

        dt *= GetAuxProductionSpeedMultiplierForBuilding(def);

        if (dt <= 0.0001f)
        {
            st.lastUpdateTime = now;
            _stateBySlotId[slotId] = st;
            // EnsureWorkStateInitialized 는 기존 false 캐시를 true 로 못 바꿔 애니가 멈출 수 있음 → 정식 갱신
            UpdateWorkStateIfChanged(slotId, isWork: true);
            return;
        }

        UpdateWorkStateIfChanged(slotId, isWork: true);

        st.accSeconds += dt;
        while (st.accSeconds >= interval)
        {
            st.accSeconds -= interval;
            int room = cap - st.storedAmount;
            if (room <= 0)
                break;

            // 생산 1사이클이 실제로 발생할 때 재료를 소비합니다.
            if (TryGetInputCost(def.id, s.level, out inputGood, out inputAmount))
            {
                var w = VillageWallet.Instance;
                if (w == null || !w.TrySpend(inputGood, inputAmount))
                {
                    // 재료 부족: 이번 사이클은 생산하지 않고, 타이머는 직전 상태로 되돌려 대기합니다.
                    st.accSeconds += interval;
                    UpdateWorkStateIfChanged(slotId, isWork: false);
                    break;
                }
            }

            int add = Mathf.Min(perCycle, room);
            st.storedAmount += add;
            if (st.storedAmount >= cap)
            {
                // 최대 저장량 도달 → 생산 종료 상태로 전환
                occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Stopped);
                break;
            }
        }

        st.lastUpdateTime = now;
        _stateBySlotId[slotId] = st;

        if (st.storedAmount >= cap)
            UpdateWorkStateIfChanged(slotId, isWork: false);
    }

    /// <summary>베이커리 빵(저장 1칸)당 소비 밀. 레벨과 무관하게 고정.</summary>
    public const int BakeryWheatPerBread = 2;

    /// <summary>
    /// 베이커리 생산 시작 시 선지불 밀: (최대 저장량 − 현재 저장량) × <see cref="BakeryWheatPerBread"/>.
    /// 예) 저장 최대 2, 현재 0 → 밀 4개.
    /// </summary>
    public static bool TryGetBakeryProduceStartCost(int storageCapacity, int storedAmount, out VillageGoodType good, out int totalWheat)
    {
        good = VillageGoodType.Wheat;
        totalWheat = 0;
        int cap = Mathf.Max(1, storageCapacity);
        int stored = Mathf.Max(0, storedAmount);
        int unitsToFill = Mathf.Max(0, cap - stored);
        if (unitsToFill <= 0)
            return false;
        totalWheat = BakeryWheatPerBread * unitsToFill;
        return totalWheat > 0;
    }

    static bool TryGetInputCost(string buildingId, int level, out VillageGoodType good, out int amountPerCycle)
    {
        good = VillageGoodType.Wood;
        amountPerCycle = 0;
        if (string.IsNullOrEmpty(buildingId))
            return false;

        // 베이커리(bakery)는 생산 시작 시 선지불 — 사이클 재료 소비 없음.
        return false;
    }

    static bool IsAuxOccupiedBuilding(string buildingId)
    {
        if (string.IsNullOrEmpty(buildingId))
            return false;
        var auxCat = VillageAuxBuildingCatalog.Instance;
        return auxCat != null && auxCat.TryGetById(buildingId, out _);
    }

    /// <summary>
    /// 특수건물 생산 배율. 꿈타워 꿈조각 생산에는 <see cref="VillageAuxBuildingRuntime.GetDreamTowerDreamShardProductionSpeedMultiplier"/> 만 적용하고,
    /// 전역 생산 배율은 곱하지 않습니다.
    /// </summary>
    static float GetAuxProductionSpeedMultiplierForBuilding(BuildingDef def)
    {
        var aux = VillageAuxBuildingRuntime.Instance;
        if (aux == null)
            return 1f;

        bool dreamTowerDreamShard =
            def != null && def.IsDreamTowerDreamShardProducer();
        if (dreamTowerDreamShard)
            return Mathf.Clamp(aux.GetDreamTowerDreamShardProductionSpeedMultiplier(), 0.01f, 100f);

        return Mathf.Clamp(aux.GetGlobalProductionSpeedMultiplier(), 0.01f, 100f);
    }

    void OnSlotReleased(int slotId)
    {
        _stateBySlotId.Remove(slotId);
        _lastWorkBySlotId.Remove(slotId);
        _workTrackedSlotIds.Remove(slotId);
    }

    void OnSlotOccupied(int slotId, VillageSlotOccupancy.SlotState st)
    {
        if (IsAuxOccupiedBuilding(st.buildingId))
        {
            _stateBySlotId.Remove(slotId);
            _lastWorkBySlotId.Remove(slotId);
            _workTrackedSlotIds.Remove(slotId);
            return;
        }

        // 생산 진행/가득참 전환/버블 갱신이 UI 조회 없이도 흘러가려면 틱에서 업데이트되어야 합니다.
        // 일부 건물은 시민/애니 트래킹이 없을 수 있으므로 점유 시점에 기본 등록합니다.
        RegisterWorkTracking(slotId);
    }

    void OnOccupancyRebuilt()
    {
        // load/import 직후: state는 save에서 복원되므로 유지, work 캐시는 초기화
        _lastWorkBySlotId.Clear();
        var occ = VillageSlotOccupancy.Instance;
        _workTrackedSlotIds.RemoveWhere(id => occ == null || !occ.IsOccupied(id));

        // 로드 직후에도 생산 진행이 멈추지 않게, 점유 슬롯은 기본 트래킹에 포함합니다. (특수건물 슬롯 제외)
        if (occ != null)
        {
            occ.ForEachOccupiedSlot((slotId, st) =>
            {
                if (!IsAuxOccupiedBuilding(st.buildingId))
                    _workTrackedSlotIds.Add(slotId);
            });
        }
    }

    void OnSlotLevelChanged(int slotId, VillageSlotOccupancy.SlotState st)
    {
        if (IsAuxOccupiedBuilding(st.buildingId))
            return;

        // 생산 중·저장 가득(Stopped) 상태에서 업그레이드 시 수확 불가 버그 방지: 초기(대기·0)로 되돌림.
        if (st.productionState == VillageSlotOccupancy.ProductionState.Producing ||
            st.productionState == VillageSlotOccupancy.ProductionState.Stopped)
        {
            ResetSlotProductionToInitialState(slotId);
            return;
        }

        // 그 외(대기·저장 일부 등): cap/interval 변경만 반영 — 타임스탬프 갱신으로 점프 생산 방지
        if (_stateBySlotId.TryGetValue(slotId, out var prodSt))
        {
            prodSt.lastUpdateTime = Time.time;
            _stateBySlotId[slotId] = prodSt;
        }
    }

    /// <summary>
    /// 업그레이드 등으로 생산을 끊을 때: 저장량·누적 시간 제거, <see cref="VillageSlotOccupancy.ProductionState.Waiting"/>.
    /// </summary>
    public void ResetSlotProductionToInitialState(int slotId)
    {
        var occ = VillageSlotOccupancy.Instance;
        if (occ == null || !occ.TryGetState(slotId, out _))
            return;

        _stateBySlotId[slotId] = new SlotProductionState
        {
            storedAmount = 0,
            accSeconds = 0f,
            lastUpdateTime = Time.time
        };

        occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Waiting);
        UpdateWorkStateIfChanged(slotId, isWork: false);
        VillageSaveSystem.RequestSave();
    }

    void OnHungerChanged(bool _)
    {
        // 배고픔 전환 시점에 등록된 슬롯만 한 번 정산해서 이후 dt 스케일 오차를 줄임
        foreach (var slotId in _workTrackedSlotIds)
            EnsureSlotUpToDate(slotId);
    }

    void UpdateWorkStateIfChanged(int slotId, bool isWork)
    {
        if (!_lastWorkBySlotId.TryGetValue(slotId, out bool last))
        {
            _lastWorkBySlotId[slotId] = isWork;
            // 첫 캐시도 리스너(건물 애니 등)가 동일하게 맞추도록 항상 알림 (옛날엔 true 일 때 생략해 isWork 가 안 켜질 수 있음)
            SlotWorkStateChanged?.Invoke(slotId, isWork);
            return;
        }

        if (last == isWork)
            return;

        _lastWorkBySlotId[slotId] = isWork;
        SlotWorkStateChanged?.Invoke(slotId, isWork);
    }

    /// <summary>저장용: 슬롯별 생산 상태를 DTO 리스트로 내보냅니다.</summary>
    public void ExportProductionSlots(List<VillageSaveData.ProductionSlotData> dst)
    {
        if (dst == null)
            return;
        dst.Clear();
        foreach (var kv in _stateBySlotId)
        {
            dst.Add(new VillageSaveData.ProductionSlotData
            {
                slotId = kv.Key,
                storedAmount = kv.Value.storedAmount,
                accSeconds = kv.Value.accSeconds
            });
        }
    }

    /// <summary>로드용: 생산 상태를 DTO로부터 통째로 교체합니다(점유되지 않은 슬롯은 이후 Update에서 prune됩니다).</summary>
    public void ImportProductionSlots(IReadOnlyList<VillageSaveData.ProductionSlotData> src)
    {
        _stateBySlotId.Clear();
        if (src == null)
            return;
        for (int i = 0; i < src.Count; i++)
        {
            var s = src[i];
            if (s == null)
                continue;
            _stateBySlotId[s.slotId] = new SlotProductionState
            {
                storedAmount = Mathf.Max(0, s.storedAmount),
                accSeconds = Mathf.Max(0f, s.accSeconds)
            };
        }
    }

    /// <summary>
    /// 로드 직후 오프라인 진행분(초)을 한 번 반영합니다. 생산 규칙은 현재 Occupancy + BuildingDef 레벨 데이터로 계산합니다.
    /// </summary>
    public void ApplyOfflineProgressSeconds(double elapsedSeconds)
    {
        if (elapsedSeconds <= 0.0001)
            return;

        var occ = VillageSlotOccupancy.Instance;
        if (occ == null)
            return;
        var cat = VillageBuildingCatalog.Instance;
        if (cat == null)
            return;

        float elapsed = (float)elapsedSeconds;

        occ.ForEachOccupiedSlot((slotId, slotState) =>
        {
            if (slotState.productionState != VillageSlotOccupancy.ProductionState.Producing)
                return;
            if (!cat.TryGetById(slotState.buildingId, out var def) || def == null)
                return;
            if (!def.TryGetLevel(slotState.level, out var lv))
                return;

            int cap = Mathf.Max(1, lv.storageCapacity);
            float interval = Mathf.Max(0.1f, lv.produceIntervalSeconds);
            int perCycle = Mathf.Max(1, lv.produceAmountPerCycle);

            if (!_stateBySlotId.TryGetValue(slotId, out var st))
                st = default;

            st.storedAmount = Mathf.Clamp(st.storedAmount, 0, cap);
            if (st.storedAmount >= cap)
            {
                _stateBySlotId[slotId] = st;
                return;
            }

            float addSeconds = elapsed * GetAuxProductionSpeedMultiplierForBuilding(def);
            float total = Mathf.Max(0f, st.accSeconds) + addSeconds;
            int cycles = (int)(total / interval);
            float rem = total - cycles * interval;

            if (cycles > 0)
            {
                int room = cap - st.storedAmount;
                if (room > 0)
                {
                    // 재료가 필요한 건물은 오프라인 진행분도 현재 지갑에서 재료를 차감하며 반영합니다.
                    if (TryGetInputCost(def.id, slotState.level, out var inputGood, out int inputAmount))
                    {
                        var w = VillageWallet.Instance;
                        if (w != null)
                        {
                            int maxByRoom = Mathf.CeilToInt(room / (float)perCycle);
                            int canCycles = Mathf.Min(cycles, maxByRoom);
                            for (int c = 0; c < canCycles; c++)
                            {
                                if (!w.TrySpend(inputGood, inputAmount))
                                    break;
                                int add = Mathf.Min(perCycle, cap - st.storedAmount);
                                st.storedAmount += add;
                                if (st.storedAmount >= cap)
                                {
                                    occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Stopped);
                                    break;
                                }
                            }
                        }
                    }
                    else
                    {
                        int add = cycles * perCycle;
                        if (add > room)
                            add = room;
                        st.storedAmount += add;
                        if (st.storedAmount >= cap)
                            occ.TrySetProductionState(slotId, VillageSlotOccupancy.ProductionState.Stopped);
                    }
                }
            }

            // 가득 찼으면 타이머는 의미가 없으므로 0으로 정리
            st.accSeconds = st.storedAmount >= cap ? 0f : rem;
            _stateBySlotId[slotId] = st;
        });
    }
}
