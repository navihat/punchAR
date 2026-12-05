using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace PunchAR.Hand3D
{
    public class Hand3DDebugOverlay : MonoBehaviour
    {
        [SerializeField] private MonoBehaviour providerSource;
        [SerializeField] private Hand3DVisualizer visualizer;
        [SerializeField] private bool showHud = true;
        [SerializeField] private bool drawSceneSkeleton = true;
        [SerializeField] private bool showWebcamSkeleton2D = true;
        [SerializeField] private bool showVirtualHandSkeleton = true;
        [SerializeField] private float hudScale = 1.25f;
        [SerializeField] private float worldSkeletonScale = 2.0f;

        private IHandInputProvider _provider;
        private string _lastStrikeText = "None";
        private string _calibStatusText = "";
        private float _calibStatusUntilTime;
        private float _fpsSmoothed = 60f;
        private Texture2D _lineTex;
        private bool _hasWebcamBg;

        private static readonly int[,] BonePairs =
        {
            {0,1},{1,2},{2,3},{3,4},
            {0,5},{5,6},{6,7},{7,8},
            {0,9},{9,10},{10,11},{11,12},
            {0,13},{13,14},{14,15},{15,16},
            {0,17},{17,18},{18,19},{19,20},
            {5,9},{9,13},{13,17}
        };

        private void Awake()
        {
            _provider = providerSource as IHandInputProvider ?? GetComponent<IHandInputProvider>();
            if (visualizer == null) visualizer = GetComponent<Hand3DVisualizer>();
            _hasWebcamBg = FindAnyObjectByType<WebcamBackground>() != null;
            _lineTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _lineTex.SetPixel(0, 0, Color.white);
            _lineTex.Apply();
        }

        private void OnDestroy()
        {
            if (_lineTex != null) Destroy(_lineTex);
        }

        private void OnEnable()
        {
            if (_provider != null) _provider.OnStrikeDetected += HandleStrike;
        }

        private void OnDisable()
        {
            if (_provider != null) _provider.OnStrikeDetected -= HandleStrike;
        }

        private void HandleStrike(string hand, string kind, Vector2 pos, long tsMs)
        {
            _lastStrikeText = $"{hand} -> {kind} ({pos.x:F2}, {pos.y:F2})";
        }

        private bool IsToggleKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F1);
#endif
        }

        private bool IsToggleSkeleton2DKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F2);
#endif
        }

        private bool IsToggleVirtualSkeletonKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f3Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F3);
#endif
        }

        private bool IsCalibrateDepthKeyPressed()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.f4Key.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.F4);
