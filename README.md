# StackFour — 핵심 코드 발췌

블록 퍼즐과 마을 경영이 결합된 모바일 게임의 Unity 클라이언트 코드 중, 설계 의도를 보여주는 핵심 부분만 골라 정리한 저장소입니다.
직접 작성한 전체 스크립트(180개, 약 3만 3천 줄) 중 35개 파일, 약 8,800줄을 발췌했으며, 발췌 코드만으로는 빌드되지 않습니다.

| 항목 | 내용 |
|---|---|
| 엔진 | Unity 6 (6000.0.63f1) |
| 플랫폼 | Apps in Toss (WebGL), 모바일 세로 화면 |
| 기간 | (입력) |
| 역할 | Unity 클라이언트 개발 |

## 스크립트 허브

파일 이름을 누르면 해당 스크립트로 이동합니다.

### Puzzle — 보드 규칙·스테이지 진행·레벨 데이터
- [`Board.cs`](Scripts/Puzzle/Board.cs)
- [`GameManager.cs`](Scripts/Puzzle/GameManager.cs)
- [`LevelData.cs`](Scripts/Puzzle/LevelData.cs)
- [`LevelLoader.cs`](Scripts/Puzzle/LevelLoader.cs)
- [`LevelProgressionDesign.cs`](Scripts/Puzzle/LevelProgressionDesign.cs)
- [`SpecialBlockConfig.cs`](Scripts/Puzzle/SpecialBlockConfig.cs)
- [`ItemBlockConfig.cs`](Scripts/Puzzle/ItemBlockConfig.cs)

### Tutorial — 데이터 기반 튜토리얼
- [`TutorialDirector.cs`](Scripts/Tutorial/TutorialDirector.cs)
- [`TutorialSequenceDef.cs`](Scripts/Tutorial/TutorialSequenceDef.cs)
- [`TutorialBeatDef.cs`](Scripts/Tutorial/TutorialBeatDef.cs)
- [`TutorialBeatPhase.cs`](Scripts/Tutorial/TutorialBeatPhase.cs)
- [`TutorialGate.cs`](Scripts/Tutorial/TutorialGate.cs)
- [`TutorialEvents.cs`](Scripts/Tutorial/TutorialEvents.cs)
- [`TutorialEventIds.cs`](Scripts/Tutorial/TutorialEventIds.cs)
- [`TutorialActionIds.cs`](Scripts/Tutorial/TutorialActionIds.cs)
- [`TutorialHighlightRegistry.cs`](Scripts/Tutorial/TutorialHighlightRegistry.cs)
- [`TutorialHighlightTarget.cs`](Scripts/Tutorial/TutorialHighlightTarget.cs)
- [`TutorialProgress.cs`](Scripts/Tutorial/TutorialProgress.cs)
- [`TutorialSequenceBlockFtueBuilder.cs`](Scripts/Tutorial/TutorialSequenceBlockFtueBuilder.cs)
- [`TutorialSequenceMainFtueBuilder.cs`](Scripts/Tutorial/TutorialSequenceMainFtueBuilder.cs)

### Village — 마을 경영
- [`VillageEconomy.cs`](Scripts/Village/VillageEconomy.cs)
- [`VillageEconomyConfig.cs`](Scripts/Village/VillageEconomyConfig.cs)
- [`VillageEconomyPriceId.cs`](Scripts/Village/VillageEconomyPriceId.cs)
- [`VillageProductionRuntime.cs`](Scripts/Village/VillageProductionRuntime.cs)
- [`VillageSlotOccupancy.cs`](Scripts/Village/VillageSlotOccupancy.cs)
- [`VillageHungerSystem.cs`](Scripts/Village/VillageHungerSystem.cs)
- [`AuxUnlockEvaluator.cs`](Scripts/Village/AuxUnlockEvaluator.cs)
- [`VillageCitizenAgent.cs`](Scripts/Village/VillageCitizenAgent.cs)
- [`VillageSaveSystem.cs`](Scripts/Village/VillageSaveSystem.cs)
- [`VillageSaveData.cs`](Scripts/Village/VillageSaveData.cs)

