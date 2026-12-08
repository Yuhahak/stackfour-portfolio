using System;
using System.Collections.Generic;

/// <summary>JsonUtility 저장용 DTO 모음(순수 데이터).</summary>
[Serializable]
public class VillageSaveData
{
    public int saveVersion = 9;

    /// <summary>저장 시각(UTC). Unix seconds.</summary>
    public long savedAtUtc;

    /// <summary>
    /// 인구 조건이 붙는 건설·업그레이드(하우스 신규 건설·하우스 업그레이드 제외)를 몇 번 완료했는지.
    /// 다음 행동에 필요한 인구 = 이 값 + 1.
    /// </summary>
    public int populationGatedActionsCompleted;

    public WalletData wallet = new WalletData();
    public ExpansionData expansion = new ExpansionData();
    public HungerData hunger = new HungerData();
    public List<OccupiedSlotData> occupiedSlots = new List<OccupiedSlotData>();
    public List<ProductionSlotData> productionSlots = new List<ProductionSlotData>();
    public List<string> activeAuxBuildingIds = new List<string>();

    /// <summary>마을 저장 시점의 <see cref="VillageAuxBuildingRuntime"/> 게임 보상 꿈조각 배율(게임 씬에서 참조).</summary>
    public float auxGameRewardDreamShardMultiplier = 1f;

    /// <summary>마을 저장 시점의 게임 보상 골드 배율(게임 씬에서 참조).</summary>
    public float auxGameRewardGoldMultiplier = 1f;

    /// <summary>마을 저장 시점: 아이템 상점 열 때 무작위 블록 지급 특수효과 활성 여부.</summary>
    public bool auxRandomItemBlockOnShopOpenGiftActive;

    [Serializable]
    public class WalletData
    {
        public int money;
        public int wood;
        public int wheat;
        public int bread;
        public int gems;
        public int dreamShard;
    }

    [Serializable]
    public class ExpansionData
    {
        public int minChunk;
        public int maxChunk;
    }

    [Serializable]
    public class HungerData
    {
        public bool isHungry;
        /// <summary>마지막으로 식사(빵 소비)를 처리한 시각 키. format: yyyyMMddHH</summary>
        public long lastProcessedKey;
    }

    [Serializable]
    public class OccupiedSlotData
    {
        public int slotId;
        public string buildingId;
        public int level;
        /// <summary>같은 buildingId를 몇 번째로 지었는지(1부터). count 기반 비용에 사용.</summary>
        public int ordinal;
        /// <summary>
        /// 레거시(v6 이하) 호환용: productionState가 없던 시절의 토글 값.
        /// true=생산중, false=생산대기 로 취급합니다.
        /// </summary>
        public bool productionEnabled = true;

        /// <summary>생산 상태(0=대기, 1=생산중, 2=종료).</summary>
        public int productionState = 1;

        /// <summary>건설 완료 예정(UTC Unix 초). 0이면 건설 대기 없음.</summary>
        public long constructionCompleteUtc;

        /// <summary>건설 완료 후 적용할 목표 레벨.</summary>
        public int constructionTargetLevel;
    }

    [Serializable]
    public class ProductionSlotData
    {
        public int slotId;
        public int storedAmount;
        public float accSeconds;
    }
}

