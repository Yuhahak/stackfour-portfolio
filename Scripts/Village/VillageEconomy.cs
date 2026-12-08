using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

/// <summary>
/// 비용 지불/검사 서비스. 모든 스크립트는 비용이 필요하면 여기로만 물어보게 만드는 게 목적입니다.
/// </summary>
[DefaultExecutionOrder(-39)]
[DisallowMultipleComponent]
public class VillageEconomy : MonoBehaviour
{
    static VillageEconomy _instance;
    public static VillageEconomy Instance => _instance;

    [Tooltip("비우면 Resources/Economy/VillageEconomyConfig 에서 자동 로드 시도")]
    [SerializeField] VillageEconomyConfig config;

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Debug.LogWarning("[VillageEconomy] 중복 인스턴스 제거.");
            Destroy(gameObject);
            return;
        }
        _instance = this;

        if (config == null)
            config = Resources.Load<VillageEconomyConfig>("Economy/VillageEconomyConfig");
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    public bool CanPay(string priceId)
    {
        if (config == null)
            return false;
        return CanPay(priceId, count: 1, tier: 1);
    }

    public bool CanPay(string priceId, int count, int tier)
    {
        if (config == null)
            return false;
        if (!config.TryGetCosts(priceId, count, tier, out var costs) || costs == null)
            return true; // 테이블에 없으면 무료

        var wallet = VillageWallet.Instance;
        if (wallet == null)
            return false;

        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0) continue;
            if (wallet.Get(costs[i].good) < amt)
                return false;
        }
        return true;
    }

    /// <summary>
    /// 비용 테이블 조회(환급/미리보기 등). 테이블에 없으면 false를 반환하며, 호출 측에서 '무료'로 해석할 수 있습니다.
    /// </summary>
    public bool TryGetCosts(string priceId, int count, int tier, out VillageEconomyConfig.CostLine[] costs)
    {
        costs = null;
        if (config == null)
            return false;
        return config.TryGetCosts(priceId, count, tier, out costs);
    }

    /// <summary>비용이 충분하면 차감합니다. 여러 재화 동시 차감을 지원합니다.</summary>
    public bool TryPay(string priceId)
    {
        return TryPay(priceId, count: 1, tier: 1);
    }

    /// <summary>count/tier를 지정해 비용이 충분하면 차감합니다.</summary>
    public bool TryPay(string priceId, int count, int tier)
    {
        if (config == null)
            return false;
        if (!config.TryGetCosts(priceId, count, tier, out var costs) || costs == null)
            return true; // 테이블에 없으면 무료

        var wallet = VillageWallet.Instance;
        if (wallet == null)
            return false;

        // 1) 전체 가능 여부 확인
        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0) continue;
            if (wallet.Get(costs[i].good) < amt)
                return false;
        }

        // 2) 차감
        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0) continue;
            if (!wallet.TrySpend(costs[i].good, amt))
                return false;
        }

        return true;
    }

    /// <summary>
    /// <see cref="CanPay(string,int,int)"/> 또는 <see cref="TryPay(string,int,int)"/> 가 false 일 때 원인을 콘솔에 남깁니다.
    /// </summary>
    public void LogWhyCannotPay(string priceId, int count, int tier, string logPrefix = "VillageEconomy")
    {
        if (string.IsNullOrEmpty(priceId))
        {
            Debug.LogWarning($"[{logPrefix}] priceId 가 비어 있습니다.");
            return;
        }

        if (config == null)
        {
            Debug.LogWarning($"[{logPrefix}] VillageEconomyConfig 가 없습니다. (Resources 로드 실패 또는 인스펙터 미할당)");
            return;
        }

        count = Mathf.Max(1, count);
        tier = Mathf.Max(1, tier);

        if (!config.TryGetCosts(priceId, count, tier, out var costs) || costs == null)
        {
            Debug.LogWarning(
                $"[{logPrefix}] 비용 행 없음 → 논리상 무료입니다. 그런데 결제가 실패했다면 버그이거나 다른 경로입니다. priceId={priceId} count={count} tier={tier}");
            if (VillageWallet.Instance == null)
                Debug.LogWarning($"[{logPrefix}] 참고: VillageWallet 인스턴스가 없습니다.");
            return;
        }

        var wallet = VillageWallet.Instance;
        if (wallet == null)
        {
            Debug.LogWarning($"[{logPrefix}] 비용 행은 있는데 VillageWallet 이 없습니다. priceId={priceId} count={count} tier={tier}");
            return;
        }

        bool anyShortage = false;
        for (int i = 0; i < costs.Length; i++)
        {
            int need = costs[i].amount;
            if (need <= 0)
                continue;
            int have = wallet.Get(costs[i].good);
            if (have < need)
            {
                anyShortage = true;
                Debug.LogWarning(
                    $"[{logPrefix}] 재화 부족: {costs[i].good} 보유={have} 필요={need} | priceId={priceId} count={count} tier={tier}");
            }
        }

        if (!anyShortage)
            Debug.LogWarning(
                $"[{logPrefix}] 개별 재화는 충분해 보이나 결제 실패. TrySpend 단계 실패·동시성 등을 의심하세요. priceId={priceId} count={count} tier={tier}");
    }

    /// <summary>비용 테이블 키. <see cref="VillageBuildController"/> 와 동일한 규칙입니다.</summary>
    public static string PriceIdForBuilding(BuildingDef def)
    {
        if (def == null || string.IsNullOrEmpty(def.id))
            return null;
        return $"building_{def.id}";
    }

    /// <summary>
    /// 건설 상점 UI용: 다음 건설 1회(tier=1) 비용을 CSV와 동일한 규칙(count=다음 ordinal)으로 표시합니다.
    /// 인스턴스가 없거나 config 가 비면 <see cref="BuildingDef"/> 건설비용으로 폴백합니다.
    /// </summary>
    public static string GetConstructionShopPriceText(BuildingDef def)
    {
        var eco = Instance;
        if (eco != null)
            return eco.GetConstructionPriceDisplayText(def);
        return FormatBuildingDefFallbackBuildPrice(def);
    }

    /// <summary>비용 테이블 행을 UI 표시용 문자열로 변환합니다. (없으면 "무료")</summary>
    public string GetPriceDisplayText(string priceId, int count = 1, int tier = 1)
    {
        if (string.IsNullOrEmpty(priceId))
            return string.Empty;
        if (config == null)
            return string.Empty;

        count = Mathf.Max(1, count);
        tier = Mathf.Max(1, tier);
        if (!config.TryGetCosts(priceId, count, tier, out var costs) || costs == null)
            return "무료";

        return FormatCostLinesForDisplay(costs);
    }

    /// <summary>인스턴스가 있을 때 표시 문자열 (config 없으면 BuildingDef 폴백).</summary>
    public string GetConstructionPriceDisplayText(BuildingDef def)
    {
        if (def == null)
            return string.Empty;

        if (config == null)
            return FormatBuildingDefFallbackBuildPrice(def);

        var occ = VillageSlotOccupancy.Instance;
        int ordinal = occ != null ? occ.GetNextOrdinal(def.id) : 1;
        string priceId = PriceIdForBuilding(def);
        if (string.IsNullOrEmpty(priceId))
            return string.Empty;

        if (!config.TryGetCosts(priceId, ordinal, tier: 1, out var costs) || costs == null)
            return "무료";

        return FormatCostLinesForDisplay(costs);
    }

    /// <summary>
    /// 건물 패널 UI용: <paramref name="nextLevel"/> 로 올리는 비용을 CSV와 동일하게 표시합니다.
    /// <see cref="VillageBuildController.TryUpgrade"/> 와 같이 count=<paramref name="ordinal"/>, tier=<paramref name="nextLevel"/> 입니다.
    /// </summary>
    public static string GetUpgradeShopPriceText(BuildingDef def, int ordinal, int nextLevel)
    {
        var eco = Instance;
        if (eco != null)
            return eco.GetUpgradePriceDisplayText(def, ordinal, nextLevel);
        return FormatUpgradeFallbackFromBuildingDef(def, nextLevel);
    }

    /// <summary>인스턴스가 있을 때 표시 문자열 (config 없으면 BuildingDef 레벨의 price_upgrade 폴백).</summary>
    public string GetUpgradePriceDisplayText(BuildingDef def, int ordinal, int nextLevel)
    {
        if (def == null || nextLevel < 2)
            return string.Empty;

        if (config == null)
            return FormatUpgradeFallbackFromBuildingDef(def, nextLevel);

        string priceId = PriceIdForBuilding(def);
        if (string.IsNullOrEmpty(priceId))
            return string.Empty;

        int count = Mathf.Max(1, ordinal);
        if (!config.TryGetCosts(priceId, count, tier: nextLevel, out var costs) || costs == null)
            return "무료";

        return FormatCostLinesForDisplay(costs);
    }

    /// <summary>
    /// 업그레이드 비용 행 조회. CSV(config) 우선, 없으면 <see cref="BuildingDef.LevelDef.price_upgrade"/> 단일 폴백.
    /// </summary>
    public static bool TryGetUpgradeShopCosts(BuildingDef def, int ordinal, int nextLevel, out VillageEconomyConfig.CostLine[] costs)
    {
        costs = null;
        if (def == null || nextLevel < 2)
            return false;

        var eco = Instance;
        if (eco != null && eco.config != null)
        {
            string priceId = PriceIdForBuilding(def);
            if (!string.IsNullOrEmpty(priceId))
            {
                int count = Mathf.Max(1, ordinal);
                if (eco.TryGetCosts(priceId, count, nextLevel, out costs) && costs != null)
                    return true;
            }
        }

        if (def.TryGetLevel(nextLevel, out var lv) && lv.price_upgrade > 0)
        {
            costs = new[]
            {
                new VillageEconomyConfig.CostLine
                {
                    good = def.buildCostGood,
                    amount = lv.price_upgrade
                }
            };
            return true;
        }

        return false;
    }

    /// <summary>amount &gt; 0 인 비용 줄 개수(복수 재화 업그레이드 UI 분기용).</summary>
    public static int CountPayableCostLines(VillageEconomyConfig.CostLine[] costs)
    {
        if (costs == null)
            return 0;

        int n = 0;
        for (int i = 0; i < costs.Length; i++)
        {
            if (costs[i].amount > 0)
                n++;
        }

        return n;
    }

    /// <summary>업그레이드에 필요한 재화 종류 수(0=무료/없음, 2 이상=복수 재화).</summary>
    public static int GetUpgradePayableCostLineCount(BuildingDef def, int ordinal, int nextLevel)
    {
        if (!TryGetUpgradeShopCosts(def, ordinal, nextLevel, out var costs))
            return 0;
        return CountPayableCostLines(costs);
    }

    /// <summary>
    /// 업그레이드 확인 UI(복수 재화): 나무·보석이 함께 있으면 "나무 / 보석", 그 외는 테이블 순서로 "A / B / …".
    /// </summary>
    public static string FormatUpgradeConfirmMultiCostText(VillageEconomyConfig.CostLine[] costs)
    {
        if (costs == null || costs.Length == 0)
            return string.Empty;

        int wood = 0;
        int gems = 0;
        bool hasWood = false;
        bool hasGems = false;
        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0)
                continue;

            switch (costs[i].good)
            {
                case VillageGoodType.Wood:
                    wood = amt;
                    hasWood = true;
                    break;
                case VillageGoodType.Gems:
                    gems = amt;
                    hasGems = true;
                    break;
            }
        }

        if (hasWood && hasGems)
            return $"{FormatAmountForUi(wood)} / {FormatAmountForUi(gems)}";

        var parts = new List<string>(costs.Length);
        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0)
                continue;
            parts.Add(FormatAmountForUi(amt));
        }

        return parts.Count > 0 ? string.Join(" / ", parts) : string.Empty;
    }

    static string FormatAmountForUi(int amount) =>
        amount.ToString("N0", CultureInfo.InvariantCulture);

    static string FormatUpgradeFallbackFromBuildingDef(BuildingDef def, int nextLevel)
    {
        if (def == null || !def.TryGetLevel(nextLevel, out var lv))
            return string.Empty;
        if (lv.price_upgrade <= 0)
            return "무료";
        return $"{lv.price_upgrade}";
    }

    static string FormatCostLinesForDisplay(VillageEconomyConfig.CostLine[] costs)
    {
        if (costs == null || costs.Length == 0)
            return "무료";

        var parts = new List<string>(costs.Length);
        for (int i = 0; i < costs.Length; i++)
        {
            int amt = costs[i].amount;
            if (amt <= 0)
                continue;
            parts.Add($"{amt}");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : "무료";
    }

    static string FormatBuildingDefFallbackBuildPrice(BuildingDef def)
    {
        if (def == null)
            return string.Empty;
        if (def.buildCostAmount <= 0)
            return "무료";
        return $"{def.buildCostAmount}";
    }
}