### Editor — 레벨·경제 툴
- [`LevelEditorWindow.cs`](Scripts/Editor/LevelEditorWindow.cs)
- [`ChapterLevelRules.cs`](Scripts/Editor/ChapterLevelRules.cs)
- [`ChapterLevelInitialGrid.cs`](Scripts/Editor/ChapterLevelInitialGrid.cs)
- [`ChapterLevelPipelineWindow.cs`](Scripts/Editor/ChapterLevelPipelineWindow.cs)
- [`VillageEconomyCsvImporter.cs`](Scripts/Editor/VillageEconomyCsvImporter.cs)

## 퍼즐 규칙 ([`Board`](Scripts/Puzzle/Board.cs), [`GameManager`](Scripts/Puzzle/GameManager.cs))

- **보드**: 7행 × 6열(500 스테이지부터 7열). 열 맨 아래의 같은 색 연속 블록을 집어(`TryPickColumn`) 다른 열 아래에 끼워 넣고(`InsertStackBelowBlocks`), 같은 색 4칸 이상이 연결되면 제거됩니다.
- **블록 ID 체계**: 0~9 일반 색, 100번대 특수 블록(잠금·내구도), 200~204 아이템 블록. ID 범위 판별은 `Board.IsSpecialBlockId` / `IsItemBlockId`, 개별 상수는 `ItemColumnBlockId` 등으로 모았습니다. 특수 블록은 설정([`SpecialBlockConfig`](Scripts/Puzzle/SpecialBlockConfig.cs))에 따라 집을 수 있는지가 결정됩니다.
- **실패 사유 진단**: 집기 실패를 열 범위 밖·이미 들고 있음·빈 열·집을 수 없는 특수 블록 등 사유 값으로 반환해 디버그와 튜토리얼 안내에 사용합니다.
- **클리어 조건**: 전부 제거·특정 색 N개 제거·특수 블록 제거 등 `ClearConditionType`으로 분리하고, 보너스 목표는 모든 타입에서 선택적으로 붙일 수 있습니다.
- **게임 오버**: 이동 횟수 소진, 또는 5~8초마다 추가되는 줄로 보드가 최대 줄을 넘을 때. 더 이상 매칭이 불가능하면(막힘) 남은 블록을 정산합니다.

## 레벨 데이터와 난이도 설계

| 파일 | 역할 |
|---|---|
| [`LevelProgressionDesign`](Scripts/Puzzle/LevelProgressionDesign.cs) | 스테이지 번호 구간별 색 수(1~100: 3색, 101~200: 4색, 201+: 5색), 보드 폭, 줄 추가 간격, 잠금 블록 수를 한곳에서 정의 |
| [`LevelLoader`](Scripts/Puzzle/LevelLoader.cs) | 챕터 JSON과 분할된 스테이지 JSON 로드. 분할 스테이지는 챕터별 LRU 캐시(최대 8개)로 메모리 사용을 제한 |
| [`ChapterLevelRules`](Scripts/Editor/ChapterLevelRules.cs) | 구간 설계에 맞춰 챕터 JSON의 클리어 타입·이동 횟수·줄 추가 타이머를 후처리 |
| [`ChapterLevelInitialGrid`](Scripts/Editor/ChapterLevelInitialGrid.cs) | 초기 보드를 생성할 때 같은 색 덩어리를 3칸 이하로 제한해, 시작 직후 바로 지워지는 배치를 방지 |
| [`LevelEditorWindow`](Scripts/Editor/LevelEditorWindow.cs) | 스테이지별 초기 보드를 브러시로 칠하고 난이도 값을 편집하는 에디터 |

## 데이터 기반 튜토리얼

튜토리얼 흐름을 코드가 아니라 ScriptableObject 데이터로 정의하고, 게임 코드와는 두 줄짜리 호출로만 연결했습니다.

```
TutorialSequenceDef (SO)
  └─ TutorialBeatDef[]  대사 / 완료 이벤트 ID / 허용 행동 목록 / 하이라이트 대상
          │
          ▼
TutorialDirector ── Beat 재생, 대사 → 행동 대기 단계 진행
     ▲                    │
     │ TutorialEvents.Raise(eventId)      TutorialGate.TryBlock(actionId)
     │                    ▼
게임·UI 코드 ── 행동 완료 알림        허용되지 않은 입력이면 차단
```

핵심 파일: [`TutorialDirector.cs`](Scripts/Tutorial/TutorialDirector.cs), [`TutorialSequenceDef.cs`](Scripts/Tutorial/TutorialSequenceDef.cs), [`TutorialGate.cs`](Scripts/Tutorial/TutorialGate.cs), [`TutorialEvents.cs`](Scripts/Tutorial/TutorialEvents.cs)

