using System.Globalization;
using System.Text;
using UnityEngine;

public static class AuxUnlockEvaluator
{
    /// <summary>
    /// 해금까지의 대략적 진행률(0~1). <see cref="AuxBuildingDef.unlockConditions"/> 중 None이 아닌 항목마다
    /// 진행률 값을 구한 뒤 평균을 냅니다. 조건이 없으면 1.
    /// </summary>
    public static float GetUnlockProgress01(AuxBuildingDef def)
    {
        if (def == null)
            return 0f;

        var conds = def.unlockConditions;
        if (conds == null || conds.Length == 0)
            return 1f;

        float sum = 0f;
        int count = 0;
        for (int i = 0; i < conds.Length; i++)
        {
            var c = conds[i];
            if (c == null || c.type == AuxUnlockConditionType.None)
                continue;
            sum += GetConditionProgress01(def.id, i, c);
            count++;
        }

        if (count <= 0)
            return 1f;
        return Mathf.Clamp01(sum / count);
    }

    /// <summary>단일 조건의 진행률(0~1). 달성 시 1. JSON 미러와 파생 진행 중 큰 값을 사용합니다.</summary>
    public static float GetConditionProgress01(string auxBuildingId, int conditionIndex, AuxUnlockCondition cond)
    {
        if (cond == null || cond.type == AuxUnlockConditionType.None)
            return 1f;

        float derived = GetConditionProgress01Derived(cond);

        if (!PlayerProgress.TryGetAuxQuestMirror(auxBuildingId, conditionIndex, out _, out int sProg, out int sDone))
            return derived;

        if (sDone != 0)
            return 1f;

        float fromSave = GetMirrorProgress01(cond, sProg);
        return Mathf.Max(derived, fromSave);
    }

    static float GetMirrorProgress01(AuxUnlockCondition cond, int savedProgress)
    {
        if (UsesRatioProgress(cond.type))
        {
            int need = GetRequiredTotal(cond);
            return Mathf.Clamp01(savedProgress / (float)need);
        }

        return savedProgress >= 1 ? 1f : 0f;
    }

    public static bool IsUnlocked(AuxBuildingDef def)
    {
        if (def == null)
            return false;

        var conds = def.unlockConditions;
        if (conds == null || conds.Length == 0)
            return true;

        for (int i = 0; i < conds.Length; i++)
        {
            if (!IsConditionMet(def.id, i, conds[i]))
                return false;
        }

        return true;
    }

    /// <summary>세이브 미러 없이, 현재 게임 진행만으로 조건 충족 여부.</summary>
    public static bool IsConditionMetDerived(AuxUnlockCondition cond)
    {
        if (cond == null)
            return true;

        if (cond.type == AuxUnlockConditionType.None)
            return true;

        switch (cond.type)
        {
            case AuxUnlockConditionType.HarvestSuccessCountReached:
            {
                int need = Mathf.Max(1, cond.requiredHarvestSuccessCount);
                return PlayerProgress.VillageHarvestSuccessCount >= need;
            }
            case AuxUnlockConditionType.LifeDreamShardsEarnedReached:
                return PlayerProgress.LifeDreamTowerDreamShardsHarvested >= GetRequiredTotal(cond);
            case AuxUnlockConditionType.LifeGoldEarnedReached:
                return PlayerProgress.LifeGoldEarned >= GetRequiredTotal(cond);
            case AuxUnlockConditionType.LifeVillageBreadFeedSuccessCountReached:
                return PlayerProgress.LifeVillageBreadFeedSuccessCount >= GetRequiredTotal(cond);
            case AuxUnlockConditionType.LifeItemBlocksConsumedReached:
                return PlayerProgress.LifeItemBlocksConsumed >= GetRequiredTotal(cond);
            case AuxUnlockConditionType.LifeDreamShardRewardClaimsReached:
                return PlayerProgress.LifeDreamShardRewardClaims >= GetRequiredTotal(cond);
            case AuxUnlockConditionType.LifeStageClearsReached:
                return PlayerProgress.LifeStageClears >= GetRequiredTotal(cond);
            default:
                break;
        }

        string chapter = string.IsNullOrEmpty(cond.chapter) ? PlayerProgress.CurrentChapter : cond.chapter;
        int stageIndex = Mathf.Max(0, cond.stageIndex);

        var r = PlayerProgress.GetStageResult(chapter, stageIndex);

        switch (cond.type)
        {
            case AuxUnlockConditionType.StageCleared:
                return r != null;
            case AuxUnlockConditionType.StageBonusAllObjectivesClaimed:
                return r != null && (r.clearGemRewardClaimed || r.bonusObjectiveGemRewardClaimed);
            case AuxUnlockConditionType.StageDreamShardRewardClaimed:
                return r != null && r.clearDreamShardRewardClaimed;
            default:
                return true;
        }
    }

    public static bool IsConditionMet(string auxBuildingId, int conditionIndex, AuxUnlockCondition cond)
    {
        if (cond == null)
            return true;

        if (cond.type == AuxUnlockConditionType.None)
            return true;

        if (PlayerProgress.TryGetAuxQuestMirror(auxBuildingId, conditionIndex, out _, out _, out int sDone) &&
            sDone != 0)
            return true;

        return IsConditionMetDerived(cond);
    }