#endif
        }

        private void Update()
        {
            if (IsToggleKeyPressed()) showHud = !showHud;
            if (IsToggleSkeleton2DKeyPressed()) showWebcamSkeleton2D = !showWebcamSkeleton2D;
            if (IsToggleVirtualSkeletonKeyPressed()) showVirtualHandSkeleton = !showVirtualHandSkeleton;
            if (IsCalibrateDepthKeyPressed() && visualizer != null)
            {
                bool ok = visualizer.CalibrateDepthAtReference(0.50f);
                _calibStatusText = ok
                    ? $"Calibrated Z=50cm (f={visualizer.CameraFocalNorm:F2})"
                    : "Hold hand in view to calibrate!";
                _calibStatusUntilTime = Time.unscaledTime + 3.5f;
            }

            float currentFps = 1f / Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
            _fpsSmoothed = Mathf.Lerp(_fpsSmoothed, currentFps, 0.1f);

            if (drawSceneSkeleton && _provider != null && visualizer != null)
            {
                DrawHandSkeleton(_provider.LeftHand, Color.cyan);
                DrawHandSkeleton(_provider.RightHand, Color.yellow);
            }
        }

        private void DrawHandSkeleton(HandFrameData hand, Color color)
        {
            if (!hand.isTracked || !hand.hasLandmarks || hand.landmarks == null) return;

            Vector3 palmAnchor = visualizer.MapNormalizedToWorld(hand.palmPos.x, hand.palmPos.y, 0f);
            Vector3 p9Local = visualizer.ToAspectCorrectedHandSpace(hand.landmarks[9]);

            for (int i = 0; i < BonePairs.GetLength(0); i++)
            {
                Vector3 a = visualizer.ToAspectCorrectedHandSpace(hand.landmarks[BonePairs[i, 0]]) - p9Local;
                Vector3 b = visualizer.ToAspectCorrectedHandSpace(hand.landmarks[BonePairs[i, 1]]) - p9Local;

                Debug.DrawLine(palmAnchor + a * worldSkeletonScale, palmAnchor + b * worldSkeletonScale, color);
            }
        }

        private void OnGUI()
        {
            if (_provider == null) return;

            if (showVirtualHandSkeleton && visualizer != null)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    if (_provider.LeftHand.isTracked)
                        DrawVirtualHandRigOverlay(visualizer.leftHandRig, cam, new Color(0.15f, 0.95f, 1f, 0.95f));
                    if (_provider.RightHand.isTracked)
                        DrawVirtualHandRigOverlay(visualizer.rightHandRig, cam, new Color(1f, 0.92f, 0.15f, 0.95f));
                }
            }

            if (showWebcamSkeleton2D)
            {
                DrawBottomRightSkeleton2D();
            }

            if (!showHud) return;

            Matrix4x4 oldMatrix = GUI.matrix;
            float scale = Mathf.Max(1f, (Screen.height / 1080f) * hudScale);
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float boxWidth = 530f;
            float boxX = (Screen.width / scale) - boxWidth - 16f;

            GUI.Box(new Rect(boxX, 16f, boxWidth, 148f), "PunchAR — Debug HUD (F1 HUD | F2 Cam | F3 3D | F4 Calib 50cm)");
            GUI.Label(new Rect(boxX + 12f, 42f, boxWidth - 24f, 22f), $"Unity FPS: {_fpsSmoothed:F1} | UDP Rate: {_provider.PacketsPerSecond:F1} pkt/s | Latency: {_provider.LastLatencyMs} ms");
            float leftZ = visualizer != null ? visualizer.LeftHandDepthMeters : 0f;
            float leftVz = visualizer != null ? visualizer.LeftHandApproachMps : 0f;
            float rightZ = visualizer != null ? visualizer.RightHandDepthMeters : 0f;
            float rightVz = visualizer != null ? visualizer.RightHandApproachMps : 0f;
            GUI.Label(new Rect(boxX + 12f, 66f, boxWidth - 24f, 22f), FormatHandLine("LEFT ", _provider.LeftHand, leftZ, leftVz));
            GUI.Label(new Rect(boxX + 12f, 90f, boxWidth - 24f, 22f), FormatHandLine("RIGHT", _provider.RightHand, rightZ, rightVz));
            string bottomLine = (Time.unscaledTime < _calibStatusUntilTime && !string.IsNullOrEmpty(_calibStatusText))
                ? $"Depth: {_calibStatusText}"
                : $"Last Strike: {_lastStrikeText}";
            GUI.Label(new Rect(boxX + 12f, 116f, boxWidth - 24f, 22f), bottomLine);

            GUI.matrix = oldMatrix;
        }

        private void DrawVirtualHandRigOverlay(HandRigConfig rig, Camera cam, Color color)
        {
            if (_lineTex == null || rig == null || rig.root == null || !rig.root.gameObject.activeInHierarchy) return;

            if (!TryWorldToGui(cam, rig.root.position, out Vector2 wristPt)) return;

            DrawRigFingerChain(cam, wristPt, rig.thumb, Hand3DVisualizer.ThumbTipRatio, color);
            DrawRigFingerChain(cam, wristPt, rig.index, Hand3DVisualizer.FingerTipRatios[0], color);
            DrawRigFingerChain(cam, wristPt, rig.middle, Hand3DVisualizer.FingerTipRatios[1], color);
            DrawRigFingerChain(cam, wristPt, rig.ring, Hand3DVisualizer.FingerTipRatios[2], color);
            DrawRigFingerChain(cam, wristPt, rig.pinky, Hand3DVisualizer.FingerTipRatios[3], color);

            // Đường nối ngang 4 khớp gốc ngón tay (MCP) trên bàn tay 3D
            ConnectTransformsGui(cam, rig.index, rig.middle, 0, color);
            ConnectTransformsGui(cam, rig.middle, rig.ring, 0, color);
            ConnectTransformsGui(cam, rig.ring, rig.pinky, 0, color);

            DrawJointDot(wristPt, 4.5f, Color.white);
        }

        private void DrawRigFingerChain(Camera cam, Vector2 wristPt, Transform[] chain, float tipRatio, Color color)
        {
            if (chain == null || chain.Length < 3 || chain[0] == null || chain[1] == null || chain[2] == null) return;

            if (!TryWorldToGui(cam, chain[0].position, out Vector2 p0)) return;
            if (!TryWorldToGui(cam, chain[1].position, out Vector2 p1)) return;
            if (!TryWorldToGui(cam, chain[2].position, out Vector2 p2)) return;

            float segLen = chain[2].localPosition.magnitude;
            if (segLen < 1e-5f) segLen = chain[1].localPosition.magnitude;
            Vector3 tipWorld = segLen > 1e-5f
                ? chain[2].TransformPoint(new Vector3(0f, segLen * tipRatio, 0f))
                : chain[2].position + (chain[2].position - chain[1].position) * tipRatio;
            bool hasTip = TryWorldToGui(cam, tipWorld, out Vector2 pTip);

            DrawGuiLine(wristPt, p0, color, 2.2f);
            DrawGuiLine(p0, p1, color, 2.2f);
            DrawGuiLine(p1, p2, color, 2.2f);
            if (hasTip) DrawGuiLine(p2, pTip, color, 2.2f);

            DrawJointDot(p0, 3.2f, Color.white);
            DrawJointDot(p1, 2.8f, Color.white);
            DrawJointDot(p2, 2.8f, Color.white);
            if (hasTip) DrawJointDot(pTip, 2.8f, color);
        }

        private void ConnectTransformsGui(Camera cam, Transform[] a, Transform[] b, int idx, Color color)
        {
            if (a == null || b == null || a.Length <= idx || b.Length <= idx || a[idx] == null || b[idx] == null) return;
            if (TryWorldToGui(cam, a[idx].position, out Vector2 pa) && TryWorldToGui(cam, b[idx].position, out Vector2 pb))
            {
                DrawGuiLine(pa, pb, color, 1.8f);
            }
        }

        private static bool TryWorldToGui(Camera cam, Vector3 worldPos, out Vector2 guiPos)
        {
            Vector3 sp = cam.WorldToScreenPoint(worldPos);
            if (sp.z <= 0.05f)
            {
                guiPos = Vector2.zero;
                return false;
            }
            guiPos = new Vector2(sp.x, Screen.height - sp.y);
            return true;
        }

        private void DrawJointDot(Vector2 pt, float r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(new Rect(pt.x - r, pt.y - r, r * 2f, r * 2f), _lineTex);
            GUI.color = old;
        }

        private void DrawBottomRightSkeleton2D()
        {
            if (_lineTex == null) return;

            // Khớp chính xác vị trí cửa sổ góc dưới phải mặc định của WebcamBackground (windowWidth=0.25, margin=16, 16:9)
            float margin = 16f;
            float w = Screen.width * 0.25f;
            float h = w * (9f / 16f);
            Rect rect = new Rect(Screen.width - margin - w, Screen.height - margin - h, w, h);

            if (!_hasWebcamBg)
            {
                GUI.Box(rect, "2D Hand Landmarks (F2)");
            }

            DrawHand2DInRect(_provider.LeftHand, rect, new Color(0.15f, 0.9f, 1f, 0.95f));
            DrawHand2DInRect(_provider.RightHand, rect, new Color(1f, 0.92f, 0.15f, 0.95f));
        }

        private void DrawHand2DInRect(HandFrameData hand, Rect rect, Color color)
        {
            if (!hand.isTracked || !hand.hasLandmarks || hand.landmarks == null || hand.landmarks.Length < 21) return;

            for (int i = 0; i < BonePairs.GetLength(0); i++)
            {
                Vector3 la = hand.landmarks[BonePairs[i, 0]];
                Vector3 lb = hand.landmarks[BonePairs[i, 1]];
                Vector2 pa = new Vector2(rect.x + la.x * rect.width, rect.y + (1f - la.y) * rect.height);
                Vector2 pb = new Vector2(rect.x + lb.x * rect.width, rect.y + (1f - lb.y) * rect.height);
                DrawGuiLine(pa, pb, color, 2.2f);
            }

            Color oldColor = GUI.color;
            GUI.color = Color.white;
            for (int i = 0; i < 21; i++)
            {
                Vector3 lm = hand.landmarks[i];
                float r = (i == 0 || i == 9) ? 4f : 2.5f;
                float px = rect.x + lm.x * rect.width;
                float py = rect.y + (1f - lm.y) * rect.height;
                GUI.DrawTexture(new Rect(px - r, py - r, r * 2f, r * 2f), _lineTex);
            }
            GUI.color = oldColor;
        }

        private void DrawGuiLine(Vector2 a, Vector2 b, Color color, float thickness)
        {
            Vector2 delta = b - a;
            float len = delta.magnitude;
            if (len < 0.5f) return;

            Matrix4x4 savedMatrix = GUI.matrix;
            Color savedColor = GUI.color;
            GUI.color = color;

            float angle = Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - thickness * 0.5f, len, thickness), _lineTex);

            GUI.matrix = savedMatrix;
            GUI.color = savedColor;
        }

        private string FormatHandLine(string label, HandFrameData h, float depthM, float approachMps)
        {
            if (!h.isTracked) return $"{label}: [LOST]";
            string depthTag = depthM > 0.01f
                ? $"Z:{depthM * 100f:F0}cm | Vz:{approachMps:+0.00;-0.00;0.00}m/s"
                : (h.hasLandmarks ? "3D-21LM" : "Fallback");
            return $"{label}: {h.shape} | Pos({h.palmPos.x:F2},{h.palmPos.y:F2}) | {depthTag}";
        }
    }
}