using System;
using System.Linq;
using UnityEngine;

// One target in a level. t = time (ms from level start) the target reaches the middle of the
// hit zone, so the schedule can be lined up with music beats later. The spawner works out
// when to launch it from the speed and the track length.
[Serializable]
public class LevelNote
{
    public int t;            // ms, arrival at hit zone center
    public string hand;      // "Left" | "Right"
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
        level.notes = level.notes.OrderBy(n => n.t).ToArray();
        return level;
    }

    // Level length: last arrival + padding.
    public int DurationMs => (notes.Length > 0 ? notes[notes.Length - 1].t : 0) + endPaddingMs;
}
