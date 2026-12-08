using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 전역 <see cref="VillageSlot.SlotId"/> 기준으로 어떤 슬롯에 어떤 건물이 올라가 있는지 관리합니다.
/// 비어 있음 = 맵에 해당 slotId 키가 없음.
/// </summary>
public class VillageSlotOccupancy : MonoBehaviour
{
    public enum ProductionState
    {
        Waiting = 0,
        Producing = 1,
        Stopped = 2,
    }

    public struct SlotState
    {
        public string buildingId;
        public int level;
        /// <summary>같은 buildingId를 몇 번째로 지었는지(1부터). count 기반 비용/밸런스에 사용.</summary>
        public int ordinal;
        /// <summary>생산 상태(대기/생산중/종료).</summary>
        public ProductionState productionState;

        /// <summary>건설 완료 예정 시각(UTC Unix 초). 0이면 건설 타이머 없음.</summary>
        public long constructionCompleteUtc;
        /// <summary>건설이 끝난 뒤 적용할 목표 레벨. 업그레이드 중에는 <see cref="level"/>보다 클 수 있습니다.</summary>
        public int constructionTargetLevel;
    }

    static VillageSlotOccupancy _instance;

    /// <summary>씬에 <see cref="VillageSlotOccupancy"/>가 하나일 때 다른 스크립트에서 접근.</summary>
    public static VillageSlotOccupancy Instance => _instance;

    readonly Dictionary<int, SlotState> _stateBySlotId = new();

    [SerializeField, Tooltip("건설 만료 검사 주기(초).")]
    float constructionPollSeconds = 0.5f;
    float _constructionPollAcc;

    public static event Action<int, SlotState> OnSlotOccupied;
    public static event Action<int> OnSlotReleased;
    public static event Action<int, SlotState> OnSlotLevelChanged;
    public static event Action<int, ProductionState> OnSlotProductionStateChanged;
    public static event Action OnOccupancyRebuilt;

