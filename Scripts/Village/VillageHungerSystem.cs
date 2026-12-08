using System;
using UnityEngine;

/// <summary>
/// 전역 배고픔 시스템.
/// 매일 08:00, 12:00, 18:00에 총 인구수만큼 빵을 소비하고,
/// 빵이 부족하면 마을 전체가 배고픔 상태가 됩니다.
/// </summary>
[DefaultExecutionOrder(-20)]
[DisallowMultipleComponent]
public class VillageHungerSystem : MonoBehaviour
{
    const string LogTag = "[VillageHunger]";

    static VillageHungerSystem _instance;
    public static VillageHungerSystem Instance => _instance;

    public static event Action<bool> OnHungerChanged;

    [Header("스케줄(로컬 시간)")]
    [SerializeField] int[] mealHours = new[] { 8, 12, 18 };

    [Header("디버그")]
    [SerializeField] bool enableDebugHotkey = false;
    [SerializeField] KeyCode debugConsumeKey = KeyCode.V;

    [Header("디버그/성능 로그")]
    [Tooltip("5초 체크 루프 실행 시점/소요시간 로그를 출력합니다. (에디터/개발 빌드에서만 동작)")]
    [SerializeField] bool enablePerfLogs;
    [Tooltip("소요시간이 이 값(ms) 이상일 때만 로그를 출력합니다. (0이면 항상 출력)")]
    [SerializeField] float perfLogThresholdMs = 0f;

    [Header("상태")]
    [SerializeField] bool isHungry;

    public bool IsHungry => isHungry;
    public long LastProcessedKey => _lastProcessedKey;

    /// <summary>다음 식사(빵 소비)까지 남은 시간(초). 스케줄을 계산할 수 없으면 0.</summary>
    public double SecondsUntilNextMeal
    {
        get
        {
            if (!TryGetNextMealTime(out var next))
                return 0d;
            return Math.Max(0d, (next - DateTime.Now).TotalSeconds);
        }
    }

    /// <summary>다음 식사 때 소비해야 하는 빵 개수(현재 인구 기반).</summary>
    public int GetNextMealBreadNeed()
    {
        var pop = VillagePopulation.Instance;
        int population = pop != null ? Mathf.Max(0, pop.GetTotalPopulation()) : 0;
        return ComputeBreadNeedFromPopulation(population);
    }

    static int ComputeBreadNeedFromPopulation(int population)
    {
        if (population <= 0)
            return 0;

        int need = population;
        var aux = VillageAuxBuildingRuntime.Instance;
        if (aux != null)
        {
            int baseNeed = population;
            int stepSave = Mathf.Min(aux.ComputeHungerBreadPopulationStepSavePerMeal(population), Mathf.Max(0, baseNeed - 1));
            need = Mathf.Max(1, baseNeed - stepSave);
        }
        return need;
    }

    const float CheckIntervalSeconds = 5f;

    long _lastProcessedKey;

