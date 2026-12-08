using System;
using System.IO;
using UnityEngine;

/// <summary>
/// 마을 저장/불러오기. 통합 세이브 파일의 village 섹션을 사용합니다.
/// </summary>
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
public class VillageSaveSystem : MonoBehaviour
{
    public const int CurrentSaveVersion = 9;
    public const int DefaultStartingMoney = 500;
    public const int DefaultStartingWood = 10;
    public const int DefaultStartingWheat = 0;
    public const int DefaultStartingBread = 18;
    public const int DefaultStartingGems = 12;

    static VillageSaveSystem _instance;
    static bool _pendingStartingWalletDefaults;
    /// <summary>로드·신규 마을 준비 전 디스크 저장 차단( bool 1회 검사만 사용).</summary>
    static bool _persistUnlocked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        _instance = null;
        _pendingStartingWalletDefaults = false;
        _persistUnlocked = false;
    }

    /// <summary>씬에 하나 두는 전제. 없으면 <see cref="RequestSave"/> 는 무시됩니다.</summary>
    public static VillageSaveSystem Instance => _instance;

    [SerializeField] bool autoLoadOnStart = false;
    [SerializeField] bool autoSaveOnApplicationQuit = false;
    [SerializeField] bool applySceneAfterLoad = true;

    [Tooltip("구버전 마을 전용 세이브 파일명(통합 세이브가 없을 때 1회 마이그레이션 용도).")]
    [SerializeField] string saveFileName = "village_save.json";

    string SavePath => Path.Combine(Application.persistentDataPath, saveFileName);

    /// <summary>P키 초기화 등: 다음 로드/신규 시작 시 시작 재화를 강제 적용합니다.</summary>
    public static void MarkPendingStartingWalletDefaults()
    {
        _pendingStartingWalletDefaults = true;
    }

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Debug.LogWarning("[VillageSaveSystem] 중복 인스턴스가 제거됩니다.");
            Destroy(gameObject);
            return;
        }

        _instance = this;
    }

    void Start()
    {
        // ExecutionOrder(-100): 배고픔(-20) 등 Start보다 먼저 로드해 빈 상태 저장을 막습니다.
        if (autoLoadOnStart)
            Load();
        else if (!UnifiedSaveStore.Exists() && !File.Exists(SavePath))
            ApplyNewVillageStartingWalletAndUnlock();
    }

    static void ApplyNewVillageStartingWalletAndUnlock()
    {
        _persistUnlocked = true;
        if (ApplyStartingWalletDefaults(force: true))
            RequestSave();
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void OnApplicationQuit()
    {
        if (autoSaveOnApplicationQuit)
            Save();
    }

    /// <summary>저장 시스템이 있으면 즉시 디스크에 저장합니다. (건설·철거 등 성공 직후 호출)</summary>
    public static void RequestSave()
    {
        if (!_persistUnlocked || _instance == null)
            return;
        _instance.Save();
    }

    [ContextMenu("Save/Save Now")]
    public void Save()
    {
        if (!_persistUnlocked)
            return;
        var data = BuildSaveData();
        if (data == null)
            return;

        try
        {
            var unified = UnifiedSaveStore.LoadOrCreate();
            unified.village = data;
            UnifiedSaveStore.Save(unified);
            if (!StackFourGameDataSyncManager.SuppressCloudSyncFromSave)
                StackFourGameDataSyncManager.Instance?.RequestPromptCloudSync();
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageSave] Save failed: {ex}");
        }
    }

    [ContextMenu("Save/Load Now")]
    public void Load()
    {
        VillageSaveData data = null;
        string loadedFrom = UnifiedSaveStore.GetPath();

        var unified = UnifiedSaveStore.Load();
        if (unified != null && unified.village != null)
        {
            data = unified.village;
        }
        else if (File.Exists(SavePath))
        {
            // 구버전 마을 전용 파일에서 1회 복구
            loadedFrom = SavePath;
            try
            {
                string legacyJson = File.ReadAllText(SavePath);
                data = JsonUtility.FromJson<VillageSaveData>(legacyJson);
                if (data != null)
                {
                    var seed = UnifiedSaveStore.LoadOrCreate();
                    seed.village = data;
                    UnifiedSaveStore.Save(seed);
                }
            }
            catch (Exception ex)
            {
                Debug.LogError($"[VillageSave] Legacy load failed: {ex}");
                return;
            }
        }
        else
        {
            ApplyNewVillageStartingWalletAndUnlock();
            return;
        }

        try
        {
            if (data == null)
            {
                Debug.LogWarning("[VillageSave] Save data is null.");
                return;
            }

            ApplySaveData(data);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageSave] Load failed: {ex}");
        }
    }

    [ContextMenu("Save/Delete Save File")]
    public void DeleteSaveFile()
    {
        try
        {
            UnifiedSaveStore.Delete();
            if (File.Exists(SavePath))
                File.Delete(SavePath);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageSave] Delete failed: {ex}");
        }
    }

    static long UtcNowSeconds()
    {
        return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    }

    VillageSaveData BuildSaveData()
    {
        var occ = VillageSlotOccupancy.Instance;
        var prod = VillageProductionRuntime.Instance;
        var wallet = VillageWallet.Instance;
        var exp = VillageExpansionState.Instance;
        var hunger = VillageHungerSystem.Instance;
        var aux = VillageAuxBuildingRuntime.Instance;

        if (occ == null || prod == null || wallet == null)
        {
            Debug.LogWarning("[VillageSave] 필요한 인스턴스(Occupancy/Production/Wallet)가 없어 저장할 수 없습니다.");
            return null;
        }

        PlayerProgress.Initialize(true);

        var data = new VillageSaveData
        {
            saveVersion = CurrentSaveVersion,
            savedAtUtc = UtcNowSeconds(),
        };

        wallet.ExportTo(data.wallet);
        occ.ExportOccupiedSlots(data.occupiedSlots);
        prod.ExportProductionSlots(data.productionSlots);
        if (hunger != null)
            hunger.ExportTo(data.hunger);
        if (aux != null)
        {
            aux.ExportActiveIds(data.activeAuxBuildingIds);
            data.auxGameRewardDreamShardMultiplier = Mathf.Max(1f, aux.GetGameRewardDreamShardMultiplier());
            data.auxGameRewardGoldMultiplier = Mathf.Max(1f, aux.GetGameRewardGoldMultiplier());
            data.auxRandomItemBlockOnShopOpenGiftActive = aux.IsRandomItemBlockOnItemShopOpenGiftActive();
        }
        else
        {
            data.auxGameRewardDreamShardMultiplier = 1f;
            data.auxGameRewardGoldMultiplier = 1f;
            data.auxRandomItemBlockOnShopOpenGiftActive = false;
        }

        var vpop = VillagePopulation.Instance;
        if (vpop != null)
            data.populationGatedActionsCompleted = vpop.GatedActionsCompleted;

        if (exp != null)
        {
            data.expansion.minChunk = exp.MinChunkIndex;
            data.expansion.maxChunk = exp.MaxChunkIndex;
        }

        return data;
    }

    void ApplySaveData(VillageSaveData data)
    {
        data = MigrateSaveData(data);

        var exp = VillageExpansionState.Instance;
        if (exp != null && data.expansion != null)
        {
            exp.ApplyLoadedState(data.expansion.minChunk, data.expansion.maxChunk);
            exp.RebuildSpawnedSlotsFromCurrentRange();
        }

        var occ = VillageSlotOccupancy.Instance;
        var prod = VillageProductionRuntime.Instance;
        var wallet = VillageWallet.Instance;
        var hunger = VillageHungerSystem.Instance;
        var aux = VillageAuxBuildingRuntime.Instance;
        if (occ == null || prod == null || wallet == null)
        {
            Debug.LogWarning("[VillageSave] 필요한 인스턴스(Occupancy/Production/Wallet)가 없어 로드할 수 없습니다.");
            return;
        }

        // 점유 → 생산 순으로 복원
        occ.ImportOccupiedSlots(data.occupiedSlots);
        VillageConstructionFinalizer.ProcessAllDue(playCompletionFeedback: false);
        prod.ImportProductionSlots(data.productionSlots);

        // 오프라인 진행 반영
        long now = UtcNowSeconds();
        long saved = data.savedAtUtc;
        double elapsed = Math.Max(0, now - saved);
        prod.ApplyOfflineProgressSeconds(elapsed);

        // 지갑
        wallet.ImportFrom(data.wallet);
        ApplyStartingWalletDefaults(data);

        // 배고픔(지갑/인구가 준비된 뒤)
        if (hunger != null && data.hunger != null)
            hunger.ImportFrom(data.hunger);

        // 부가 건물 활성화(전역 효과)
        if (aux != null)
            aux.ImportActiveIds(data.activeAuxBuildingIds);

        var vpop = VillagePopulation.Instance;
        if (vpop != null)
            vpop.SetGatedActionsCompletedFromSave(data.populationGatedActionsCompleted);

        // 씬 비주얼(슬롯 프리팹) 반영
        if (applySceneAfterLoad)
            VillageSceneLoadApplier.ApplyOccupancyToScene();

        AuxQuestProgressSync.ApplyFromPlayerProgressState();

        _persistUnlocked = true;
        Save();
    }

    /// <summary>
    /// 세이브 버전을 한 단계씩 올려 현재 버전에 맞춘다.
    /// 새 필드/의미 변경이 생기면 해당 case에 보정 로직을 넣는다.
    /// </summary>
    static VillageSaveData MigrateSaveData(VillageSaveData data)
    {
        if (data == null)
            return null;

        if (data.saveVersion <= 0)
            data.saveVersion = 1;

        if (data.saveVersion == CurrentSaveVersion)
            return data;

        Debug.LogWarning(
            $"[VillageSave] Migrating save v{data.saveVersion} → v{CurrentSaveVersion}");

        for (int version = data.saveVersion; version < CurrentSaveVersion; version++)
        {
            switch (version)
            {
                case 8:
                    // v8 → v9: 스키마 필드는 호환. 추가 보정이 필요하면 여기에.
                    break;
                default:
                    // 명시적 단계가 없는 구버전은 기본값으로 통과시킨다.
                    break;
            }
        }

        data.saveVersion = CurrentSaveVersion;
        return data;
    }

    /// <summary>
    /// 신규 마을/초기화 직후에만 시작 재화를 채웁니다.
    /// (이미 건물을 지은 세이브에서 돈을 0까지 쓴 경우에는 지급하지 않음)
    /// </summary>
    static bool ApplyStartingWalletDefaults(VillageSaveData data = null, bool force = false)
    {
        var wallet = VillageWallet.Instance;
        if (wallet == null)
            return false;

        bool shouldApply = force || _pendingStartingWalletDefaults || IsFreshVillageData(data);
        if (!shouldApply)
            return false;

        _pendingStartingWalletDefaults = false;

        bool changed = false;
        int money = wallet.Get(VillageGoodType.Money);
        if (money < DefaultStartingMoney)
        {
            wallet.Add(VillageGoodType.Money, DefaultStartingMoney - money);
            changed = true;
        }

        int wood = wallet.Get(VillageGoodType.Wood);
        if (wood < DefaultStartingWood)
        {
            wallet.Add(VillageGoodType.Wood, DefaultStartingWood - wood);
            changed = true;
        }

        int wheat = wallet.Get(VillageGoodType.Wheat);
        if (wheat < DefaultStartingWheat)
        {
            wallet.Add(VillageGoodType.Wheat, DefaultStartingWheat - wheat);
            changed = true;
        }

        int bread = wallet.Get(VillageGoodType.bread);
        if (bread < DefaultStartingBread)
        {
            wallet.Add(VillageGoodType.bread, DefaultStartingBread - bread);
            changed = true;
        }

        int gems = wallet.Get(VillageGoodType.Gems);
        if (gems < DefaultStartingGems)
        {
            wallet.Add(VillageGoodType.Gems, DefaultStartingGems - gems);
            changed = true;
        }

        return changed;
    }

    static bool IsFreshVillageData(VillageSaveData data)
    {
        if (data == null)
            return true;
        if (data.populationGatedActionsCompleted > 0)
            return false;
        if (data.occupiedSlots != null && data.occupiedSlots.Count > 0)
            return false;
        if (data.productionSlots != null && data.productionSlots.Count > 0)
            return false;
        return true;
    }
}
