using System;
using UnityEngine;

public enum StrikeResult
{
    Hit,         // right hand, right kind, target inside hit zone
    WrongKind,   // right hand, target in zone, but wrong strike kind
    WrongHand,   // nothing in this hand's zone, but a target waits on the other side
    Ignored,     // no target in either zone: strike does nothing
    Miss,        // a target flew past the hit zone without a correct strike
}

// Hit/miss rules for single-hand strikes and paired BLOCK.
public class StrikeJudge : MonoBehaviour
{
    [Header("Hit zone (world Z, camera looks toward +Z)")]
    public float hitZoneNearZ = 1.5f;   // past this = miss
    public float hitZoneFarZ = 3.0f;    // closer than this = can be hit

    [Tooltip("Wrong kind / wrong hand breaks the combo. Off = such strikes do nothing.")]
    public bool penalizeWrongStrike = true;

    public ScoreKeeper score;

    // (result, hand, kind) for HUD, sound, effects.
    public event Action<StrikeResult, string, string> Judged;
    // (world position of the broken target, points gained) for floating score text.
    public event Action<Vector3, int> Scored;

    public StrikeResult OnStrike(string hand, string kind)
    {
        if (kind == StrikeKinds.Block) return StrikeResult.Ignored;

        Target own = NearestInZone(hand);
        StrikeResult result;
        if (own != null)
        {
            if (own.Kind == kind)
            {
                Vector3 pos = own.transform.position;
                own.Break();
                return RegisterHit(pos, hand, kind);
            }
            result = StrikeResult.WrongKind;
        }
        else
        {
            string other = hand == StrikeKinds.Left ? StrikeKinds.Right : StrikeKinds.Left;
            result = NearestInZone(other) != null ? StrikeResult.WrongHand : StrikeResult.Ignored;
        }

        if (!penalizeWrongStrike && (result == StrikeResult.WrongKind || result == StrikeResult.WrongHand))
            result = StrikeResult.Ignored;

        Apply(result, hand, kind);
        return result;
    }

    public StrikeResult OnBlock()
    {
        Target left = NearestInZone(StrikeKinds.Left);
        Target right = NearestInZone(StrikeKinds.Right);
        if (left != null && right != null && left.BlockPartner == right)
        {
            Vector3 center = (left.transform.position + right.transform.position) * 0.5f;
            left.Break();
            right.Break();
            return RegisterHit(center, StrikeKinds.Both, StrikeKinds.Block);
        }

        bool otherKindInZone = (left != null && left.Kind != StrikeKinds.Block) ||
                               (right != null && right.Kind != StrikeKinds.Block);
        if (!penalizeWrongStrike || !otherKindInZone) return StrikeResult.Ignored;

        Apply(StrikeResult.WrongKind, StrikeKinds.Both, StrikeKinds.Block);
        return StrikeResult.WrongKind;
    }

    public void ReportMiss(Target t) =>
        Apply(StrikeResult.Miss, t.Kind == StrikeKinds.Block ? StrikeKinds.Both : t.Hand, t.Kind);

    StrikeResult RegisterHit(Vector3 position, string hand, string kind)
    {
        int points = score != null ? score.Register(StrikeResult.Hit) : 0;
        Debug.Log($"[StrikeJudge] Hit {hand} {kind} +{points}");
        Scored?.Invoke(position, points);
        Judged?.Invoke(StrikeResult.Hit, hand, kind);
        return StrikeResult.Hit;
    }

    void Apply(StrikeResult result, string hand, string kind)
    {
        if (score != null) score.Register(result);
        Debug.Log($"[StrikeJudge] {result} {hand} {kind}");
        Judged?.Invoke(result, hand, kind);
    }

    // Target of this hand inside the hit zone, closest to the camera (the one about to be missed).
    Target NearestInZone(string hand)
    {
        Target best = null;
        foreach (var t in Target.Active)
        {
            if (t.Resolved || t.Hand != hand) continue;
            float z = t.transform.position.z;
            if (z < hitZoneNearZ || z > hitZoneFarZ) continue;
            if (best == null || z < best.transform.position.z) best = t;
        }
        return best;
    }
}
