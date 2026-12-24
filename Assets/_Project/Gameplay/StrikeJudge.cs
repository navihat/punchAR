using System;
using UnityEngine;

public enum HitGrade { Perfect, Great, Good }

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

    [Header("Latency compensation")]
    [Tooltip("Time from the player's real move to the strike event reaching Unity (webcam + recognizer + " +
             "gesture window + UDP), in ms. A strike is judged against where each target was that long ago, " +
             "and a target counts as missed only that much later. 0 = off.")]
    [Range(0, 400)] public int latencyCompMs = 150;

    public ScoreKeeper score;

    // (result, hand, kind) for HUD, sound, effects.
    public event Action<StrikeResult, string, string> Judged;
    // (world position of the broken target, points gained) for floating score text.
    public event Action<Vector3, int> Scored;
    // (world position, grade) for every hit: timing grade from how close to the zone centre
    // the target was when the player moved. Visual only, does not change the score.
    public event Action<Vector3, HitGrade> Graded;

    [Header("Timing grades (share of half the zone depth from its centre)")]
    [Range(0f, 1f)] public float perfectWithin = 0.35f;
    [Range(0f, 1f)] public float greatWithin = 0.7f;

    public int Perfects { get; private set; }

    // Timing of the last hit against the zone centre, latency compensated (ms, > 0 = late).
    public float LastOffsetMs { get; private set; }

    // Set by GameFlow while the game is paused: strikes are still reported (as Ignored, so a gesture
    // can resume the game) but no longer hit the frozen targets.
    public bool Paused { get; set; }
    public void ResetGrades() => Perfects = 0;

    public StrikeResult OnStrike(string hand, string kind)
    {
        if (kind == StrikeKinds.Block) return StrikeResult.Ignored;
        if (Paused)
        {
            Apply(StrikeResult.Ignored, hand, kind);
            return StrikeResult.Ignored;
        }

        Target own = NearestInZone(hand);
        StrikeResult result;
        if (own != null)
        {
            if (own.Kind == kind)
            {
                Vector3 pos = own.transform.position;
                var grade = Grade(own);
                own.Break();
                return RegisterHit(pos, hand, kind, grade);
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
        if (Paused) return StrikeResult.Ignored;
        Target left = NearestInZone(StrikeKinds.Left);
        Target right = NearestInZone(StrikeKinds.Right);
        if (left != null && right != null && left.BlockPartner == right)
        {
            Vector3 center = (left.transform.position + right.transform.position) * 0.5f;
            var grade = Grade(left);
            left.Break();
            right.Break();
            return RegisterHit(center, StrikeKinds.Both, StrikeKinds.Block, grade);
        }

        bool otherKindInZone = (left != null && left.Kind != StrikeKinds.Block) ||
                               (right != null && right.Kind != StrikeKinds.Block);
        if (!penalizeWrongStrike || !otherKindInZone) return StrikeResult.Ignored;

        Apply(StrikeResult.WrongKind, StrikeKinds.Both, StrikeKinds.Block);
        return StrikeResult.WrongKind;
    }

    public void ReportMiss(Target t) =>
        Apply(StrikeResult.Miss, t.Kind == StrikeKinds.Block ? StrikeKinds.Both : t.Hand, t.Kind);

    StrikeResult RegisterHit(Vector3 position, string hand, string kind, HitGrade grade)
    {
        int points = score != null ? score.Register(StrikeResult.Hit) : 0;
        if (grade == HitGrade.Perfect) Perfects++;
        Debug.Log($"[StrikeJudge] Hit {hand} {kind} +{points} {grade}");
        Scored?.Invoke(position, points);
        Graded?.Invoke(position, grade);
        Judged?.Invoke(StrikeResult.Hit, hand, kind);
        return StrikeResult.Hit;
    }

    HitGrade Grade(Target t)
    {
        float center = (hitZoneNearZ + hitZoneFarZ) / 2f;
        float half = Mathf.Max(0.01f, (hitZoneFarZ - hitZoneNearZ) / 2f);
        float ahead = ZAtStrike(t) - center;
        LastOffsetMs = -ahead / Mathf.Max(0.01f, t.Speed) * 1000f;
        float off = Mathf.Abs(ahead) / half;
        return off <= perfectWithin ? HitGrade.Perfect : off <= greatWithin ? HitGrade.Great : HitGrade.Good;
    }

    // Where the target was latencyCompMs ago, i.e. when the player actually moved.
    public float ZAtStrike(Target t) => t.transform.position.z + t.Speed * latencyCompMs / 1000f;

    // A target at this speed is missed once a strike arriving now could no longer hit it.
    public float MissZFor(float speed) => hitZoneNearZ - speed * latencyCompMs / 1000f;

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
            float z = ZAtStrike(t);
            if (z < hitZoneNearZ || z > hitZoneFarZ) continue;
            if (best == null || z < ZAtStrike(best)) best = t;
        }
        return best;
    }
}
