/// <summary>
/// 튜토리얼 완료 여부만 세이브합니다.
/// Beat 중간 저장·이어하기는 사용하지 않습니다(중단 시 다음 실행에서 처음부터).
/// </summary>
public static class TutorialProgress
{
    /// <summary>레거시 세이브에 남은 중간 진행 플래그가 있는지.</summary>
    public static bool HasLegacyInProgressSave
    {
        get
        {
            PlayerProgress.Initialize(false);
            var d = PlayerProgress.GetDataForTutorial();
            return d != null && !string.IsNullOrEmpty(d.tutorialActiveSequenceId);
        }
    }

    /// <summary>
    /// 예전 버전에서 마을 FTUE만 완료한 유저는 블록 FTUE를 자동 완료 처리합니다.
    /// </summary>
    public static void MigrateBlockFtueForLegacyMainFtueCompleters()
    {
        if (!IsSequenceCompleted(TutorialSequenceMainFtueBuilder.SequenceId))
            return;
        if (IsSequenceCompleted(TutorialSequenceBlockFtueBuilder.SequenceId))
            return;
        CompleteSequence(TutorialSequenceBlockFtueBuilder.SequenceId);
    }

    /// <summary>마을 FTUE(main_ftue) 완료 여부. 튜토리얼 게이트의 유일한 기준입니다.</summary>
    public static bool IsVillageFtueCompleted()
    {
        return IsSequenceCompleted(TutorialSequenceMainFtueBuilder.SequenceId);
    }

    /// <summary>마을 FTUE 전이면 항상 블록 FTUE(게임 씬)부터 진행합니다.</summary>
    public static bool ShouldEnterBlockFtueBeforeVillage()
    {
        return !IsVillageFtueCompleted();
    }

    public static bool IsSequenceCompleted(string sequenceId)
    {
        if (string.IsNullOrEmpty(sequenceId))
            return false;
        var d = PlayerProgress.GetDataForTutorial();
        if (d?.tutorialCompletedSequenceIds == null)
            return false;
        for (int i = 0; i < d.tutorialCompletedSequenceIds.Length; i++)
        {
            if (d.tutorialCompletedSequenceIds[i] == sequenceId)
                return true;
        }
        return false;
    }

    public static void CompleteSequence(string sequenceId)
    {
        var d = PlayerProgress.GetDataForTutorial();
        if (d == null)
            return;

        if (!string.IsNullOrEmpty(sequenceId))
            AppendCompletedId(d, sequenceId);

        d.tutorialActiveSequenceId = string.Empty;
        d.tutorialBeatIndex = 0;
        PlayerProgress.Save();
    }

    /// <summary>예전 버전에서 저장된 중간 진행 필드를 비웁니다.</summary>
    public static void ClearLegacyInProgressSave()
    {
        var d = PlayerProgress.GetDataForTutorial();
        if (d == null)
            return;
        if (string.IsNullOrEmpty(d.tutorialActiveSequenceId) && d.tutorialBeatIndex == 0)
            return;
        d.tutorialActiveSequenceId = string.Empty;
        d.tutorialBeatIndex = 0;
        PlayerProgress.Save();
    }

    static void AppendCompletedId(PlayerProgressData d, string sequenceId)
    {
        if (d.tutorialCompletedSequenceIds == null)
            d.tutorialCompletedSequenceIds = new[] { sequenceId };
        else
        {
            for (int i = 0; i < d.tutorialCompletedSequenceIds.Length; i++)
            {
                if (d.tutorialCompletedSequenceIds[i] == sequenceId)
                    return;
            }

            var next = new string[d.tutorialCompletedSequenceIds.Length + 1];
            for (int i = 0; i < d.tutorialCompletedSequenceIds.Length; i++)
                next[i] = d.tutorialCompletedSequenceIds[i];
            next[next.Length - 1] = sequenceId;
            d.tutorialCompletedSequenceIds = next;
        }
    }
}