    void Awake()
    {
        _instance = this;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void Update()
    {
        float step = Mathf.Max(0.1f, constructionPollSeconds);
        _constructionPollAcc += Time.unscaledDeltaTime;
        if (_constructionPollAcc < step)
            return;
        _constructionPollAcc = 0f;
        VillageConstructionFinalizer.ProcessAllDue();
    }

    /// <summary>UTC 기준으로 아직 건설 타이머가 남아 있으면 true.</summary>
    public static bool IsActivelyConstructing(in SlotState s, long utcNow) =>
        s.constructionCompleteUtc > 0 && utcNow < s.constructionCompleteUtc;

    /// <summary>건설 종료 시각이 지났는데 아직 최종화되지 않은 상태면 true.</summary>
    public static bool IsConstructionOverdue(in SlotState s, long utcNow) =>
        s.constructionCompleteUtc > 0 && utcNow >= s.constructionCompleteUtc;

    public bool IsSlotActivelyConstructing(int slotId, long utcNow) =>
        TryGetState(slotId, out var st) && IsActivelyConstructing(st, utcNow);

    /// <summary>점유 직후 건설 타이머를 시작합니다.</summary>
    public bool TryStartConstruction(int slotId, int targetLevel, long completeUtc)
    {
        if (!_stateBySlotId.TryGetValue(slotId, out var state))
            return false;
        state.constructionTargetLevel = Mathf.Max(1, targetLevel);
        state.constructionCompleteUtc = completeUtc;
        _stateBySlotId[slotId] = state;
        return true;
    }

    /// <summary>건설 타이머 필드를 제거합니다.</summary>
    public bool TryClearConstruction(int slotId)
    {
        if (!_stateBySlotId.TryGetValue(slotId, out var state))
            return false;
        state.constructionCompleteUtc = 0;
        state.constructionTargetLevel = Mathf.Max(1, state.level);
        _stateBySlotId[slotId] = state;
        return true;
    }

    /// <summary>진행 중인 건설·업그레이드 타이머를 <paramref name="reduceSeconds"/>만큼 단축합니다. 만료 시 즉시 완료 처리합니다.</summary>
    public bool TryReduceConstructionSeconds(int slotId, int reduceSeconds)
    {
        if (reduceSeconds <= 0)
            return false;
        if (!_stateBySlotId.TryGetValue(slotId, out var state))
            return false;
        long now = VillageConstructionFinalizer.UtcNowSeconds();
        if (!IsActivelyConstructing(state, now))
            return false;

        long newComplete = state.constructionCompleteUtc - reduceSeconds;
        if (newComplete < now)
            newComplete = now;
        state.constructionCompleteUtc = newComplete;
        _stateBySlotId[slotId] = state;
        VillageSaveSystem.RequestSave();

        if (IsConstructionOverdue(state, now))
            VillageConstructionFinalizer.ProcessAllDue();
        return true;
    }

    public bool IsOccupied(int slotId) => _stateBySlotId.ContainsKey(slotId);

    /// <summary>비어 있는 슬롯이면 점유하고 true. 이미 점유 중이면 false.</summary>
    /// <param name="notifyPopulationChange">
    /// false면 인구 UI 갱신을 생략합니다. 하우스 신규 건설처럼 직후 <see cref="TryStartConstruction"/> 이 이어질 때
    /// 점유만 된 순간(건설 타이머 미시작) 인구가 잠깐 +1로 잡히는 것을 막습니다.
    /// </param>
    public bool TryOccupy(int slotId, string buildingId, int level = 1, bool notifyPopulationChange = true)
    {
        if (string.IsNullOrEmpty(buildingId))
            return false;
        if (_stateBySlotId.ContainsKey(slotId))
            return false;
        int ord = GetNextOrdinal(buildingId);
        var st = new SlotState
        {
            buildingId = buildingId,
            level = Mathf.Max(1, level),
            ordinal = ord,
            productionState = ProductionState.Waiting,
            constructionCompleteUtc = 0,
            constructionTargetLevel = Mathf.Max(1, level)
        };
        _stateBySlotId[slotId] = st;
        if (notifyPopulationChange)
            NotifyPopulationIfNeeded();
        OnSlotOccupied?.Invoke(slotId, st);
        return true;
    }

    /// <summary>점유 시 ordinal을 직접 지정할 때 사용(로드/특수 처리).</summary>
    public bool TryOccupyWithOrdinal(int slotId, string buildingId, int level, int ordinal, bool notifyPopulationChange = true)
    {
        if (string.IsNullOrEmpty(buildingId))
            return false;
        if (_stateBySlotId.ContainsKey(slotId))
            return false;
        int lv = Mathf.Max(1, level);
        var st = new SlotState
        {
            buildingId = buildingId,
            level = lv,
            ordinal = Mathf.Max(1, ordinal),
            productionState = ProductionState.Waiting,
            constructionCompleteUtc = 0,
            constructionTargetLevel = lv
        };
        _stateBySlotId[slotId] = st;
        if (notifyPopulationChange)
            NotifyPopulationIfNeeded();
        OnSlotOccupied?.Invoke(slotId, st);
        return true;
    }

    /// <summary>해당 슬롯 점유 해제. 성공 시 true.</summary>
    public bool TryRelease(int slotId)
    {
        if (!_stateBySlotId.Remove(slotId))
            return false;
        NotifyPopulationIfNeeded();
        OnSlotReleased?.Invoke(slotId);
        return true;
    }

    public bool TryGetState(int slotId, out SlotState state) =>
        _stateBySlotId.TryGetValue(slotId, out state);

    /// <summary>점유 중인 슬롯 전부 순회 (생산 틱 등).</summary>
    public void ForEachOccupiedSlot(Action<int, SlotState> visitor)
    {
        if (visitor == null)
            return;
        // 순회 중에 productionState 변경 등으로 딕셔너리가 수정될 수 있으므로 스냅샷 기반으로 순회합니다.
        // (예: 오프라인 진행 계산 중 TrySetProductionState 호출)
        var snapshot = new List<KeyValuePair<int, SlotState>>(_stateBySlotId);
        for (int i = 0; i < snapshot.Count; i++)
        {
            var kv = snapshot[i];
            visitor(kv.Key, kv.Value);
        }
    }

    public bool TrySetLevel(int slotId, int level)
    {
        if (!_stateBySlotId.TryGetValue(slotId, out var state))
            return false;
        state.level = Mathf.Max(1, level);
        _stateBySlotId[slotId] = state;
        NotifyPopulationIfNeeded();
        OnSlotLevelChanged?.Invoke(slotId, state);
        return true;
    }

    public bool TrySetProductionState(int slotId, ProductionState nextState)
    {
        if (!_stateBySlotId.TryGetValue(slotId, out var st))
            return false;
        if (st.productionState == nextState)
            return true;
        st.productionState = nextState;
        _stateBySlotId[slotId] = st;
        OnSlotProductionStateChanged?.Invoke(slotId, nextState);
        // 생산 런타임/시민 출근/애니 등은 다음 틱에서 IsSlotActivelyProducing을 통해 동기화됩니다.
        return true;
    }

    public void ForceSetAllProductionState(ProductionState state)
    {
        var keys = new List<int>(_stateBySlotId.Keys);
        for (int i = 0; i < keys.Count; i++)
        {
            int slotId = keys[i];
            var st = _stateBySlotId[slotId];
            st.productionState = state;
            _stateBySlotId[slotId] = st;
        }
    }

    /// <summary>해당 buildingId의 다음 ordinal(1부터)을 계산합니다.</summary>
    public int GetNextOrdinal(string buildingId)
    {
        if (string.IsNullOrEmpty(buildingId))
            return 1;
        int max = 0;
        foreach (var kv in _stateBySlotId)
        {
            if (kv.Value.buildingId == buildingId)
                max = Mathf.Max(max, kv.Value.ordinal);
        }
        return max + 1;
    }

    /// <summary>저장용: 점유 상태를 DTO 리스트로 내보냅니다.</summary>
    public void ExportOccupiedSlots(List<VillageSaveData.OccupiedSlotData> dst)
    {
        if (dst == null)
            return;
        dst.Clear();
        foreach (var kv in _stateBySlotId)
        {
            dst.Add(new VillageSaveData.OccupiedSlotData
            {
                slotId = kv.Key,
                buildingId = kv.Value.buildingId,
                level = kv.Value.level,
                ordinal = kv.Value.ordinal,
                productionEnabled = kv.Value.productionState == ProductionState.Producing,
                productionState = (int)kv.Value.productionState,
                constructionCompleteUtc = kv.Value.constructionCompleteUtc,
                constructionTargetLevel = kv.Value.constructionTargetLevel
            });
        }
    }

    /// <summary>로드용: 점유 상태를 DTO로부터 통째로 교체합니다.</summary>
    public void ImportOccupiedSlots(IReadOnlyList<VillageSaveData.OccupiedSlotData> src)
    {
        _stateBySlotId.Clear();
        if (src == null)
            return;
        bool hasMissingOrdinal = false;
        for (int i = 0; i < src.Count; i++)
        {
            var s = src[i];
            if (s == null || s.slotId == 0 && string.IsNullOrEmpty(s.buildingId))
                continue;
            if (string.IsNullOrEmpty(s.buildingId))
                continue;
            int ord = s.ordinal;
            if (ord <= 0)
            {
                hasMissingOrdinal = true;
                ord = 0;
            }
            // v7 이전에는 productionState가 없었고 productionEnabled만 있었습니다.
            ProductionState pstate = (ProductionState)Mathf.Clamp(s.productionState, 0, 2);
            if (s.productionState == 0 && s.productionEnabled)
                pstate = ProductionState.Producing;
            else if (s.productionState == 0 && !s.productionEnabled)
                pstate = ProductionState.Waiting;

            int loadedLevel = Mathf.Max(1, s.level);
            int tgt = s.constructionTargetLevel > 0 ? s.constructionTargetLevel : loadedLevel;
            _stateBySlotId[s.slotId] = new SlotState
            {
                buildingId = s.buildingId,
                level = loadedLevel,
                ordinal = ord,
                productionState = pstate,
                constructionCompleteUtc = s.constructionCompleteUtc,
                constructionTargetLevel = tgt
            };
        }

        // 구 버전 세이브(ordinal 없음) 대응: slotId 오름차순으로 ordinal 부여
        if (hasMissingOrdinal)
            RecomputeOrdinalsForMissing();

        NotifyPopulationIfNeeded();
        OnOccupancyRebuilt?.Invoke();
    }

    void RecomputeOrdinalsForMissing()
    {
        var byBuilding = new Dictionary<string, int>();
        var keys = new List<int>(_stateBySlotId.Keys);
        keys.Sort();
        for (int i = 0; i < keys.Count; i++)
        {
            int slotId = keys[i];
            var st = _stateBySlotId[slotId];
            if (string.IsNullOrEmpty(st.buildingId))
                continue;
            if (st.ordinal > 0)
            {
                if (!byBuilding.TryGetValue(st.buildingId, out int cur) || st.ordinal > cur)
                    byBuilding[st.buildingId] = st.ordinal;
                continue;
            }

            byBuilding.TryGetValue(st.buildingId, out int max);
            max++;
            byBuilding[st.buildingId] = max;
            st.ordinal = max;
            _stateBySlotId[slotId] = st;
        }
    }

    static void NotifyPopulationIfNeeded()
    {
        var pop = VillagePopulation.Instance;
        if (pop != null)
            pop.NotifyPopulationMayHaveChanged();
    }

#if UNITY_EDITOR
    [ContextMenu("Debug/Clear All Occupancy")]
    void DebugClearAll()
    {
        _stateBySlotId.Clear();
        NotifyPopulationIfNeeded();
    }
#endif
}
