using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using UnityEngine.Networking;
#endif

public static class LevelLoader
{
    const string LevelsFolder = "Levels";
    const string StagesSubfolder = "stages";
    const int SplitStageCacheMax = 8;

    static readonly Dictionary<string, ChapterData> ChapterCache = new Dictionary<string, ChapterData>();
    static readonly Dictionary<string, int> SplitStageCountCache = new Dictionary<string, int>();
    static readonly Dictionary<string, Dictionary<int, LevelData>> SplitStageCache = new Dictionary<string, Dictionary<int, LevelData>>();
    static readonly Dictionary<string, LinkedList<int>> SplitStageLru = new Dictionary<string, LinkedList<int>>();

    /// <summary>메모리에 캐시된 챕터·스테이지 데이터를 비웁니다. JSON 교체 후 호출.</summary>
    public static void InvalidateChapterCache(string chapterFileName = null)
    {
        if (string.IsNullOrWhiteSpace(chapterFileName))
        {
            ChapterCache.Clear();
            SplitStageCountCache.Clear();
            SplitStageCache.Clear();
            SplitStageLru.Clear();
            return;
        }

        string key = ChapterFileName.Normalize(chapterFileName);
        ChapterCache.Remove(key);
        SplitStageCountCache.Remove(key);
        SplitStageCache.Remove(key);
        SplitStageLru.Remove(key);
    }

    /// <summary>챕터 스테이지 개수. 분할(index.json) 또는 레거시 단일 JSON.</summary>
    public static int GetStageCount(string fileName)
    {
        string key = ChapterFileName.Normalize(fileName);
        if (TryGetSplitStageCount(key, out int splitCount))
            return splitCount;

        ChapterData chapter = LoadChapter(fileName);
        return chapter?.stages != null ? chapter.stages.Length : 0;
    }

    /// <summary>
    /// WebGL: 스테이지 1개 JSON을 캐시에 넣기까지 코루틴으로 대기합니다.
    /// 분할 챕터가 아니면 <see cref="LoadChapterIntoCacheAsync"/>와 동일하게 전체 챕터를 로드합니다.
    /// </summary>
    public static IEnumerator LoadStageIntoCacheAsync(string fileName, int stageIndex)
    {
        string key = ChapterFileName.Normalize(fileName);
        if (stageIndex < 0)
            yield break;

        if (UsesSplitLayout(key))
        {
            if (IsSplitStageCached(key, stageIndex))
                yield break;

#if UNITY_WEBGL && !UNITY_EDITOR
            string url = BuildSplitStageUrl(key, stageIndex);
            using (UnityWebRequest req = UnityWebRequest.Get(url))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    Debug.LogError($"[LevelLoader] WebGL stage load failed: {url} ({req.error})");
                    yield break;
                }

                LevelData data = JsonUtility.FromJson<LevelData>(req.downloadHandler.text);
                if (data != null)
                    CacheSplitStage(key, stageIndex, data);
            }
#else
            LevelData data = LoadSplitStageFromDisk(key, stageIndex);
            if (data != null)
                CacheSplitStage(key, stageIndex, data);
#endif
            yield break;
        }

        yield return LoadChapterIntoCacheAsync(fileName);
    }

    /// <summary>
    /// WebGL: StreamingAssets JSON을 캐시에 넣기까지 코루틴으로 기다려야 합니다(동기 대기 시 데드락).
    /// 그 외 플랫폼: 동기 LoadChapter로 즉시 캐시합니다.
    /// </summary>
    public static IEnumerator LoadChapterIntoCacheAsync(string fileName)
    {
        string key = ChapterFileName.Normalize(fileName);
        if (UsesSplitLayout(key))
            yield break;

        if (ChapterCache.ContainsKey(key))
            yield break;

#if UNITY_WEBGL && !UNITY_EDITOR
        string baseUrl = Application.streamingAssetsPath.TrimEnd('/', '\\');
        string url = $"{baseUrl}/{LevelsFolder}/{key}.json".Replace("\\", "/");
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.LogError($"[LevelLoader] WebGL StreamingAssets load failed: {url} ({req.error})");
                yield break;
            }
            ChapterData data = JsonUtility.FromJson<ChapterData>(req.downloadHandler.text);
            if (data != null)
                ChapterCache[key] = data;
        }
