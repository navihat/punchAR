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

// Level file (JSON, Assets/_Project/Gameplay/Levels/). Edit the file to change order and speed.
[Serializable]
public class LevelData
{
    public string name = "Level";
    public string difficulty = "";
    public float defaultSpeed = 5f;
    public int endPaddingMs = 1500;   // time after the last note before the level ends
    public LevelNote[] notes = new LevelNote[0];

    public static LevelData FromJson(string json)
    {
        var level = JsonUtility.FromJson<LevelData>(json);
        if (level.notes == null) level.notes = new LevelNote[0];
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