    static float GetConditionProgress01Derived(AuxUnlockCondition cond)
    {
        if (cond == null || cond.type == AuxUnlockConditionType.None)
            return 1f;

        if (UsesRatioProgress(cond.type))
        {
            int need = GetRequiredTotal(cond);
            int cur = GetLifeOrHarvestCurrent(cond.type);
            return Mathf.Clamp01(cur / (float)need);
        }

        return IsConditionMetDerived(cond) ? 1f : 0f;
    }

    /// <summary>UI용. 수치형은 "3 / 999", 스테이지형은 "0 / 1" 또는 "1 / 1".</summary>
    public static string GetConditionProgressCountText(string auxBuildingId, int conditionIndex, AuxUnlockCondition cond)
    {
        if (cond == null || cond.type == AuxUnlockConditionType.None)
            return string.Empty;

        if (cond.type == AuxUnlockConditionType.HarvestSuccessCountReached)
        {
            int need = Mathf.Max(1, cond.requiredHarvestSuccessCount);
            int cur = PlayerProgress.VillageHarvestSuccessCount;
            if (PlayerProgress.TryGetAuxQuestMirror(auxBuildingId, conditionIndex, out _, out int sProg, out int sDone))
            {
                cur = Mathf.Max(cur, sProg);
                if (sDone != 0)
                    cur = Mathf.Max(cur, need);
            }

            return $"{FormatQuestInt(cur)} / {FormatQuestInt(need)}";
        }

        if (UsesRatioProgress(cond.type))
        {
            int need = GetRequiredTotal(cond);
            int cur = GetLifeOrHarvestCurrent(cond.type);
            if (PlayerProgress.TryGetAuxQuestMirror(auxBuildingId, conditionIndex, out _, out int sProg, out int sDone))
            {
                cur = Mathf.Max(cur, sProg);
                if (sDone != 0)
                    cur = Mathf.Max(cur, need);
            }

            return $"{FormatQuestInt(cur)} / {FormatQuestInt(need)}";
        }

        bool met = IsConditionMet(auxBuildingId, conditionIndex, cond);
        return met ? "1 / 1" : "0 / 1";
    }

    /// <summary>None 제외 조건을 줄바꿈으로 이어 붙인 표시 문자열.</summary>
    public static string BuildUnlockConditionsProgressText(AuxBuildingDef def)
    {
        if (def == null)
            return string.Empty;
        var conds = def.unlockConditions;
        if (conds == null || conds.Length == 0)
            return string.Empty;

        string auxId = def.id ?? string.Empty;
        var sb = new StringBuilder();
        for (int i = 0; i < conds.Length; i++)
        {
            var c = conds[i];
            if (c == null || c.type == AuxUnlockConditionType.None)
                continue;
            string line = GetConditionProgressCountText(auxId, i, c);
            if (string.IsNullOrEmpty(line))
                continue;
            if (sb.Length > 0)
                sb.Append('\n');
            sb.Append(line);
        }

        return sb.ToString();
    }

    public static int GetRequiredTotal(AuxUnlockCondition cond)
    {
        if (cond == null)
            return 1;
        if (cond.type == AuxUnlockConditionType.HarvestSuccessCountReached)
            return Mathf.Max(1, cond.requiredHarvestSuccessCount);
        return Mathf.Max(1, cond.requiredCount);
    }

    static bool UsesRatioProgress(AuxUnlockConditionType type)
    {
        switch (type)
        {
            case AuxUnlockConditionType.HarvestSuccessCountReached:
            case AuxUnlockConditionType.LifeDreamShardsEarnedReached:
            case AuxUnlockConditionType.LifeGoldEarnedReached:
            case AuxUnlockConditionType.LifeVillageBreadFeedSuccessCountReached:
            case AuxUnlockConditionType.LifeItemBlocksConsumedReached:
            case AuxUnlockConditionType.LifeDreamShardRewardClaimsReached:
            case AuxUnlockConditionType.LifeStageClearsReached:
                return true;
            default:
                return false;
        }
    }

    static int GetLifeOrHarvestCurrent(AuxUnlockConditionType type)
    {
        switch (type)
        {
            case AuxUnlockConditionType.HarvestSuccessCountReached:
                return PlayerProgress.VillageHarvestSuccessCount;
            case AuxUnlockConditionType.LifeDreamShardsEarnedReached:
                return PlayerProgress.LifeDreamTowerDreamShardsHarvested;
            case AuxUnlockConditionType.LifeGoldEarnedReached:
                return PlayerProgress.LifeGoldEarned;
            case AuxUnlockConditionType.LifeVillageBreadFeedSuccessCountReached:
                return PlayerProgress.LifeVillageBreadFeedSuccessCount;
            case AuxUnlockConditionType.LifeItemBlocksConsumedReached:
                return PlayerProgress.LifeItemBlocksConsumed;
            case AuxUnlockConditionType.LifeDreamShardRewardClaimsReached:
                return PlayerProgress.LifeDreamShardRewardClaims;
            case AuxUnlockConditionType.LifeStageClearsReached:
                return PlayerProgress.LifeStageClears;
            default:
                return 0;
        }
    }

    /// <summary><see cref="AuxQuestProgressSync"/>용 현재 누적치(미러 progress 필드).</summary>
    public static int GetDerivedProgressForMirror(AuxUnlockCondition cond)
    {
        if (cond == null || cond.type == AuxUnlockConditionType.None)
            return 0;
        if (UsesRatioProgress(cond.type))
            return GetLifeOrHarvestCurrent(cond.type);
        return IsConditionMetDerived(cond) ? 1 : 0;
    }

    static string FormatQuestInt(int value) =>
        value.ToString("N0", CultureInfo.InvariantCulture);
}