#else
        LoadChapter(fileName);
        yield break;
#endif
    }

    /// <summary>
    /// 챕터 JSON 로드 (레거시 단일 파일). 분할 챕터는 null — <see cref="LoadStage"/> 사용.
    /// </summary>
    public static ChapterData LoadChapter(string fileName)
    {
        string key = ChapterFileName.Normalize(fileName);
        if (UsesSplitLayout(key))
            return null;

        if (ChapterCache.TryGetValue(key, out ChapterData cached))
            return cached;

#if UNITY_WEBGL && !UNITY_EDITOR
        Debug.LogError(
            "[LevelLoader] WebGL에서는 챕터 JSON이 캐시에 없습니다. LoadChapterIntoCacheAsync를 먼저 호출하세요.");
        return null;
#else
        string path = Path.Combine(Application.streamingAssetsPath, LevelsFolder, key + ".json");
        if (!File.Exists(path))
            return null;
        string json = File.ReadAllText(path);
        ChapterData data = JsonUtility.FromJson<ChapterData>(json);
        if (data != null)
            ChapterCache[key] = data;
        return data;
#endif
    }

    /// <summary>챕터에서 스테이지 1개. 분할이면 stages/{index:D4}.json 지연 로드.</summary>
    public static LevelData LoadStage(string chapterFileName, int stageIndex)
    {
        if (stageIndex < 0)
            return null;

        string key = ChapterFileName.Normalize(chapterFileName);
        if (UsesSplitLayout(key))
        {
            if (TryGetCachedSplitStage(key, stageIndex, out LevelData cached))
                return cached;

#if UNITY_WEBGL && !UNITY_EDITOR
            Debug.LogError(
                $"[LevelLoader] WebGL 분할 스테이지가 캐시에 없습니다. LoadStageIntoCacheAsync({chapterFileName}, {stageIndex})를 먼저 호출하세요.");
            return null;
#else
            LevelData data = LoadSplitStageFromDisk(key, stageIndex);
            if (data != null)
                CacheSplitStage(key, stageIndex, data);
            return data;
#endif
        }

        ChapterData chapter = LoadChapter(chapterFileName);
        if (chapter?.stages == null || stageIndex >= chapter.stages.Length)
            return null;
        return chapter.stages[stageIndex];
    }

    static bool UsesSplitLayout(string chapterKey)
    {
        if (SplitStageCountCache.ContainsKey(chapterKey))
            return true;

#if !UNITY_WEBGL || UNITY_EDITOR
        return EnsureSplitStageCountLoaded(chapterKey);
#else
        return false;
#endif
    }

    static bool TryGetSplitStageCount(string chapterKey, out int stageCount)
    {
        if (SplitStageCountCache.TryGetValue(chapterKey, out stageCount))
            return true;

#if !UNITY_WEBGL || UNITY_EDITOR
        if (EnsureSplitStageCountLoaded(chapterKey))
        {
            stageCount = SplitStageCountCache[chapterKey];
            return true;
        }
#endif
        stageCount = 0;
        return false;
    }

#if !UNITY_WEBGL || UNITY_EDITOR
    static bool EnsureSplitStageCountLoaded(string chapterKey)
    {
        if (SplitStageCountCache.ContainsKey(chapterKey))
            return true;

        string indexPath = GetSplitIndexPath(chapterKey);
        if (!File.Exists(indexPath))
            return false;

        string json = File.ReadAllText(indexPath);
        ChapterIndexData index = JsonUtility.FromJson<ChapterIndexData>(json);
        if (index == null || index.stageCount <= 0)
            return false;

        SplitStageCountCache[chapterKey] = index.stageCount;
        return true;
    }
