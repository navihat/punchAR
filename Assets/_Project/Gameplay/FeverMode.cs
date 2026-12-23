using System;
using UnityEngine;

// FEVER: while the combo is at or above startCombo the arena switches to a hotter palette, the
// bloom gets stronger and the HUD shows a FEVER banner. Visual only: the score is not changed.
// Level eases 0 -> 1 so lights and post-processing blend instead of snapping.
public class FeverMode : MonoBehaviour
{
    public ScoreKeeper score;
    [Tooltip("Fever ends with the level. Empty = combo only.")]
    public TargetSpawner spawner;
    [Min(1)] public int startCombo = 15;
    [Tooltip("Blend speed of Level, 1/s.")]
    public float blendSpeed = 3f;

    public bool Active { get; private set; }
    public float Level { get; private set; }

    // true when fever starts, false when it ends (combo broken or a new run).
    public event Action<bool> Changed;

    void Update()
    {
        bool on = score != null && score.Combo >= startCombo && (spawner == null || spawner.Running);
        if (on != Active)
        {
            Active = on;
            Changed?.Invoke(on);
        }
        Level = Mathf.MoveTowards(Level, on ? 1f : 0f, blendSpeed * Time.unscaledDeltaTime);
    }
}