- **게임 코드 결합 최소화**: 게임 쪽은 `TutorialGate.TryBlock("VillageEmptySlotClick")`처럼 입력 직전에 한 줄, 완료 시 `TutorialEvents.Raise(...)` 한 줄만 호출합니다. 튜토리얼이 꺼져 있고 구독자가 없으면 이벤트 호출 비용을 생략합니다.
- **하이라이트 대상 등록**: 씬에 배치된 [`TutorialHighlightTarget`](Scripts/Tutorial/TutorialHighlightTarget.cs)을 ID로 조회해, Beat 데이터에서 문자열 ID만으로 강조할 UI를 지정합니다.
- **완료 여부만 저장**: 중간 진행은 저장하지 않고 시퀀스 완료만 저장하며, 이전 버전 유저의 진행 상태를 새 시퀀스 구성에 맞게 마이그레이션합니다.

## 마을 경영 시스템

| 파일 | 역할 |
|---|---|
| [`VillageEconomy`](Scripts/Village/VillageEconomy.cs) + [`VillageEconomyConfig`](Scripts/Village/VillageEconomyConfig.cs) | 모든 비용 조회·지불을 단일 서비스로 모음. 비용은 "몇 번째 건물인지"와 "목표 레벨"로 조회 |
| [`VillageEconomyCsvImporter`](Scripts/Editor/VillageEconomyCsvImporter.cs) | 기획 CSV를 비용 테이블 SO로 가져오는 에디터 툴 |
| [`VillageProductionRuntime`](Scripts/Village/VillageProductionRuntime.cs) | 건물이 놓인 슬롯마다 시간에 따라 생산량을 누적. 작업 상태 갱신은 매 프레임이 아니라 1초 간격으로 처리하고, 한 프레임에 최대 4개 슬롯씩 나눠 처리해 슬롯이 많아도 스파이크를 막음 |
| [`VillageSlotOccupancy`](Scripts/Village/VillageSlotOccupancy.cs) | 슬롯 ID 기준으로 어떤 건물이 몇 레벨로 올라가 있는지 관리 |
| [`VillageHungerSystem`](Scripts/Village/VillageHungerSystem.cs) | 매일 8시·12시·18시(로컬 시간)에 인구수만큼 빵을 소비하고, 부족하면 마을 전체를 배고픔 상태로 전환 (이벤트로 시민·UI에 전파) |
| [`AuxUnlockEvaluator`](Scripts/Village/AuxUnlockEvaluator.cs) | 보조 건물 해금 조건별 진행률을 평균내 0~1 진행도로 표시 |
| [`VillageCitizenAgent`](Scripts/Village/VillageCitizenAgent.cs) | NavMesh 없이 지정 지점 사이를 이동·대기하는 시민. 배고픔 상태에서는 이동 속도 감소 |
| [`VillageSaveSystem`](Scripts/Village/VillageSaveSystem.cs) | 통합 세이브의 마을 섹션 저장. 로드가 끝나기 전에는 디스크 저장을 막아 초기값이 기존 세이브를 덮어쓰는 문제를 방지하고, 예전 단독 세이브 파일을 통합 세이브로 이전. 버전 불일치는 `MigrateSaveData`로 단계 승격 |

## 알려진 한계와 개선 계획

발췌하지 않은 부분까지 포함한 전체 프로젝트 기준입니다.

- **인코딩 관리**: 원본 `Board.cs`의 한글 주석 일부가 저장 과정에서 `?` 문자로 깨져, 이 저장소(및 동기화된 원본)에서는 코드 동작을 기준으로 다시 작성했습니다. 깨진 UI 스크립트가 더 있어 UTF-8 저장 규칙(`.editorconfig`)을 적용할 예정입니다.
- **거대 클래스**: `GUI_Board`(약 2,400줄), `GUI_BuildingPanel`(약 1,300줄), `Board`(약 1,200줄)가 입력·연출·규칙을 함께 다룹니다. 보드 규칙과 연출을 분리할 계획입니다.
- **싱글톤 의존**: 마을 시스템 대부분이 `Instance`로 서로 참조합니다. 핵심 규칙(`Board`, 비용 계산)부터 순수 로직으로 분리해 테스트를 붙일 계획입니다.
