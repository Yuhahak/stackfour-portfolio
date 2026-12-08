using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 가격/비용 테이블(ScriptableObject). 상점/건물/확장 등 모든 비용을 여기로 모읍니다.
/// </summary>
[CreateAssetMenu(menuName = "StackFour/Village/Economy Config", fileName = "VillageEconomyConfig")]
public class VillageEconomyConfig : ScriptableObject
{
    [Serializable]
    public struct CostLine
    {
        public VillageGoodType good;
        [Min(0)] public int amount;
    }

    [Serializable]
    public class PriceEntry
    {
        public string id;
        [Min(1)] public int count = 1;
        [Min(1)] public int tier = 1;
        public CostLine[] costs;
    }

    [Tooltip("id,count,tier -> costs. id는 VillageEconomyPriceId 상수를 쓰는 것을 권장합니다.")]
    [SerializeField] PriceEntry[] prices;

    struct Key : IEquatable<Key>
    {
        public string id;
        public int count;
        public int tier;

        public Key(string id, int count, int tier)
        {
            this.id = id ?? string.Empty;
            this.count = count;
            this.tier = tier;
        }

        public bool Equals(Key other) => id == other.id && count == other.count && tier == other.tier;
        public override bool Equals(object obj) => obj is Key other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (id != null ? id.GetHashCode() : 0);
                h = h * 31 + count.GetHashCode();
                h = h * 31 + tier.GetHashCode();
                return h;
            }
        }
    }

    Dictionary<Key, CostLine[]> _cache;

    void OnEnable()
    {
        BuildCache();
    }

    void OnValidate()
    {
        BuildCache();
    }

    void BuildCache()
    {
        _cache = null;
        if (prices == null || prices.Length == 0)
            return;

        var dict = new Dictionary<Key, CostLine[]>(prices.Length);
        for (int i = 0; i < prices.Length; i++)
        {
            var p = prices[i];
            if (p == null || string.IsNullOrEmpty(p.id))
                continue;
            int c = Mathf.Max(1, p.count);
            int t = Mathf.Max(1, p.tier);
            dict[new Key(p.id, c, t)] = p.costs;
        }
        _cache = dict;
    }

    /// <summary>
    /// 비용 조회. <paramref name="count"/>는 "몇 번째로 짓는가", <paramref name="tier"/>는 결과 레벨(1=건설, 2+=업그레이드)로 사용합니다.
    /// </summary>
    public bool TryGetCosts(string priceId, int count, int tier, out CostLine[] costs)
    {
        costs = null;
        if (string.IsNullOrEmpty(priceId))
            return false;

        count = Mathf.Max(1, count);
        tier = Mathf.Max(1, tier);

        if (_cache == null)
            BuildCache();
        if (_cache == null)
            return false;

        return _cache.TryGetValue(new Key(priceId, count, tier), out costs) && costs != null;
    }

    /// <summary>하위 호환: count=1, tier=1 로 조회합니다.</summary>
    public bool TryGetCosts(string priceId, out CostLine[] costs) => TryGetCosts(priceId, count: 1, tier: 1, out costs);

    /// <summary>임포터가 테이블을 통째로 갱신할 때 사용합니다.</summary>
    public void ReplaceAll(PriceEntry[] newPrices)
    {
        prices = newPrices;
        BuildCache();
    }
}

