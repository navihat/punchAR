using System;
using System.Collections.Generic;
using UnityEngine;

// A shape flying toward the camera along -Z. Belongs to one side (hand) and needs one strike kind.
// The spawner sets it up; StrikeJudge decides hits; the target reports a miss itself
// when it flies past the near edge of the hit zone.
public class Target : MonoBehaviour
{
    // All targets currently flying, so StrikeJudge can search them without physics.
    public static readonly List<Target> Active = new List<Target>();

    public string Hand { get; private set; }   // "Left" | "Right"
    public string Kind { get; private set; }   // StrikeKinds.*
    public bool Resolved { get; private set; }
    public float Speed => speed;
    internal Target BlockPartner { get; set; }

    public event Action<StrikeResult> Completed;

    float speed;      // world units per second
    float missZ;      // z where the target counts as missed
    StrikeJudge judge;

    public void Init(string hand, string kind, float speed, float missZ, StrikeJudge judge)
    {
        Hand = hand;
        Kind = kind;
        this.speed = speed;
        this.missZ = missZ;
        this.judge = judge;
    }

    void OnEnable() => Active.Add(this);
    void OnDisable() => Active.Remove(this);

    void Update()
    {
        Target partner = BlockPartner;
        if (Resolved || (partner != null && Hand == StrikeKinds.Right)) return;

        Vector3 position = transform.position + Vector3.back * (speed * Time.deltaTime);
        transform.position = position;
        if (partner != null)
        {
            // Advance both halves together so Update order cannot split the scoring window.
            Vector3 otherPosition = partner.transform.position;
            otherPosition.z = position.z;
            partner.transform.position = otherPosition;
        }

        if (position.z >= missZ) return;

        Complete(StrikeResult.Miss);
        if (partner != null) partner.Complete(StrikeResult.Miss);
        if (judge != null) judge.ReportMiss(this);
    }

    // Removes the target without counting a hit or a miss (level stopped / restarted).
    public void Discard()
    {
        Resolved = true;
        Destroy(gameObject);
    }

    // Called by StrikeJudge on a correct strike.
    public void Break() => Complete(StrikeResult.Hit);

    void Complete(StrikeResult result)
    {
        if (Resolved) return;
        Resolved = true;
        try
        {
            Completed?.Invoke(result);
        }
        catch (Exception ex)
        {
            // Feedback failures should not leave the game waiting for a resolved target.
            Debug.LogException(ex, this);
        }
        Destroy(gameObject);
    }
}
