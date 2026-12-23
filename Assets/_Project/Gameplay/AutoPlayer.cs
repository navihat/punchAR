using UnityEngine;
using UnityEngine.InputSystem;

// Dev tool: plays the level by itself (press P to toggle). Strikes each target with the right
// hand and kind once it is deep enough into the hit zone, missing on purpose with missChance.
// Goes through GameManager like any other strike source. Runs it took part in are not saved to the
// leaderboard (GameFlow) and are marked "auto" in the exported CSV. Use it to test HUD, scoring
// and level files without a webcam.
public class AutoPlayer : MonoBehaviour
{
    public GameManager gameManager;
    public StrikeJudge judge;
    public bool active;
    [Range(0f, 1f)] public float missChance = 0.1f;
    [Tooltip("0 = strike at the far edge of the hit zone, 1 = at the near edge.")]
    [Range(0f, 1f)] public float strikeDepth = 0.5f;

    readonly System.Collections.Generic.HashSet<Target> decided = new System.Collections.Generic.HashSet<Target>();

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.pKey.wasPressedThisFrame)
        {
            active = !active;
            Debug.Log($"[AutoPlayer] {(active ? "on" : "off")}");
        }
        if (!active || gameManager == null || judge == null || judge.Paused) return;

        float strikeZ = Mathf.Lerp(judge.hitZoneFarZ, judge.hitZoneNearZ, strikeDepth);
        foreach (var t in Target.Active.ToArray())
        {
            if (t.Resolved || decided.Contains(t) || judge.ZAtStrike(t) > strikeZ) continue;
            if (t.Kind == StrikeKinds.Block)
            {
                Target partner = t.BlockPartner;
                if (partner == null || partner.Resolved || judge.ZAtStrike(partner) > strikeZ) continue;
                decided.Add(partner);
            }
            decided.Add(t);
            if (Random.value < missChance) continue;
            if (t.Kind == StrikeKinds.Block) gameManager.OnBlock();
            else gameManager.OnStrike(t.Hand, t.Kind);
        }
        decided.RemoveWhere(t => t == null);
    }
}
