using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

public static class VillageEconomyCsvImporter
{
    const string DefaultConfigAssetPath = "Assets/Resources/Economy/VillageEconomyConfig.asset";

    [MenuItem("Tools/Village/Economy/Import CSV (buildingId/buildCount/targetTier/currencyId/amount)...")]
    public static void ImportCsv()
    {
        string csvPath = EditorUtility.OpenFilePanel("Import Economy CSV", Application.dataPath, "csv");
        if (string.IsNullOrEmpty(csvPath))
            return;

        string assetPath = DefaultConfigAssetPath;
        var cfg = LoadOrCreateConfig(assetPath);
        if (cfg == null)
            return;

        try
        {
            var entries = ParseCsvToEntries(csvPath);
            cfg.ReplaceAll(entries);
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[VillageEconomyCsvImporter] Imported {entries.Length} price entries into `{assetPath}`");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageEconomyCsvImporter] Import failed: {ex}");
        }
    }

    [MenuItem("Tools/Village/Economy/Import CSV Folder (merge all *.csv)...")]
    public static void ImportCsvFolder()
    {
        string folder = EditorUtility.OpenFolderPanel("Import Economy CSV Folder", Application.dataPath, "");
        if (string.IsNullOrEmpty(folder))
            return;

        string[] files;
        try
        {
            files = Directory.GetFiles(folder, "*.csv", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageEconomyCsvImporter] Failed to enumerate csv files: {ex.Message}");
            return;
        }

        if (files == null || files.Length == 0)
        {
            Debug.LogWarning($"[VillageEconomyCsvImporter] No .csv files in folder: {folder}");
            return;
        }

        string assetPath = DefaultConfigAssetPath;
        var cfg = LoadOrCreateConfig(assetPath);
        if (cfg == null)
            return;

        try
        {
            var entries = ParseCsvToEntries(files);
            cfg.ReplaceAll(entries);
            EditorUtility.SetDirty(cfg);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[VillageEconomyCsvImporter] Imported {entries.Length} price entries from folder `{folder}` into `{assetPath}` (files={files.Length})");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[VillageEconomyCsvImporter] Import folder failed: {ex}");
        }
    }

    static VillageEconomyConfig LoadOrCreateConfig(string assetPath)
    {
        var cfg = AssetDatabase.LoadAssetAtPath<VillageEconomyConfig>(assetPath);
        if (cfg != null)
            return cfg;

        string dir = Path.GetDirectoryName(assetPath);
        if (!string.IsNullOrEmpty(dir) && !AssetDatabase.IsValidFolder(dir))
        {
            CreateFoldersRecursively(dir);
        }

        cfg = ScriptableObject.CreateInstance<VillageEconomyConfig>();
        AssetDatabase.CreateAsset(cfg, assetPath);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return cfg;
    }

    static void CreateFoldersRecursively(string assetDir)
    {
        // assetDir: "Assets/Resources/Economy"
        assetDir = assetDir.Replace('\\', '/');
        if (!assetDir.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) && assetDir != "Assets")
            throw new InvalidOperationException($"Invalid Assets folder path: {assetDir}");

        string[] parts = assetDir.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        string cur = parts[0]; // Assets
        for (int i = 1; i < parts.Length; i++)
        {
            string next = $"{cur}/{parts[i]}";
            if (!AssetDatabase.IsValidFolder(next))
                AssetDatabase.CreateFolder(cur, parts[i]);
            cur = next;
        }
    }

    static VillageEconomyConfig.PriceEntry[] ParseCsvToEntries(string csvPath)
    {
        var dict = new Dictionary<(string id, int count, int tier), List<VillageEconomyConfig.CostLine>>();
        MergeCsvFileIntoDict(csvPath, dict);
        return DictToEntries(dict);
    }

    static VillageEconomyConfig.PriceEntry[] ParseCsvToEntries(IEnumerable<string> csvPaths)
    {
        // key = (priceId,count,tier)
        var dict = new Dictionary<(string id, int count, int tier), List<VillageEconomyConfig.CostLine>>();
        if (csvPaths == null)
            return Array.Empty<VillageEconomyConfig.PriceEntry>();

        int fileCount = 0;
        foreach (string p in csvPaths)
        {
            if (string.IsNullOrEmpty(p))
                continue;
            if (!File.Exists(p))
                continue;
            fileCount++;
            MergeCsvFileIntoDict(p, dict);
        }

        if (fileCount == 0)
            return Array.Empty<VillageEconomyConfig.PriceEntry>();

        return DictToEntries(dict);
    }

    static void MergeCsvFileIntoDict(string csvPath, Dictionary<(string id, int count, int tier), List<VillageEconomyConfig.CostLine>> dict)
    {
        if (string.IsNullOrEmpty(csvPath) || dict == null)
            return;

        using var fs = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sr = new StreamReader(fs, DetectEncoding(fs) ?? Encoding.UTF8, detectEncodingFromByteOrderMarks: true);

        bool headerProcessed = false;
        Dictionary<string, int> colIndex = null;
        int lineNo = 0;
        while (!sr.EndOfStream)
        {
            string line = sr.ReadLine();
            lineNo++;
            if (string.IsNullOrWhiteSpace(line))
                continue;

            var cols = SplitCsvLine(line);
            if (cols.Count == 0)
                continue;

            // header
            if (!headerProcessed)
            {
                headerProcessed = true;
                colIndex = BuildColumnIndex(cols);
                continue;
            }

            if (cols.Count < 5)
            {
                Debug.LogWarning($"[VillageEconomyCsvImporter] {Path.GetFileName(csvPath)} Line {lineNo}: columns < 5, skipped: {line}");
                continue;
            }

            // Support both legacy headers:
            // - priceId,count,tier,good,amount
            // and new headers:
            // - buildingId,buildCount,targetTier,currencyId,amount
            string id = GetCol(cols, colIndex, "buildingId", "priceId", "targetId").Trim();
            if (string.IsNullOrEmpty(id))
                continue;

            string countStr = GetCol(cols, colIndex, "buildCount", "count").Trim();
            if (!int.TryParse(countStr, out int count) || count < 1)
            {
                Debug.LogWarning($"[VillageEconomyCsvImporter] {Path.GetFileName(csvPath)} Line {lineNo}: invalid buildCount `{countStr}`, skipped.");
                continue;
            }

            string tierStr = GetCol(cols, colIndex, "targetTier", "tier").Trim();
            if (!int.TryParse(tierStr, out int tier) || tier < 1)
            {
                Debug.LogWarning($"[VillageEconomyCsvImporter] {Path.GetFileName(csvPath)} Line {lineNo}: invalid targetTier `{tierStr}`, skipped. (tier must be int >= 1)");
                continue;
            }

            string goodStr = GetCol(cols, colIndex, "currencyId", "good").Trim();
            if (!Enum.TryParse(goodStr, ignoreCase: true, out VillageGoodType good))
            {
                Debug.LogWarning($"[VillageEconomyCsvImporter] {Path.GetFileName(csvPath)} Line {lineNo}: invalid currencyId `{goodStr}`, skipped.");
                continue;
            }

            string amountStr = GetCol(cols, colIndex, "amount").Trim();
            if (!int.TryParse(amountStr, out int amount) || amount < 0)
            {
                Debug.LogWarning($"[VillageEconomyCsvImporter] {Path.GetFileName(csvPath)} Line {lineNo}: invalid amount `{amountStr}`, skipped.");
                continue;
            }

            var key = (id, count, tier);
            if (!dict.TryGetValue(key, out var list))
            {
                list = new List<VillageEconomyConfig.CostLine>();
                dict.Add(key, list);
            }

            list.Add(new VillageEconomyConfig.CostLine { good = good, amount = amount });
        }
    }

    static VillageEconomyConfig.PriceEntry[] DictToEntries(Dictionary<(string id, int count, int tier), List<VillageEconomyConfig.CostLine>> dict)
    {
        if (dict == null || dict.Count == 0)
            return Array.Empty<VillageEconomyConfig.PriceEntry>();

        var entries = new List<VillageEconomyConfig.PriceEntry>(dict.Count);
        foreach (var kv in dict)
        {
            var e = new VillageEconomyConfig.PriceEntry
            {
                id = kv.Key.id,
                count = kv.Key.count,
                tier = kv.Key.tier,
                costs = kv.Value.ToArray()
            };
            entries.Add(e);
        }

        // Stable order for diffs/inspector readability
        entries.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.id, b.id);
            if (c != 0) return c;
            c = a.count.CompareTo(b.count);
            if (c != 0) return c;
            return a.tier.CompareTo(b.tier);
        });

        return entries.ToArray();
    }

    static Dictionary<string, int> BuildColumnIndex(List<string> headerCols)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < headerCols.Count; i++)
        {
            string key = (headerCols[i] ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(key))
                continue;
            if (!map.ContainsKey(key))
                map.Add(key, i);
        }
        return map;
    }

    static string GetCol(List<string> cols, Dictionary<string, int> colIndex, params string[] names)
    {
        if (cols == null || cols.Count == 0)
            return string.Empty;

        // If header missing or not parsed, fall back to old positional format.
        if (colIndex == null || colIndex.Count == 0)
        {
            // Legacy order: 0=id,1=count,2=tier,3=good,4=amount
            // New order:    0=buildingId,1=buildCount,2=targetTier,3=currencyId,4=amount
            // Both share same positional indices for the 5 base columns.
            if (names != null && names.Length > 0)
            {
                string n = names[0];
                int idx = n.Equals("amount", StringComparison.OrdinalIgnoreCase) ? 4 :
                          (n.Equals("currencyId", StringComparison.OrdinalIgnoreCase) || n.Equals("good", StringComparison.OrdinalIgnoreCase)) ? 3 :
                          (n.Equals("targetTier", StringComparison.OrdinalIgnoreCase) || n.Equals("tier", StringComparison.OrdinalIgnoreCase)) ? 2 :
                          (n.Equals("buildCount", StringComparison.OrdinalIgnoreCase) || n.Equals("count", StringComparison.OrdinalIgnoreCase)) ? 1 : 0;
                return idx < cols.Count ? cols[idx] ?? string.Empty : string.Empty;
            }
            return string.Empty;
        }

        for (int i = 0; i < names.Length; i++)
        {
            if (string.IsNullOrEmpty(names[i]))
                continue;
            if (colIndex.TryGetValue(names[i], out int idx) && idx >= 0 && idx < cols.Count)
                return cols[idx] ?? string.Empty;
        }
        return string.Empty;
    }

    static Encoding DetectEncoding(FileStream fs)
    {
        // very small BOM sniff
        long pos = fs.Position;
        fs.Position = 0;
        Span<byte> bom = stackalloc byte[4];
        int n = fs.Read(bom);
        fs.Position = pos;
        if (n >= 3 && bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF) return Encoding.UTF8;
        return null;
    }

    static List<string> SplitCsvLine(string line)
    {
        var result = new List<string>();
        if (line == null)
            return result;

        var sb = new StringBuilder();
        bool inQuotes = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (inQuotes)
            {
                if (ch == '\"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '\"')
                    {
                        sb.Append('\"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    sb.Append(ch);
                }
            }
            else
            {
                if (ch == ',')
                {
                    result.Add(sb.ToString());
                    sb.Clear();
                }
                else if (ch == '\"')
                {
                    inQuotes = true;
                }
                else
                {
                    sb.Append(ch);
                }
            }
        }

        result.Add(sb.ToString());
        return result;
    }
}

