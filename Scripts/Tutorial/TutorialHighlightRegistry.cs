using System.Collections.Generic;
using UnityEngine;

/// <summary>씬에 배치된 <see cref="TutorialHighlightTarget"/> ID 조회.</summary>
[DisallowMultipleComponent]
public class TutorialHighlightRegistry : MonoBehaviour
{
    public static TutorialHighlightRegistry Instance { get; private set; }

    [Tooltip("비우면 Awake/OnEnable 시 씬 전체에서 자동 수집. 비어 있지 않으면 이 목록 + 런타임 등록을 병합합니다.")]
    [SerializeField] TutorialHighlightTarget[] targets;

    readonly Dictionary<string, TutorialHighlightTarget> _byId = new();
    readonly List<TutorialHighlightTarget> _runtimeTargets = new();

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        Rebuild();
    }

    void OnEnable() => Rebuild();

    void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    /// <summary>보드 열 등 런타임 생성 타겟을 씬 고정 타겟(TargetBlock 등)과 함께 등록합니다.</summary>
    public void RegisterRuntimeTargets(IReadOnlyList<TutorialHighlightTarget> runtimeTargets)
    {
        _runtimeTargets.Clear();
        if (runtimeTargets != null)
        {
            for (int i = 0; i < runtimeTargets.Count; i++)
            {
                var t = runtimeTargets[i];
                if (t != null)
                    _runtimeTargets.Add(t);
            }
        }

        Rebuild();
    }

    public void ClearRuntimeTargets()
    {
        _runtimeTargets.Clear();
        Rebuild();
    }

    public void Rebuild()
    {
        _byId.Clear();

        bool hasSerialized = targets != null && targets.Length > 0;
        if (hasSerialized)
            AddToLookup(targets);

        if (_runtimeTargets.Count > 0)
            AddToLookup(_runtimeTargets);

        if (!hasSerialized && _runtimeTargets.Count == 0)
        {
            var found = FindObjectsByType<TutorialHighlightTarget>(
                FindObjectsInactive.Include, FindObjectsSortMode.None);
            AddToLookup(found);
        }
    }

    void AddToLookup(IReadOnlyList<TutorialHighlightTarget> list)
    {
        if (list == null)
            return;

        for (int i = 0; i < list.Count; i++)
        {
            var t = list[i];
            if (t == null || string.IsNullOrEmpty(t.targetId))
                continue;
            _byId[t.targetId] = t;
        }
    }

    public bool TryGet(string targetId, out TutorialHighlightTarget target)
    {
        target = null;
        if (string.IsNullOrEmpty(targetId))
            return false;
        return _byId.TryGetValue(targetId, out target) && target != null;
    }
}