#endif

    static string GetSplitIndexPath(string chapterKey) =>
        Path.Combine(Application.streamingAssetsPath, LevelsFolder, chapterKey, "index.json");

    static string GetSplitStagePath(string chapterKey, int stageIndex) =>
        Path.Combine(Application.streamingAssetsPath, LevelsFolder, chapterKey, StagesSubfolder, stageIndex.ToString("D4") + ".json");

    static string BuildSplitStageUrl(string chapterKey, int stageIndex)
    {
        string baseUrl = Application.streamingAssetsPath.TrimEnd('/', '\\');
        return $"{baseUrl}/{LevelsFolder}/{chapterKey}/{StagesSubfolder}/{stageIndex:D4}.json".Replace("\\", "/");
    }

#if !UNITY_WEBGL || UNITY_EDITOR
    static LevelData LoadSplitStageFromDisk(string chapterKey, int stageIndex)
    {
        if (!TryGetSplitStageCount(chapterKey, out int count) || stageIndex >= count)
            return null;

        string path = GetSplitStagePath(chapterKey, stageIndex);
        if (!File.Exists(path))
        {
            Debug.LogError($"[LevelLoader] 스테이지 파일 없음: {path}");
            return null;
        }

        return JsonUtility.FromJson<LevelData>(File.ReadAllText(path));
    }
#endif

    static bool IsSplitStageCached(string chapterKey, int stageIndex) =>
        TryGetCachedSplitStage(chapterKey, stageIndex, out _);

    static bool TryGetCachedSplitStage(string chapterKey, int stageIndex, out LevelData data)
    {
        data = null;
        if (!SplitStageCache.TryGetValue(chapterKey, out var byIndex))
            return false;
        return byIndex.TryGetValue(stageIndex, out data) && data != null;
    }

    static void CacheSplitStage(string chapterKey, int stageIndex, LevelData data)
    {
        if (data == null)
            return;

        if (!SplitStageCache.TryGetValue(chapterKey, out var byIndex))
        {
            byIndex = new Dictionary<int, LevelData>();
            SplitStageCache[chapterKey] = byIndex;
            SplitStageLru[chapterKey] = new LinkedList<int>();
        }

        byIndex[stageIndex] = data;
        TouchSplitStageLru(chapterKey, stageIndex);
        TrimSplitStageCache(chapterKey);
    }

    static void TouchSplitStageLru(string chapterKey, int stageIndex)
    {
        if (!SplitStageLru.TryGetValue(chapterKey, out var lru))
            return;

        for (var node = lru.First; node != null; node = node.Next)
        {
            if (node.Value != stageIndex)
                continue;
            lru.Remove(node);
            lru.AddFirst(node);
            return;
        }

        lru.AddFirst(stageIndex);
    }

    static void TrimSplitStageCache(string chapterKey)
    {
        if (!SplitStageLru.TryGetValue(chapterKey, out var lru))
            return;
        if (!SplitStageCache.TryGetValue(chapterKey, out var byIndex))
            return;

        while (lru.Count > SplitStageCacheMax)
        {
            int evict = lru.Last.Value;
            lru.RemoveLast();
            byIndex.Remove(evict);
        }
    }

    /// <summary>
    /// WebGL: 분할 챕터 index.json(stageCount)을 캐시합니다. 스테이지 팝업 등에서 먼저 호출.
    /// </summary>
    public static IEnumerator EnsureChapterIndexCachedAsync(string fileName)
    {
        string key = ChapterFileName.Normalize(fileName);
        if (SplitStageCountCache.ContainsKey(key) || ChapterCache.ContainsKey(key))
            yield break;

#if UNITY_WEBGL && !UNITY_EDITOR
        string baseUrl = Application.streamingAssetsPath.TrimEnd('/', '\\');
        string url = $"{baseUrl}/{LevelsFolder}/{key}/index.json".Replace("\\", "/");
        using (UnityWebRequest req = UnityWebRequest.Get(url))
        {
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
                yield break;

            ChapterIndexData index = JsonUtility.FromJson<ChapterIndexData>(req.downloadHandler.text);
            if (index != null && index.stageCount > 0)
                SplitStageCountCache[key] = index.stageCount;
        }
#else
        EnsureSplitStageCountLoaded(key);
        yield break;
#endif
    }
}
