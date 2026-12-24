using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// t is the arrival time at the hit-zone center in ms. The spawner calculates launch time
// from speed and track length. A BLOCK note spawns a pair across both lanes.
[Serializable]
public class LevelNote
{
    public int t;            // ms, arrival at hit zone center
    public string hand;      // "Left" | "Right" for single-hand notes; ignored for BLOCK
    public string kind;      // PUNCH_STRAIGHT | BLOCK | OPEN_PALM (empty = PUNCH_STRAIGHT)
    public float speed;      // m/s, 0 = level's defaultSpeed
}

// Text shown to the player from t for durationMs (practice level). Rich text is allowed.
[Serializable]
public class LevelHint
{
    public int t;            // ms, level clock
    public int durationMs;
    public string text;
}

// Level file (JSON, Assets/_Project/Gameplay/Levels/). Edit the file to change order and speed.
[Serializable]
public class LevelData
{
    public string name = "Level";
    public string difficulty = "";
    public int unlockScore = 0;       // best score needed on the previous level (0 = always open)
    public float defaultSpeed = 5f;
    public int endPaddingMs = 1500;   // time after the last note before the level ends
    public bool practice = false;     // tutorial: no leaderboard, no best score
    public LevelHint[] hints = new LevelHint[0];
    public LevelNote[] notes = new LevelNote[0];

    // Hint to show at this level time, "" = none.
    public string HintAt(float clockMs)
    {
        foreach (var h in hints)
            if (clockMs >= h.t && clockMs < h.t + h.durationMs) return h.text;
        return "";
    }

    [NonSerialized] public string id = "";   // file name, e.g. "level01"

    public static LevelData FromAsset(TextAsset file)
    {
        var level = FromJson(file.text);
        level.id = file.name;
        return level;
    }

    public static LevelData FromJson(string json)
    {
        var level = JsonUtility.FromJson<LevelData>(json);
        if (level.notes == null) level.notes = new LevelNote[0];
        if (level.hints == null) level.hints = new LevelHint[0];
        foreach (var n in level.notes)
        {
            if (string.IsNullOrEmpty(n.kind)) n.kind = StrikeKinds.PunchStraight;
            if (n.speed <= 0f) n.speed = level.defaultSpeed;
        }
        // Legacy notes may specify either lane or both at a beat. The first one supplies speed.
        var blockTimes = new HashSet<int>();
        level.notes = level.notes.Where(n => n.kind != StrikeKinds.Block || blockTimes.Add(n.t))
                                 .OrderBy(n => n.t).ToArray();
        return level;
    }

    // Level length: last arrival + padding.
    public int DurationMs => (notes.Length > 0 ? notes[notes.Length - 1].t : 0) + endPaddingMs;
}
