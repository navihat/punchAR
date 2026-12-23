using UnityEngine;
using UnityEngine.InputSystem;

// Feeds strikes into StrikeJudge from two sources:
//   1. UDP "strike" messages from Python (via UdpReceiver event)
//   2. Keyboard, as a fallback for development without webcam:
//        F / J = PUNCH_STRAIGHT left / right
//        D + K = BLOCK          both hands
//        S / L = OPEN_PALM      left / right
// Both sources use the same judge after the two hands of a BLOCK are confirmed.
public class GameManager : MonoBehaviour
{
    public UdpReceiver receiver;
    public StrikeJudge judge;
    public bool keyboardStrikes = true;

    // Capture time (Unix ms) of the UDP strike being judged right now; 0 for keyboard and auto-play.
    // Lets HitRateExporter measure camera -> game latency for each strike.
    public long CurrentStrikeT { get; private set; }

    const int LeftBlock = 1;
    const int RightBlock = 2;
    long blockTimestamp;
    int blockHands;

    void OnEnable()
    {
        if (receiver == null) receiver = FindFirstObjectByType<UdpReceiver>();
        if (receiver != null) receiver.OnStrikeReceived += HandleStrike;
    }

    void OnDisable()
    {
        if (receiver != null) receiver.OnStrikeReceived -= HandleStrike;
        blockTimestamp = 0;
        blockHands = 0;
    }

    void HandleStrike(StrikeMessage s)
    {
        CurrentStrikeT = s.t;
        try { JudgeStrike(s); }
        finally { CurrentStrikeT = 0; }
    }

    void JudgeStrike(StrikeMessage s)
    {
        if (s.kind != StrikeKinds.Block)
        {
            OnStrike(s.hand, s.kind);
            return;
        }

        int hand = s.hand switch
        {
            StrikeKinds.Left => LeftBlock,
            StrikeKinds.Right => RightBlock,
            _ => 0,
        };
        if (hand == 0 || s.t <= 0 || s.t < blockTimestamp) return;

        // Decision Logic timestamps both hands with the same camera frame. Retain the
        // newest candidate across Unity frames and discard older or duplicate packets.
        if (s.t > blockTimestamp)
        {
            blockTimestamp = s.t;
            blockHands = 0;
        }
        if ((blockHands & hand) != 0) return;

        blockHands |= hand;
        if (blockHands == (LeftBlock | RightBlock))
        {
            Debug.Log($"[GameManager] BLOCK pair t={blockTimestamp}");
            OnBlock();
        }
    }

    void Update()
    {
        if (keyboardStrikes) ReadKeyboard();
    }

    void ReadKeyboard()
    {
        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.fKey.wasPressedThisFrame) OnStrike(StrikeKinds.Left, StrikeKinds.PunchStraight);
        if (kb.jKey.wasPressedThisFrame) OnStrike(StrikeKinds.Right, StrikeKinds.PunchStraight);
        if (kb.dKey.isPressed && kb.kKey.isPressed && (kb.dKey.wasPressedThisFrame || kb.kKey.wasPressedThisFrame))
            OnBlock();
        if (kb.sKey.wasPressedThisFrame) OnStrike(StrikeKinds.Left, StrikeKinds.OpenPalm);
        if (kb.lKey.wasPressedThisFrame) OnStrike(StrikeKinds.Right, StrikeKinds.OpenPalm);
    }

    public void OnBlock()
    {
        if (judge != null) judge.OnBlock();
    }

    public void OnStrike(string hand, string kind)
    {
        if (judge != null) judge.OnStrike(hand, kind);
        else Debug.Log($"Strike {hand} {kind} (no StrikeJudge assigned)");
    }
}
