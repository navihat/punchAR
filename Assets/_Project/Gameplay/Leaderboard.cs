using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Local leaderboard: top runs per level, saved as JSON in Application.persistentDataPath
// (Windows: %USERPROFILE%\AppData\LocalLow\<company>\<product>\leaderboard.json), so it survives
// closing and reopening the game. Written to a temp file first, then swapped in, so a crash while
// saving cannot corrupt the board.
public class Leaderboard
{
    [Serializable]
    public class Entry
    {
        public int score;
        public int bestCombo;
        public int hits;
        public int misses;
        public float hitRate;      // 0..1
        public string dateUtc;     // ISO 8601

        public DateTime LocalTime =>
            DateTime.TryParse(dateUtc, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d)
                ? d.ToLocalTime() : DateTime.MinValue;
    }

    [Serializable] class LevelBoard { public string level; public List<Entry> entries = new List<Entry>(); }
    [Serializable] class SaveFile { public int version = 1; public List<LevelBoard> levels = new List<LevelBoard>(); }

    public const int MaxEntries = 10;
    public static string DefaultPath => Path.Combine(Application.persistentDataPath, "leaderboard.json");

    readonly string path;
    SaveFile data;

    public Leaderboard(string path = null)
    {
        this.path = path ?? DefaultPath;
        Load();
    }

    public IReadOnlyList<Entry> Top(string level) => Board(level, false)?.entries ?? (IReadOnlyList<Entry>)Array.Empty<Entry>();

    public int Best(string level)
    {
        var top = Top(level);
        return top.Count > 0 ? top[0].score : 0;
    }

    // Adds a finished run. Returns its rank (1 = best) or 0 if it did not make the board.
    public int Add(string level, Entry e)
    {
        if (string.IsNullOrEmpty(e.dateUtc)) e.dateUtc = DateTime.UtcNow.ToString("o");
        var list = Board(level, true).entries;

        // Equal score: the older run stays ahead.
        int i = 0;
        while (i < list.Count && list[i].score >= e.score) i++;
        if (i >= MaxEntries) return 0;
        list.Insert(i, e);
        if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);
        Save();
        return i + 1;
    }

    public void Clear(string level)
    {
        data.levels.RemoveAll(b => b.level == level);
        Save();
    }

    LevelBoard Board(string level, bool create)
    {
        var b = data.levels.Find(x => x.level == level);
        if (b == null && create)
        {
            b = new LevelBoard { level = level };
            data.levels.Add(b);
        }
        return b;
    }

    void Load()
    {
        data = null;
        try
        {
            if (File.Exists(path)) data = JsonUtility.FromJson<SaveFile>(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[Leaderboard] Could not read {path}: {ex.Message}. Starting a new board.");
        }
        data ??= new SaveFile();
        data.levels ??= new List<LevelBoard>();
        foreach (var b in data.levels)
        {
            b.entries ??= new List<Entry>();
            b.entries.Sort((a, c) => c.score.CompareTo(a.score));
        }
    }

    void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonUtility.ToJson(data, true));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[Leaderboard] Could not save {path}: {ex.Message}");
        }
    }
}