    WaitForSeconds _checkWait;
    Coroutine _checkRoutine;

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        _lastProcessedKey = 0;
        isHungry = false;
        _checkWait = new WaitForSeconds(CheckIntervalSeconds);
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void Start()
    {
        CatchUpMissedMeals();
        _checkRoutine = StartCoroutine(CoPeriodicCheck());
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    void Update()
    {
        if (enableDebugHotkey && Input.GetKeyDown(debugConsumeKey))
            DebugConsumeOnce();
    }
#endif

    void CatchUpMissedMeals()
    {
        var pop = VillagePopulation.Instance;
        var wallet = VillageWallet.Instance;
        if (pop == null || wallet == null)
            return;

        int[] hours = mealHours != null && mealHours.Length > 0 ? mealHours : new[] { 8, 12, 18 };

        long initialProcessedKey = _lastProcessedKey;
        long lastProcessed = _lastProcessedKey;

        // lastProcessed format: yyyyMMddHH (e.g., 2026042408)
        DateTime now = DateTime.Now;

        // 오늘 + 어제까지(세이브 갭 대비)만 캐치업: 너무 오래된 경우는 현재 시점 기준으로만 처리
        for (int daysBack = 1; daysBack >= 0; daysBack--)
        {
            DateTime day = now.Date.AddDays(-daysBack);
            for (int i = 0; i < hours.Length; i++)
            {
                int h = Mathf.Clamp(hours[i], 0, 23);
                DateTime t = new DateTime(day.Year, day.Month, day.Day, h, 0, 0);
                if (t > now)
                    continue;

                long key = ToKey(t);
                if (key <= lastProcessed)
                    continue;

                ProcessMeal(pop, wallet);
                lastProcessed = key;
            }
        }

        _lastProcessedKey = lastProcessed;
        if (_lastProcessedKey != initialProcessedKey)
            VillageSaveSystem.RequestSave();
    }

    static long ToKey(DateTime t) =>
        (long)t.Year * 1000000L + (long)t.Month * 10000L + (long)t.Day * 100L + (long)t.Hour;

    bool TryGetNextMealTime(out DateTime nextMeal)
    {
        nextMeal = default;
        int[] hours = mealHours != null && mealHours.Length > 0 ? mealHours : new[] { 8, 12, 18 };
        DateTime now = DateTime.Now;

        // 오늘 남은 식사 중 가장 빠른 것
        for (int i = 0; i < hours.Length; i++)
        {
            int h = Mathf.Clamp(hours[i], 0, 23);
            DateTime t = new DateTime(now.Year, now.Month, now.Day, h, 0, 0);
            if (t <= now)
                continue;
            long key = ToKey(t);
            if (key <= _lastProcessedKey)
                continue;
            nextMeal = t;
            return true;
        }

        // 오늘은 다 지났으면 내일 첫 식사
        DateTime tomorrow = now.Date.AddDays(1);
        int earliest = 24;
        for (int i = 0; i < hours.Length; i++)
            earliest = Mathf.Min(earliest, Mathf.Clamp(hours[i], 0, 23));
        earliest = Mathf.Clamp(earliest, 0, 23);
        nextMeal = new DateTime(tomorrow.Year, tomorrow.Month, tomorrow.Day, earliest, 0, 0);
        return true;
    }

    void ProcessMeal(VillagePopulation pop, VillageWallet wallet)
    {
        int population = Mathf.Max(0, pop.GetTotalPopulation());
        int need = ComputeBreadNeedFromPopulation(population);
        if (need <= 0)
        {
            SetHungry(false);
            return;
        }

        if (wallet.TrySpend(VillageGoodType.bread, need))
        {
            SetHungry(false);
            PlayerProgress.IncrementLifeVillageBreadFeedSuccessCountAndSave();
        }
        else
        {
            SetHungry(true);
        }
    }

    /// <summary>현재 지갑 빵으로 <see cref="TryEatNow"/> 식사가 가능한지(필요량 이상 보유).</summary>
    public bool HasEnoughBreadToEatNow()
    {
        var wallet = VillageWallet.Instance;
        if (wallet == null)
            return false;

        int need = GetNextMealBreadNeed();
        if (need <= 0)
            return true;

        return wallet.Get(VillageGoodType.bread) >= need;
    }

    /// <summary>
    /// 보상형 광고 시청 후 배고픔 해제. 빵은 소모하지 않습니다.
    /// </summary>
    public bool TryClearHungryFromRewardedAd()
    {
        if (!isHungry)
            return false;

        SetHungry(false);
        VillageSaveSystem.RequestSave();
        return true;
    }

    /// <summary>
    /// 버튼 등으로 "지금 먹기"를 눌렀을 때 호출.
    /// 빵이 충분하면 즉시 소비하고 배고픔을 해제합니다. (부분 소모는 하지 않습니다.)
    /// </summary>
    public bool TryEatNow()
    {
        var pop = VillagePopulation.Instance;
        var wallet = VillageWallet.Instance;
        if (pop == null || wallet == null)
            return false;

        int population = Mathf.Max(0, pop.GetTotalPopulation());
        int need = ComputeBreadNeedFromPopulation(population);
        if (need <= 0)
        {
            SetHungry(false);
            VillageSaveSystem.RequestSave();
            return true;
        }

        if (!wallet.TrySpend(VillageGoodType.bread, need))
            return false;

        SetHungry(false);
        PlayerProgress.IncrementLifeVillageBreadFeedSuccessCountAndSave();
        VillageSaveSystem.RequestSave();
        return true;
    }

    void DebugConsumeOnce()
    {
        var pop = VillagePopulation.Instance;
        var wallet = VillageWallet.Instance;
        if (pop == null || wallet == null)
            return;

        ProcessMeal(pop, wallet);
        VillageSaveSystem.RequestSave();
    }

    void SetHungry(bool hungry)
    {
        if (isHungry == hungry)
            return;
        isHungry = hungry;
        OnHungerChanged?.Invoke(isHungry);
    }

    System.Collections.IEnumerator CoPeriodicCheck()
    {
        while (true)
        {
            yield return _checkWait;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            long beforeKey = _lastProcessedKey;
            float t0 = Time.realtimeSinceStartup;
#endif
            CatchUpMissedMeals();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (enablePerfLogs)
            {
                float ms = (Time.realtimeSinceStartup - t0) * 1000f;
                if (perfLogThresholdMs <= 0f || ms >= perfLogThresholdMs)
                {
                    Debug.Log(
                        $"{LogTag} 5s tick ran: {ms:0.00}ms " +
                        $"lastProcessed {beforeKey} -> {_lastProcessedKey} hungry={isHungry}",
                        this);
                }
            }
#endif
        }
    }

    public void ExportTo(VillageSaveData.HungerData dst)
    {
        if (dst == null)
            return;
        dst.isHungry = isHungry;
        dst.lastProcessedKey = _lastProcessedKey;
    }

    public void ImportFrom(VillageSaveData.HungerData src)
    {
        if (src == null)
            return;
        _lastProcessedKey = src.lastProcessedKey;
        bool before = isHungry;
        isHungry = src.isHungry;
        if (before != isHungry)
            OnHungerChanged?.Invoke(isHungry);

        // 로드 직후 현재 시각까지 캐치업(지갑/인구 로드된 뒤 호출된다는 전제)
        CatchUpMissedMeals();
    }
}
