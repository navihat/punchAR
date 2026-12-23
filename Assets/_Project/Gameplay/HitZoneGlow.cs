using UnityEngine;

// Timing cue on the hit zones, so the player can see the right moment to strike:
//   - a neon frame per lane, dim when the lane is empty, brighter as a target comes closer and
//     brightest while the target is inside the PERFECT window;
//   - an aim ring that shrinks onto the frame and meets it exactly when the target reaches the zone
//     centre, so the moment can be anticipated instead of reacted to.
// Uses the target's drawn position: StrikeJudge already compensates the recognition delay, so the
// best moment to MOVE is when the target is seen at the centre. Visual only, never changes a result.
// The translucent boxes themselves are coloured by HitZoneDisplay (Targets/).
public class HitZoneGlow : MonoBehaviour
{
    public TargetSpawner spawner;
    [Tooltip("Unlit material; tinted per line with HDR colours so the lines glow through the bloom.")]
    public Material lineMaterial;
    public Color leftColor = new Color(0.25f, 0.6f, 1f);
    public Color rightColor = new Color(1f, 0.3f, 0.35f);

    [Header("Frame")]
    public float frameSize = 0.8f;
    public float frameWidth = 0.014f;
    public float perfectWidth = 0.034f;
    public float idleIntensity = 0.3f;
    public float nearIntensity = 1.3f;
    public float perfectIntensity = 3.2f;

    [Header("Aim ring")]
    [Tooltip("The ring appears this long before the target reaches the zone centre (ms).")]
    [Min(1f)] public float ringLeadMs = 900f;
    [Tooltip("Ring size when it appears, relative to the frame.")]
    [Min(1f)] public float ringStartScale = 1.8f;
    public float ringWidth = 0.018f;

    class Lane
    {
        public string hand;
        public Color color;
        public LineRenderer frame, ring;
    }

    Lane[] lanes;
    MaterialPropertyBlock mpb;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

    void Start()
    {
        if (spawner == null || spawner.judge == null || lineMaterial == null)
        {
            Debug.LogWarning("[HitZoneGlow] spawner, spawner.judge or lineMaterial is not set; no timing cue.", this);
            enabled = false;
            return;
        }
        mpb = new MaterialPropertyBlock();
        lanes = new[]
        {
            MakeLane(StrikeKinds.Left, -spawner.laneX, leftColor),
            MakeLane(StrikeKinds.Right, spawner.laneX, rightColor),
        };
    }

    Lane MakeLane(string hand, float x, Color color) => new Lane
    {
        hand = hand,
        color = color,
        frame = MakeSquare($"Frame_{hand}", x),
        ring = MakeSquare($"AimRing_{hand}", x),
    };

    LineRenderer MakeSquare(string name, float x)
    {
        var judge = spawner.judge;
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.position = new Vector3(x, spawner.laneY, (judge.hitZoneNearZ + judge.hitZoneFarZ) / 2f);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = lineMaterial;
        line.useWorldSpace = false;
        line.loop = true;
        line.numCornerVertices = 2;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        float h = frameSize / 2f;
        line.positionCount = 4;
        line.SetPositions(new[] { new Vector3(-h, -h), new Vector3(-h, h), new Vector3(h, h), new Vector3(h, -h) });
        return line;
    }

    void LateUpdate()   // after targets have moved this frame
    {
        foreach (var lane in lanes) UpdateLane(lane);
    }

    void UpdateLane(Lane lane)
    {
        var judge = spawner.judge;
        var target = Next(lane.hand, judge.hitZoneNearZ);
        if (target == null)
        {
            Draw(lane.frame, lane.color * idleIntensity, frameWidth);
            lane.ring.enabled = false;
            return;
        }

        float centre = (judge.hitZoneNearZ + judge.hitZoneFarZ) / 2f;
        float half = Mathf.Max(0.01f, (judge.hitZoneFarZ - judge.hitZoneNearZ) / 2f);
        float ahead = target.transform.position.z - centre;          // > 0: not there yet
        float off = Mathf.Abs(ahead) / half;                         // same measure as the timing grade
        float leftMs = ahead / Mathf.Max(0.01f, target.Speed) * 1000f;
        var gesture = spawner.ColorFor(target.Kind);

        if (off <= judge.perfectWithin)
        {
            Draw(lane.frame, Color.Lerp(gesture, Color.white, 0.35f) * perfectIntensity, perfectWidth);
        }
        else
        {
            // Rises over ringLeadMs before the centre; falls again on the way out of the zone.
            float k = ahead > 0f ? 1f - Mathf.Clamp01(leftMs / ringLeadMs)
                                 : 1f - Mathf.InverseLerp(judge.perfectWithin, 1f, off);
            Draw(lane.frame, Color.Lerp(lane.color * idleIntensity, gesture * nearIntensity, k), frameWidth);
        }

        bool showRing = leftMs > 0f && leftMs <= ringLeadMs;
        lane.ring.enabled = showRing;
        if (!showRing) return;
        float t = 1f - leftMs / ringLeadMs;
        // Linear, so the closing speed is constant and easy to read.
        lane.ring.transform.localScale = Vector3.one * Mathf.Lerp(ringStartScale, 1f, t);
        Draw(lane.ring, gesture * Mathf.Lerp(0.25f, 2.2f, t), ringWidth);
    }

    // The target this lane has to deal with next: the closest one that has not left the zone.
    static Target Next(string hand, float nearZ)
    {
        Target best = null;
        foreach (var t in Target.Active)
        {
            if (t.Resolved || t.Hand != hand || t.transform.position.z < nearZ) continue;
            if (best == null || t.transform.position.z < best.transform.position.z) best = t;
        }
        return best;
    }

    void Draw(LineRenderer line, Color color, float width)
    {
        color.a = 1f;
        mpb.SetColor(BaseColorId, color);
        line.SetPropertyBlock(mpb);
        line.widthMultiplier = width;
    }
}
