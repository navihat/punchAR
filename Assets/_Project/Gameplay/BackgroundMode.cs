using System;
using UnityEngine;
using UnityEngine.InputSystem;
using PunchAR.Hand3D;

// Two backgrounds, switched with B or the menu button, remembered between sessions:
//   Neon  the night arena, webcam in the corner window;
//   AR    the webcam image fills the screen behind the track, launcher and targets. The arena is
//         hidden, the track is see-through, and the 3D hands sit on the player's real hands.
// Until the first webcam image arrives the AR background stays dark (see WaitingForWebcam).
public class BackgroundMode : MonoBehaviour
{
    [Tooltip("Hidden in AR mode.")]
    public GameObject arena;
    public Renderer track;
    [Tooltip("See-through track for AR mode.")]
    public Material trackAr;
    [Tooltip("Brightness of the webcam image in AR mode; below 1 keeps the neon readable on top of it.")]
    [Range(0f, 1f)] public float arBrightness = 0.75f;

    public bool Ar { get; private set; }
    public bool WaitingForWebcam => Ar && !HasImage;
    public event Action Changed;

    WebcamBackground webcam;
    Hand3DVisualizer hands;
    Material trackNeon;
    bool fullScreen;

    bool HasImage => webcam != null && webcam.LastFrame >= 0;

    void Start()
    {
        webcam = FindAnyObjectByType<WebcamBackground>();
        hands = FindAnyObjectByType<Hand3DVisualizer>();
        if (track != null) trackNeon = track.sharedMaterial;
        if (GameSettings.ArBackground) Set(true);
    }

    public void Toggle() => Set(!Ar);

    public void Set(bool ar)
    {
        if (ar == Ar) return;
        Ar = ar;
        GameSettings.ArBackground = ar;
        if (arena != null) arena.SetActive(!ar);
        if (track != null && trackAr != null) track.sharedMaterial = ar ? trackAr : trackNeon;
        // Pose x, y are 0..1 of the webcam image, which only matches the screen when the image fills it.
        // The field is private with no setter, so it is written through the serializer.
        if (hands != null)
            JsonUtility.FromJsonOverwrite("{\"useCameraViewportMapping\":" + (ar ? "true" : "false") + "}", hands);
        UpdateWebcam();
        Changed?.Invoke();
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.bKey.wasPressedThisFrame) Toggle();
        if (Ar && !fullScreen && HasImage) UpdateWebcam();   // first image arrived
    }

    void UpdateWebcam()
    {
        bool want = Ar && HasImage;
        if (webcam == null || want == fullScreen) return;
        fullScreen = want;
        if (want) webcam.Show(WebcamBackground.Layout.FullScreen, arBrightness);
        else webcam.Show(WebcamBackground.Layout.BottomRight, 1f);
    }
}
