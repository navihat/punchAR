using UnityEngine;

// Is Python sending, and which hands does it see? Python sends one "pose" message per webcam frame,
// also when no hand is visible, so silence means the pipeline or the webcam has stopped.
public class PlayerSignal : MonoBehaviour
{
    public UdpReceiver receiver;
    [Tooltip("No pose message for this long = not connected (ms).")]
    public int connectedMs = 1000;

    // Seconds without a pose message. Adds clamped frame times, so one long frame hitch (messages are
    // still queued behind it) does not look like a lost webcam.
    public float SilentSeconds { get; private set; } = float.PositiveInfinity;
    public bool Connected => SilentSeconds * 1000f < connectedMs;
    // False until the first message, and again after Forget().
    public bool Seen { get; private set; }

    float leftAt = float.NegativeInfinity, rightAt = float.NegativeInfinity;
    const float HandHoldS = 0.3f;

    public bool SeesHand(string hand) =>
        Connected && Time.unscaledTime - (hand == StrikeKinds.Left ? leftAt : rightAt) < HandHoldS;

    // Stop expecting a signal (e.g. go on with the keyboard) until Python sends again.
    public void Forget()
    {
        Seen = false;
        SilentSeconds = float.PositiveInfinity;
    }

    void OnEnable()
    {
        if (receiver != null) receiver.OnPoseReceived += OnPose;
    }

    void OnDisable()
    {
        if (receiver != null) receiver.OnPoseReceived -= OnPose;
    }

    void OnPose(PoseMessage p)
    {
        Seen = true;
        SilentSeconds = 0f;
        if (p.hands == null) return;
        foreach (var h in p.hands)
        {
            if (h.hand == StrikeKinds.Left) leftAt = Time.unscaledTime;
            else if (h.hand == StrikeKinds.Right) rightAt = Time.unscaledTime;
        }
    }

    void Update() => SilentSeconds += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
}
