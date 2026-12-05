using System;
using UnityEngine;

namespace PunchAR.Hand3D
{
    [Serializable]
    public class HandRigConfig
    {
        [Tooltip("Đối tượng gốc (LeftHand_Root hoặc RightHand_Root)")]
        public Transform root;

        [Header("15 đốt xương (Đốt 01 -> 02 -> 03)")]
        public Transform[] thumb = new Transform[3];
        public Transform[] index = new Transform[3];
        public Transform[] middle = new Transform[3];
        public Transform[] ring = new Transform[3];
        public Transform[] pinky = new Transform[3];

        [Header("Trục gập cục bộ 4 ngón (Chỉ đặt Direction là 1 hoặc -1)")]
        public Vector3 fingerBendAxis = new Vector3(1f, 0f, 0f);
        public float fingerBendDirection = 1f;

        [Header("Trục gập ngón cái Đốt 01 CMC (Khép vào lòng bàn tay)")]
        public Vector3 thumbCmcBendAxis = new Vector3(0f, 0f, 1f);
        public float thumbCmcBendDirection = 1f;

        [Header("Trục gập ngón cái Đốt 02 MCP & 03 IP (Gập bản lề)")]
        public Vector3 thumbBendAxis = new Vector3(1f, 0f, 0f);
        public float thumbBendDirection = 1f;

        [Header("Hiệu chỉnh góc xoay cổ tay 3D (khi bật Enable Wrist Rotation)")]
        public Vector3 wristRotationOffset = Vector3.zero;

        [NonSerialized] public Quaternion[] thumbInitRot = new Quaternion[3];
        [NonSerialized] public Quaternion[] indexInitRot = new Quaternion[3];
        [NonSerialized] public Quaternion[] middleInitRot = new Quaternion[3];
        [NonSerialized] public Quaternion[] ringInitRot = new Quaternion[3];
        [NonSerialized] public Quaternion[] pinkyInitRot = new Quaternion[3];
        [NonSerialized] public Transform palmRing;
        [NonSerialized] public Transform palmPinky;
        [NonSerialized] public Quaternion palmRingInitRot = Quaternion.identity;
        [NonSerialized] public Quaternion palmPinkyInitRot = Quaternion.identity;
        [NonSerialized] public Quaternion rootInitRot = Quaternion.identity;
        [NonSerialized] public Vector3 localMiddleMcpOffset = Vector3.zero;
        [NonSerialized] public float[] restFingerSplayDeg = new float[4];
        [NonSerialized] public float restThumbLateralDeg = -42f;
        [NonSerialized] public float restThumbPalmarDeg = 0f;
        [NonSerialized] public bool isInitialized;

        public void CacheInitialRotations(string handLabel)
        {
            bool isLeft = string.Equals(handLabel, "Left", StringComparison.OrdinalIgnoreCase);
            if (root != null)
            {
                rootInitRot = root.rotation;

                // Tự động kiểm tra Scale biến dạng (tránh lỗi bẹp Y=0 hoặc Scale âm)
                foreach (Transform child in root)
                {
                    if (Mathf.Abs(child.localScale.y) < 0.001f || Mathf.Abs(child.localScale.x) < 0.001f || Mathf.Abs(child.localScale.z) < 0.001f)
                    {
                        Debug.LogError($"[Hand3DVisualizer] LỖI BIẾN DẠNG: Model con '{child.name}' của '{root.name}' ({handLabel}) có Scale bị triệt tiêu về 0 ({child.localScale})! Cần đặt lại Scale (5, 5, 5) trong Unity Inspector.");
                    }
                    else if (child.localScale.z < 0 || child.localScale.x < 0)
                    {
                        Debug.LogWarning($"[Hand3DVisualizer] CẢNH BÁO: Model con '{child.name}' của '{root.name}' ({handLabel}) có Scale âm ({child.localScale})! Điều này sẽ làm đảo lộn chiều gập ngón tay và pháp tuyến 3D.");
                    }
                }

                // Tự động vô hiệu hoá Animator thừa trên model FBX để không khóa cứng khớp xương
                Animator[] animators = root.GetComponentsInChildren<Animator>(true);
                foreach (Animator anim in animators)
                {
                    if (anim.enabled)
                    {
                        anim.enabled = false;
                        Debug.LogWarning($"[Hand3DVisualizer] Đã tự động tắt Animator thừa trên '{anim.gameObject.name}' ({handLabel}) để mở khóa khớp ngón tay.");
                    }
                }
            }

            int missing = 0;
            missing += CacheChain(thumb, thumbInitRot);
            missing += CacheChain(index, indexInitRot);
            missing += CacheChain(middle, middleInitRot);
            missing += CacheChain(ring, ringInitRot);
            missing += CacheChain(pinky, pinkyInitRot);

            if (missing > 0)
            {
                Debug.LogWarning($"[Hand3DVisualizer] Tay {handLabel} đang thiếu {missing}/15 đốt xương! Hãy bấm chuột phải lên script -> 'Auto-Map Blender Bones (.L / .R)'.");
            }

            // Lưu vị trí tương đối của gốc ngón giữa (Landmark 9) so với cổ tay (Root) để căn khớp tâm bàn tay.
            localMiddleMcpOffset = (root != null && middle != null && middle.Length > 0 && middle[0] != null)
                ? root.InverseTransformPoint(middle[0].position)
                : Vector3.zero;

            // Tự động đo góc xoè nghỉ thực tế của 4 ngón và ngón cái trong không gian Root (không phụ thuộc số cố định)
            restFingerSplayDeg[0] = ComputeRestFingerSplay(index, isLeft ? 6f : -6f);
            restFingerSplayDeg[1] = ComputeRestFingerSplay(middle, isLeft ? -1f : 1f);
            restFingerSplayDeg[2] = ComputeRestFingerSplay(ring, isLeft ? -6f : 6f);
            restFingerSplayDeg[3] = ComputeRestFingerSplay(pinky, isLeft ? -16f : 16f);
            ComputeRestThumbAngles(isLeft);
            CacheMetacarpalBones(isLeft);

            isInitialized = true;
        }

        private void CacheMetacarpalBones(bool isLeft)
        {
            palmRing = null;
            palmPinky = null;
            palmRingInitRot = Quaternion.identity;
            palmPinkyInitRot = Quaternion.identity;
            if (root == null) return;

            string sfx = isLeft ? ".L" : ".R";
            Transform[] all = root.GetComponentsInChildren<Transform>(true);
            foreach (Transform t in all)
            {
                if (string.Equals(t.name, "palm.03" + sfx, StringComparison.OrdinalIgnoreCase))
                {
                    palmRing = t;
                    palmRingInitRot = t.localRotation;
                }
                else if (string.Equals(t.name, "palm.04" + sfx, StringComparison.OrdinalIgnoreCase))
                {
                    palmPinky = t;
                    palmPinkyInitRot = t.localRotation;
                }
            }
        }

        private float ComputeRestFingerSplay(Transform[] chain, float fallbackDeg)
        {
            if (root == null || chain == null || chain.Length < 2 || chain[0] == null || chain[1] == null)
                return fallbackDeg;
            Vector3 d = root.InverseTransformPoint(chain[1].position) - root.InverseTransformPoint(chain[0].position);
            if (d.sqrMagnitude < 1e-8f) return fallbackDeg;
            return Mathf.Atan2(d.x, Mathf.Max(d.z, 1e-4f)) * Mathf.Rad2Deg;
        }

        private void ComputeRestThumbAngles(bool isLeft)
        {
            if (root == null || thumb == null || thumb.Length < 2 || thumb[0] == null || thumb[1] == null)
            {
                restThumbLateralDeg = -42f;
                restThumbPalmarDeg = 0f;
                return;
            }
            Vector3 d = root.InverseTransformPoint(thumb[1].position) - root.InverseTransformPoint(thumb[0].position);
            if (d.sqrMagnitude < 1e-8f) return;
            float closeComp = (isLeft ? -1f : 1f) * d.x;
            float palmarComp = -d.y; // Trong không gian Root: -Y là hướng lòng bàn tay (+palmNormal)
            float inPalm = Mathf.Sqrt(d.z * d.z + closeComp * closeComp);
            restThumbLateralDeg = Mathf.Atan2(closeComp, Mathf.Max(d.z, 1e-4f)) * Mathf.Rad2Deg;
            restThumbPalmarDeg = Mathf.Atan2(palmarComp, Mathf.Max(inPalm, 1e-4f)) * Mathf.Rad2Deg;
        }

        private int CacheChain(Transform[] bones, Quaternion[] cache)
        {
            int missingCount = 0;
            if (bones == null) return 3;
            for (int i = 0; i < 3; i++)
            {
                if (i < bones.Length && bones[i] != null)
                {
                    // Lưu đúng Rest Pose thật sự của FBX Bind Pose (CẤM gán Quaternion.identity)
                    cache[i] = bones[i].localRotation;
                }
                else
                {
                    cache[i] = Quaternion.identity;
                    missingCount++;
                }
            }
            return missingCount;
        }
    }

    public class Hand3DVisualizer : MonoBehaviour
    {
        [Header("1. Nguồn cấp dữ liệu (Kéo UdpHandProvider vào đây)")]
        [SerializeField] private MonoBehaviour providerSource;
        private IHandInputProvider _provider;

        [Header("2. Ánh xạ Không gian 3D & Giới hạn Khung nhìn (Movement Bounds)")]
        [Tooltip("Bật để chiếu thẳng theo khung hình Main Camera; Tắt để dùng PlayWidth / PlayHeight cố định")]
        [SerializeField] private bool useCameraViewportMapping = false;
        [Tooltip("Khoảng lề an toàn ở rìa khung hình camera (tránh bàn tay bay ra mép màn hình)")]
        [SerializeField] private Vector2 viewportMargin = new Vector2(0.08f, 0.08f);
        [Tooltip("Khoảng cách Z tối thiểu tới Camera để tránh đâm xuyên mặt kính")]
        [SerializeField] private float minCameraDepth = 0.5f;
        [SerializeField] private float playWidth = 4.0f;
        [SerializeField] private float playHeight = 2.5f;
        [SerializeField] private float centerY = 1.0f;
        [SerializeField] private float hitPlaneZ = 2.0f;
        [SerializeField] private float positionSmoothSpeed = 35f;
        [SerializeField] private float rotationSmoothSpeed = 20f;
        [SerializeField] private float jointSmoothSpeed = 26f;
        [SerializeField] private bool hideHandsWhenLost = true;

        [Header("3. Xoay cổ tay 3D & Độ nhạy gập ngón")]
        [SerializeField] private bool enableWristRotation = true;
        [Tooltip("Tỷ lệ khung hình webcam gửi UDP (mặc định 1280x720 = 16/9) để khử méo trục Y khi xoay nghiêng")]
        [SerializeField] private float webcamAspect = 16f / 9f;
        [Tooltip("Căn khớp gốc ngón giữa (Landmark 9) đúng tâm palmPos, trong khi giữ trục xoay tại cổ tay")]
        [SerializeField] private bool alignPalmCenterToTarget = true;
        [Tooltip("Hệ số khuếch đại góc gập ngón tay (khuyên dùng 1.25)")]
        [SerializeField] private float fingerBendGain = 1.25f;
        [SerializeField] private float mcpRestOffsetDeg = 4f;
        [SerializeField] private float thumbCmcRestOffsetDeg = 10f;
        [Tooltip("Biên độ gập tối đa từng đốt 4 ngón: X=MCP (01), Y=PIP (02), Z=DIP (03)")]
        [SerializeField] private Vector3 fingerMaxBendDeg = new Vector3(85f, 100f, 70f);
        [Tooltip("Biên độ gập tối đa ngón cái: X=CMC (01), Y=MCP (02), Z=IP (03)")]
        [SerializeField] private Vector3 thumbMaxBendDeg = new Vector3(45f, 50f, 55f);
        [Range(0f, 1f)]
        [Tooltip("Tỷ lệ gập khi nhận diện Closed_Fist mà không có 21 landmarks")]
        [SerializeField] private float fallbackFistRatio = 0.9f;

        [Header("4. Độ Sâu Đơn Mục Thực Tế (SVD-PnP + Kalman, Không Cần Depth Cam) & Lao Đấm")]
        [Tooltip("Bật để tay 3D tiến/lùi liên tục theo đúng khoảng cách cánh tay thật tới webcam (cm/m)")]
        [SerializeField] private bool enableContinuousMonocularDepth = true;
        [Tooltip("Chiều dài giải phẫu thực từ cổ tay (0) tới hàng khớp gốc (mét, chuẩn ~0.085m = 8.5cm)")]
        [SerializeField] private float palmRealLengthMeters = 0.085f;
        [Tooltip("Tiêu cự chuẩn hóa theo chiều cao ảnh webcam 16:9 (mặc định 1.47 ~ HFOV 62°, bấm F4 để hiệu chuẩn nhanh ở 50cm)")]
        [SerializeField] private float cameraFocalNorm = 1.47f;
        [Tooltip("Khoảng cách trung hòa từ tay tới webcam tương ứng với mặt phẳng HitPlaneZ (mét, mặc định 0.52m = 52cm)")]
        [SerializeField] private float neutralCameraDepthM = 0.52f;
        [Tooltip("Hệ số quy đổi độ vươn tay thật (mét) sang chiều sâu Z trong thế giới 3D Unity")]
        [SerializeField] private float depthToWorldZGain = 2.15f;
        [Tooltip("Giới hạn độ lệch Z tối đa quanh HitPlaneZ (X = thu tay về ngực, Y = đấm vươn xa)")]
        [SerializeField] private Vector2 worldDepthOffsetClamp = new Vector2(-0.45f, 0.85f);
        [SerializeField] private float punchLungeZ = 0.30f;
        [SerializeField] private float lungeReturnSpeed = 14f;

        [Header("5. Test nhanh trục gập khớp (Tắt đi khi chạy Webcam thật)")]
        [SerializeField] private bool enableManualCurlTest = false;
        [Range(0f, 1f)]
        [SerializeField] private float debugTestCurl = 0f;

        [Header("6. Cấu hình Rig Tay Trái & Tay Phải")]
        public HandRigConfig leftHandRig = new HandRigConfig();
        public HandRigConfig rightHandRig = new HandRigConfig();

        private sealed class HandMotionTracker
        {
            public bool wasTracked;
            public bool hasLandmarkHistory;
            public float palmAspect = 1.25f;
            public float smoothedZScale = 1.28f;
            public long lastPacketTsMs = -1;
            public float packetUnityTime;

            // Bộ lọc 1-Euro trên gói tin 22-30Hz đầu vào (khử nhiễu gốc mà không trễ khi vung nhanh)
            public Vector2 filteredPalmPos = new Vector2(0.5f, 0.5f);
            public Vector2 palmVelDeriv = Vector2.zero;
            public readonly Vector3[] filteredLandmarks = new Vector3[21];
            public readonly Vector3[] landmarkVelDeriv = new Vector3[21];

            // Bám độ sâu thực tế Z_cam (m) & vận tốc V_z (m/s) bằng SVD-PnP + Kalman 1D
            public MonocularDepthSample latestDepthSample;
            public DepthKalmanFilter1D depthKalman;
            public float filteredRefPalmLen;
            public float scaleVelDeriv;
            public float neutralPalmLen;
            public float continuousZOffset;
            public float contZVel;
            public float fistFactor;

            // Trạng thái vận tốc liên tục C1 cho lò xo giảm chấn tới hạn SmoothDamp ở 148 FPS
            public Vector3 worldPosVel;
            public Vector4 wristRotDeriv;
            public readonly Vector4[] boneRotDeriv = new Vector4[17];
            public readonly float[] contactWeights = new float[4];
            public readonly float[] contactWeightVel = new float[4];

            public void ResetTransientVelocities()
            {
                hasLandmarkHistory = false;
                depthKalman.Reset();
                palmVelDeriv = Vector2.zero;
                scaleVelDeriv = 0f;
                continuousZOffset = 0f;
                contZVel = 0f;
                worldPosVel = Vector3.zero;
                wristRotDeriv = Vector4.zero;
                for (int i = 0; i < 21; i++) landmarkVelDeriv[i] = Vector3.zero;
                for (int i = 0; i < 17; i++) boneRotDeriv[i] = Vector4.zero;
                for (int k = 0; k < 4; k++)
                {
                    contactWeights[k] = 0f;
                    contactWeightVel[k] = 0f;
                }
            }
        }

        private struct FingerAngles
        {
            public float mcp;
            public float pip;
            public float dip;
            public float splay;
            public float curl01;
        }

        private struct ThumbAngles
        {
            public float cmcSweep;
            public float cmcOpp;
            public float mcp;
            public float ip;
        }

        // Tỷ lệ tâm đệm thịt đầu ngón so với chiều dài đốt 02 trên cả RightHand.fbx & LeftHand.fbx
        public static readonly float ThumbTipRatio = 0.72f;
        public static readonly float[] FingerTipRatios = { 1.08f, 0.83f, 0.80f, 0.74f };
        private static readonly float[] FingerProximalRatios = { 0.44f, 0.48f, 0.44f, 0.33f };
        private static readonly float[] FingerFullLenRatios = { 0.88f, 0.96f, 0.90f, 0.68f };
        private static readonly int[] FingerMcpIds = { 5, 9, 13, 17 };
        private static readonly int[] FingerPipIds = { 6, 10, 14, 18 };
        private static readonly int[] FingerDipIds = { 7, 11, 15, 19 };
        private static readonly int[] FingerTipIds = { 8, 12, 16, 20 };

        private float _leftLungeOffset;
        private float _rightLungeOffset;
        private float _leftLungeVel;
        private float _rightLungeVel;
        private readonly HandMotionTracker _leftTracker = new HandMotionTracker();
        private readonly HandMotionTracker _rightTracker = new HandMotionTracker();
        private readonly Vector3[] _scaledLandmarksBuffer = new Vector3[21];
        private readonly Quaternion[] _prevBoneRots = new Quaternion[17];
        private readonly FingerAngles[] _fingerAnglesBuffer = new FingerAngles[4];
        private readonly float[] _rawContactWeights = new float[4];
        private bool _warnedManualCurlBlockingLive;

        public Vector3 LeftHandWorldPos => leftHandRig.root != null ? leftHandRig.root.position : Vector3.zero;
        public Vector3 RightHandWorldPos => rightHandRig.root != null ? rightHandRig.root.position : Vector3.zero;
        public float LeftHandDepthMeters => _leftTracker.depthKalman.isInitialized ? _leftTracker.depthKalman.depthMeters : 0f;
        public float RightHandDepthMeters => _rightTracker.depthKalman.isInitialized ? _rightTracker.depthKalman.depthMeters : 0f;
        public float LeftHandApproachMps => _leftTracker.depthKalman.isInitialized ? _leftTracker.depthKalman.approachMps : 0f;
        public float RightHandApproachMps => _rightTracker.depthKalman.isInitialized ? _rightTracker.depthKalman.approachMps : 0f;
        public float CameraFocalNorm => cameraFocalNorm;

        /// <summary>
        /// Hiệu chuẩn nhanh tiêu cự webcam ở cự ly chuẩn (mặc định 0.50m = 50cm) khi bấm F4.
        /// </summary>
        public bool CalibrateDepthAtReference(float referenceMeters = 0.50f)
        {
            float refM = Mathf.Clamp(referenceMeters, 0.25f, 1.00f);
            float sumSigma = 0f;
            int count = 0;
            if (_leftTracker.wasTracked && _leftTracker.latestDepthSample.isValid)
            {
                sumSigma += _leftTracker.latestDepthSample.sigmaMaxPerMeter;
                count++;
            }
            if (_rightTracker.wasTracked && _rightTracker.latestDepthSample.isValid)
            {
                sumSigma += _rightTracker.latestDepthSample.sigmaMaxPerMeter;
                count++;
            }
            if (count == 0) return false;

            float avgSigma = sumSigma / count;
            cameraFocalNorm = Mathf.Clamp(avgSigma * refM, 0.70f, 2.60f);
            neutralCameraDepthM = refM;
            if (_leftTracker.wasTracked)
            {
                _leftTracker.depthKalman.Reset();
                _leftTracker.depthKalman.UpdatePacket(refM, 0f);
            }
            if (_rightTracker.wasTracked)
            {
                _rightTracker.depthKalman.Reset();
                _rightTracker.depthKalman.UpdatePacket(refM, 0f);
            }
            Debug.Log($"[Hand3DVisualizer] Đã hiệu chuẩn độ sâu đơn mục ở {refM * 100f:F0}cm -> cameraFocalNorm = {cameraFocalNorm:F3}");
            return true;
        }

        private void Awake()
        {
            _provider = providerSource as IHandInputProvider ?? GetComponent<IHandInputProvider>();
            if (_provider == null && Application.isPlaying)
            {
                Debug.LogError("[Hand3DVisualizer] Chưa gắn UdpHandProvider!");
            }

            // Tự động kiểm tra và dọn dẹp model con trùng lặp (LeftHand_FromRight)
            CleanupDuplicateChildModels();

            // Self-healing: Tự động chạy AutoMapBlenderBones nếu phát hiện slot xương bị null
            if (HasAnyMissingBone(leftHandRig) || HasAnyMissingBone(rightHandRig))
            {
                AutoMapBlenderBones();
            }

            // Luôn áp trục gập chuẩn đã kiểm chứng từ ma trận FBX (tránh bị ghi đè bởi giá trị cũ lưu trong YAML scene/prefab)
            ApplyVerifiedBendAxes();

            // Đồng bộ góc xoay mô hình con để ngón tay hướng +Z (Root) và mu bàn tay hướng +Y (Root)
            AlignChildModelRotation(leftHandRig.root, "LeftHand", LeftModelEuler);
            AlignChildModelRotation(rightHandRig.root, "RightHand", RightModelEuler);

            leftHandRig.CacheInitialRotations("Left");
            rightHandRig.CacheInitialRotations("Right");
        }

        private static bool HasAnyMissingBone(HandRigConfig rig)
        {
            if (rig == null) return true;
            return IsChainIncomplete(rig.thumb) || IsChainIncomplete(rig.index) ||
                   IsChainIncomplete(rig.middle) || IsChainIncomplete(rig.ring) ||
                   IsChainIncomplete(rig.pinky);
        }

        private static bool IsChainIncomplete(Transform[] chain)
        {
            if (chain == null || chain.Length < 3) return true;
            return chain[0] == null || chain[1] == null || chain[2] == null;
        }

        private void OnEnable()
        {
            if (_provider != null) _provider.OnStrikeDetected += OnStrike;
        }

        private void OnDisable()
        {
            if (_provider != null) _provider.OnStrikeDetected -= OnStrike;
        }

        private void OnStrike(string hand, string kind, Vector2 normPos, long tsMs)
        {
            if (kind == "PUNCH_STRAIGHT" || kind == "OPEN_PALM")
            {
                if (hand == "Left") _leftLungeOffset = punchLungeZ;
                else if (hand == "Right") _rightLungeOffset = punchLungeZ;
            }
        }

        private void Update()
        {
            if (enableManualCurlTest)
            {
                if (Application.isPlaying && !_warnedManualCurlBlockingLive && _provider != null &&
                    (_provider.LeftHand.isTracked || _provider.RightHand.isTracked))
                {
                    _warnedManualCurlBlockingLive = true;
                    Debug.LogWarning("[Hand3DVisualizer] Đang bật 'Enable Manual Curl Test = true' nên tay 3D khóa ở chế độ test thủ công và bỏ qua dữ liệu UDP! Hãy bỏ tích 'Enable Manual Curl Test' trên Inspector để tay ảo di chuyển theo webcam.");
                }
                ApplyTestCurl(leftHandRig, debugTestCurl);
                ApplyTestCurl(rightHandRig, debugTestCurl);
                return;
            }
            _warnedManualCurlBlockingLive = false;

            if (!Application.isPlaying || _provider == null) return;

            float returnSmoothTime = 1f / Mathf.Max(lungeReturnSpeed, 1f);
            _leftLungeOffset = Mathf.SmoothDamp(_leftLungeOffset, 0f, ref _leftLungeVel, returnSmoothTime);
            _rightLungeOffset = Mathf.SmoothDamp(_rightLungeOffset, 0f, ref _rightLungeVel, returnSmoothTime);

            UpdateHandVisual(_provider.LeftHand, leftHandRig, isLeft: true, _leftLungeOffset, _leftTracker);
            UpdateHandVisual(_provider.RightHand, rightHandRig, isLeft: false, _rightLungeOffset, _rightTracker);
        }

        private void ApplyTestCurl(HandRigConfig rig, float ratio)
        {
            if (rig == null || rig.root == null) return;
            if (!rig.root.gameObject.activeSelf) rig.root.gameObject.SetActive(true);
            if (!rig.isInitialized) rig.CacheInitialRotations("Test");

            float r = Mathf.Clamp01(ratio);

            // Ngón cái 3 đốt: CMC (01), MCP (02), IP (03)
            if (rig.thumb != null && rig.thumb.Length >= 3 && rig.thumbInitRot != null && rig.thumbInitRot.Length >= 3)
            {
                RotateBoneRelative(rig.thumb[0], rig.thumbInitRot[0], thumbMaxBendDeg.x * r, rig.thumbCmcBendAxis, rig.thumbCmcBendDirection, false);
                RotateBoneRelative(rig.thumb[1], rig.thumbInitRot[1], thumbMaxBendDeg.y * r, rig.thumbBendAxis, rig.thumbBendDirection, false);
                RotateBoneRelative(rig.thumb[2], rig.thumbInitRot[2], thumbMaxBendDeg.z * r, rig.thumbBendAxis, rig.thumbBendDirection, false);
            }

            // 4 ngón còn lại
            ApplyFingerCurlRatio(rig.index, rig.indexInitRot, r, rig.fingerBendAxis, rig.fingerBendDirection);
            ApplyFingerCurlRatio(rig.middle, rig.middleInitRot, r, rig.fingerBendAxis, rig.fingerBendDirection);
            ApplyFingerCurlRatio(rig.ring, rig.ringInitRot, r, rig.fingerBendAxis, rig.fingerBendDirection);
            ApplyFingerCurlRatio(rig.pinky, rig.pinkyInitRot, r, rig.fingerBendAxis, rig.fingerBendDirection);
        }

        private void ApplyFingerCurlRatio(Transform[] bones, Quaternion[] initRots, float r, Vector3 axis, float dir)
        {
            if (bones == null || initRots == null) return;
            if (bones.Length > 0 && bones[0] != null) RotateBoneRelative(bones[0], initRots[0], fingerMaxBendDeg.x * r, axis, dir, false);
            if (bones.Length > 1 && bones[1] != null) RotateBoneRelative(bones[1], initRots[1], fingerMaxBendDeg.y * r, axis, dir, false);
            if (bones.Length > 2 && bones[2] != null) RotateBoneRelative(bones[2], initRots[2], fingerMaxBendDeg.z * r, axis, dir, false);
        }

        private void UpdateHandVisual(
            HandFrameData data, HandRigConfig rig, bool isLeft, float zOffset,
            HandMotionTracker tracker)
        {
            if (rig == null || rig.root == null) return;

            if (!data.isTracked)
            {
                tracker.wasTracked = false;
                tracker.ResetTransientVelocities();
                if (hideHandsWhenLost && rig.root.gameObject.activeSelf)
                {
                    rig.root.gameObject.SetActive(false);
                }
                return;
            }

            bool snapImmediate = !tracker.wasTracked || !rig.root.gameObject.activeSelf;
            tracker.wasTracked = true;

            if (!rig.root.gameObject.activeSelf) rig.root.gameObject.SetActive(true);
            if (!rig.isInitialized) rig.CacheInitialRotations(isLeft ? "Left" : "Right");

            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            bool hasRawLandmarks = data.hasLandmarks && data.landmarks != null && data.landmarks.Length == 21;

            // Giai đoạn 1: Lọc 1-Euro trực tiếp trên luồng gói tin UDP (khử rung gốc mà không tạo răng cưa 22Hz)
            FilterIncomingPacketOneEuro(data, hasRawLandmarks, tracker, snapImmediate);

            Vector3 handForward = Vector3.forward;
            Vector3 handAcross = Vector3.right;
            Vector3 palmNormal = Vector3.down;
            float refPalmLen = 0.08f;
            bool hasBasis = hasRawLandmarks && tracker.hasLandmarkHistory && PrepareScaledLandmarksAndBasis(
                tracker.filteredLandmarks, isLeft, tracker, snapImmediate,
                out handForward, out handAcross, out palmNormal, out refPalmLen);

            // Giai đoạn 2: Nội suy đơn điệu giữa các gói tin + lò xo giảm chấn tới hạn SmoothDamp ở 148 FPS
            ComputeSmoothMotionParams(
                hasBasis, refPalmLen, tracker, snapImmediate, dt,
                out Vector2 predictedPalmPos, out float posSmoothTime, out float rotSmoothTime, out float jointSmoothTime);

            // 1. Xoay cổ tay bằng lò xo SmoothDampQuaternion liên tục vận tốc góc C1
            if (hasBasis && enableWristRotation)
            {
                ApplyWristOrientation(handForward, palmNormal, rig, ref tracker.wristRotDeriv, rotSmoothTime, dt, snapImmediate);
            }
            else if (!enableWristRotation)
            {
                rig.root.rotation = snapImmediate
                    ? rig.rootInitRot
                    : SmoothDampQuaternion(rig.root.rotation, rig.rootInitRot, ref tracker.wristRotDeriv, rotSmoothTime, dt);
            }

            // 2. Di chuyển bàn tay 3D mượt tuyệt đối bằng Vector3.SmoothDamp (không bao giờ giật lùi giữa 2 gói tin)
            float totalZOffset = zOffset + tracker.continuousZOffset;
            Vector3 palmAnchor = MapNormalizedToWorld(predictedPalmPos.x, predictedPalmPos.y, totalZOffset);
            Vector3 targetPos = alignPalmCenterToTarget
                ? palmAnchor - rig.root.TransformVector(rig.localMiddleMcpOffset)
                : palmAnchor;
            if (snapImmediate)
            {
                rig.root.position = targetPos;
                tracker.worldPosVel = Vector3.zero;
            }
            else
            {
                rig.root.position = Vector3.SmoothDamp(rig.root.position, targetPos, ref tracker.worldPosVel, posSmoothTime, Mathf.Infinity, dt);
            }

            // 3. Gập/xoè 15 đốt ngón + hòa trộn mượt IK tiếp xúc 4 ngón + SmoothDampQuaternion trên từng khớp
            if (hasBasis)
            {
                SnapshotBoneRotations(rig);
                bool isClassifierFist = string.Equals(data.shape, "Closed_Fist", StringComparison.OrdinalIgnoreCase);

                DetectThumbFingerContactWeights(_scaledLandmarksBuffer, isClassifierFist, refPalmLen, _rawContactWeights);

                float maxSmoothedContact = 0f;
                float sumSmoothedContact = 0f;
                for (int k = 0; k < 4; k++)
                {
                    if (snapImmediate)
                    {
                        tracker.contactWeights[k] = _rawContactWeights[k];
                        tracker.contactWeightVel[k] = 0f;
                    }
                    else
                    {
                        tracker.contactWeights[k] = Mathf.SmoothDamp(
                            tracker.contactWeights[k], _rawContactWeights[k],
                            ref tracker.contactWeightVel[k], 0.045f, Mathf.Infinity, dt);
                    }
                    float wk = Mathf.Clamp01(tracker.contactWeights[k]);
                    tracker.contactWeights[k] = wk;
                    if (wk > maxSmoothedContact) maxSmoothedContact = wk;
                    if (wk > 0.005f) sumSmoothedContact += wk;
                }

                float curlSum = 0f;
                for (int k = 0; k < 4; k++)
                {
                    bool isPinchingThisFinger = (tracker.contactWeights[k] > 0.22f);
                    _fingerAnglesBuffer[k] = ComputeFingerAngles(
                        _scaledLandmarksBuffer, 0,
                        FingerMcpIds[k], FingerPipIds[k], FingerDipIds[k], FingerTipIds[k],
                        handForward, handAcross, palmNormal, refPalmLen,
                        FingerProximalRatios[k], FingerFullLenRatios[k],
                        rig.restFingerSplayDeg[k], isClassifierFist, isPinchingThisFinger);
                    curlSum += _fingerAnglesBuffer[k].curl01;
                }

                float rawFistFactor = (curlSum * 0.25f) * (1f - maxSmoothedContact * 0.85f);
                if (isClassifierFist && maxSmoothedContact < 0.2f) rawFistFactor = Mathf.Max(rawFistFactor, 0.85f);
                tracker.fistFactor = snapImmediate
                    ? rawFistFactor
                    : Mathf.Lerp(tracker.fistFactor, rawFistFactor, 1f - Mathf.Exp(-24f * dt));

                ThumbAngles thumbAng = ComputeThumbAngles(
                    _scaledLandmarksBuffer, rig, isLeft,
                    handForward, handAcross, palmNormal, refPalmLen,
                    tracker.fistFactor, maxSmoothedContact);

                if (rig.palmRing != null && IsValidQuaternion(rig.palmRingInitRot))
                    rig.palmRing.localRotation = rig.palmRingInitRot;
                if (rig.palmPinky != null && IsValidQuaternion(rig.palmPinkyInitRot))
                    rig.palmPinky.localRotation = rig.palmPinkyInitRot;

                WriteThumbPoseImmediate(rig, isLeft, thumbAng);
                for (int k = 0; k < 4; k++)
                {
                    WriteFingerPoseImmediate(GetFingerChain(rig, k), GetFingerInitRot(rig, k), _fingerAnglesBuffer[k], rig.fingerBendAxis, rig.fingerBendDirection);
                }

                // Hòa trộn đa ngón liên tục (không bao giờ giật nhảy khi trượt ngón cái từ trỏ -> giữa -> áp út -> út)
                if (sumSmoothedContact > 0.005f && rig.thumb != null && rig.thumb.Length >= 3 &&
                    rig.thumb[0] != null && rig.thumb[1] != null && rig.thumb[2] != null)
                {
                    Quaternion baseThumb0 = rig.thumb[0].localRotation;
                    Quaternion baseThumb1 = rig.thumb[1].localRotation;
                    Quaternion baseThumb2 = rig.thumb[2].localRotation;
                    Quaternion blendThumb0 = baseThumb0;
                    Quaternion blendThumb1 = baseThumb1;
                    Quaternion blendThumb2 = baseThumb2;
                    float accumW = 0f;

                    for (int k = 0; k < 4; k++)
                    {
                        float wk = tracker.contactWeights[k];
                        if (wk <= 0.005f) continue;

                        rig.thumb[0].localRotation = baseThumb0;
                        rig.thumb[1].localRotation = baseThumb1;
                        rig.thumb[2].localRotation = baseThumb2;

                        SolveThumbFingerContactIK(
                            rig, isLeft, k, wk,
                            thumbAng, _fingerAnglesBuffer[k],
                            GetFingerChain(rig, k), GetFingerInitRot(rig, k),
                            out Quaternion ikT0, out Quaternion ikT1, out Quaternion ikT2);

                        accumW += wk;
                        float relT = wk / accumW;
                        blendThumb0 = Quaternion.Slerp(blendThumb0, ikT0, relT);
                        blendThumb1 = Quaternion.Slerp(blendThumb1, ikT1, relT);
                        blendThumb2 = Quaternion.Slerp(blendThumb2, ikT2, relT);
                    }

                    float totalThumbBlend = Mathf.Clamp01(maxSmoothedContact);
                    rig.thumb[0].localRotation = Quaternion.Slerp(baseThumb0, blendThumb0, totalThumbBlend);
                    rig.thumb[1].localRotation = Quaternion.Slerp(baseThumb1, blendThumb1, totalThumbBlend);
                    rig.thumb[2].localRotation = Quaternion.Slerp(baseThumb2, blendThumb2, totalThumbBlend);
                }

                if (!snapImmediate && Application.isPlaying)
                {
                    SmoothBoneRotationsDamped(rig, tracker.boneRotDeriv, jointSmoothTime, dt);
                }
            }
            else if (!hasRawLandmarks)
            {
                float r = data.shape == "Closed_Fist" ? fallbackFistRatio : 0f;
                tracker.fistFactor = r;
                ApplyTestCurl(rig, r);
            }
        }

        private static Transform[] GetFingerChain(HandRigConfig rig, int k)
        {
            switch (k)
            {
                case 0: return rig.index;
                case 1: return rig.middle;
                case 2: return rig.ring;
                default: return rig.pinky;
            }
        }

        private static Quaternion[] GetFingerInitRot(HandRigConfig rig, int k)
        {
            switch (k)
            {
                case 0: return rig.indexInitRot;
                case 1: return rig.middleInitRot;
                case 2: return rig.ringInitRot;
                default: return rig.pinkyInitRot;
            }
        }

        private static float OneEuroAlpha(float cutoffHz, float dt)
        {
            float tau = 1f / (2f * Mathf.PI * Mathf.Max(cutoffHz, 0.05f));
            return 1f / (1f + tau / Mathf.Max(dt, 1e-4f));
        }

        private void FilterIncomingPacketOneEuro(
            HandFrameData data, bool hasRawLandmarks, HandMotionTracker tracker, bool snapImmediate)
        {
            if (snapImmediate || tracker.lastPacketTsMs <= 0)
            {
                tracker.lastPacketTsMs = data.sourceTimestampMs;
                tracker.packetUnityTime = Time.unscaledTime;
                tracker.filteredPalmPos = data.palmPos;
                tracker.palmVelDeriv = Vector2.zero;
                if (hasRawLandmarks)
                {
                    for (int i = 0; i < 21; i++)
                    {
                    tracker.filteredLandmarks[i] = data.landmarks[i];
                        tracker.landmarkVelDeriv[i] = Vector3.zero;
                    }
                    tracker.hasLandmarkHistory = true;
                    tracker.latestDepthSample = MonocularDepthEstimator.EstimateRigidPalmDepth(
                        data.landmarks, webcamAspect, palmRealLengthMeters, cameraFocalNorm, tracker.palmAspect);
                    if (tracker.latestDepthSample.isValid)
                    {
                        tracker.depthKalman.Reset();
                        tracker.depthKalman.UpdatePacket(tracker.latestDepthSample.rawDepthMeters, 0f);
                    }
                }
                return;
            }

            if (data.sourceTimestampMs == tracker.lastPacketTsMs) return;

            float dtPkt = Mathf.Clamp((data.sourceTimestampMs - tracker.lastPacketTsMs) * 0.001f, 0.012f, 0.20f);
            tracker.lastPacketTsMs = data.sourceTimestampMs;
            tracker.packetUnityTime = Time.unscaledTime;

            // 1. Lọc 1-Euro trên tâm bàn tay palmPos
            float dAlpha = OneEuroAlpha(3.0f, dtPkt);
            Vector2 rawVel = (data.palmPos - tracker.filteredPalmPos) / dtPkt;
            tracker.palmVelDeriv = Vector2.Lerp(tracker.palmVelDeriv, rawVel, dAlpha);
            float palmCutoff = 1.65f + 18f * tracker.palmVelDeriv.magnitude;
            tracker.filteredPalmPos = Vector2.Lerp(tracker.filteredPalmPos, data.palmPos, OneEuroAlpha(palmCutoff, dtPkt));

            // 2. Ước lượng độ sâu vật lý Z_cam (m) & vận tốc dọc trục V_z (m/s) bằng SVD-PnP + Kalman 1D
            if (hasRawLandmarks)
            {
                tracker.latestDepthSample = MonocularDepthEstimator.EstimateRigidPalmDepth(
                    data.landmarks, webcamAspect, palmRealLengthMeters, cameraFocalNorm, tracker.palmAspect);
                if (tracker.latestDepthSample.isValid)
                {
                    tracker.depthKalman.UpdatePacket(tracker.latestDepthSample.rawDepthMeters, dtPkt);
                }
            }

            // 2. Lọc 1-Euro trên toàn bộ 21 landmarks (lọc trục Z chặt hơn trục X, Y để triệt rung lắc cổ tay)
            if (hasRawLandmarks)
            {
                if (!tracker.hasLandmarkHistory)
                {
                    for (int i = 0; i < 21; i++)
                    {
                        tracker.filteredLandmarks[i] = data.landmarks[i];
                        tracker.landmarkVelDeriv[i] = Vector3.zero;
                    }
                    tracker.hasLandmarkHistory = true;
                }
                else
                {
                    float dAlphaXY = OneEuroAlpha(2.4f, dtPkt);
                    float dAlphaZ = OneEuroAlpha(1.2f, dtPkt);
                    for (int i = 0; i < 21; i++)
                    {
                        Vector3 raw = data.landmarks[i];
                        Vector3 prev = tracker.filteredLandmarks[i];
                        Vector3 rawDv = (raw - prev) / dtPkt;

                        Vector3 dv = tracker.landmarkVelDeriv[i];
                        dv.x = Mathf.Lerp(dv.x, rawDv.x, dAlphaXY);
                        dv.y = Mathf.Lerp(dv.y, rawDv.y, dAlphaXY);
                        dv.z = Mathf.Lerp(dv.z, rawDv.z, dAlphaZ);
                        tracker.landmarkVelDeriv[i] = dv;

                        float xySpeed = Mathf.Sqrt(dv.x * dv.x + dv.y * dv.y);
                        float cutoffXY = 1.55f + 16f * xySpeed;
                        float cutoffZ = 0.65f + 5.5f * Mathf.Abs(dv.z);

                        float aXY = OneEuroAlpha(cutoffXY, dtPkt);
                        float aZ = OneEuroAlpha(cutoffZ, dtPkt);

                        tracker.filteredLandmarks[i] = new Vector3(
                            Mathf.Lerp(prev.x, raw.x, aXY),
                            Mathf.Lerp(prev.y, raw.y, aXY),
                            Mathf.Lerp(prev.z, raw.z, aZ));
                    }
                }
            }
        }

        private void ComputeSmoothMotionParams(
            bool hasBasis, float refPalmLen, HandMotionTracker tracker, bool snapImmediate, float dt,
            out Vector2 predictedPalmPos, out float posSmoothTime, out float rotSmoothTime, out float jointSmoothTime)
        {
            if (snapImmediate)
            {
                tracker.filteredRefPalmLen = refPalmLen;
                tracker.scaleVelDeriv = 0f;
                if (hasBasis && refPalmLen > 0.025f) tracker.neutralPalmLen = refPalmLen;
                tracker.continuousZOffset = 0f;
                tracker.contZVel = 0f;
                predictedPalmPos = tracker.filteredPalmPos;
                posSmoothTime = 0.025f;
                rotSmoothTime = 0.025f;
                jointSmoothTime = 0.025f;
                return;
            }

            float planarSpeed = tracker.palmVelDeriv.magnitude;
            if (hasBasis && refPalmLen > 0.025f)
            {
                if (tracker.filteredRefPalmLen < 0.02f) tracker.filteredRefPalmLen = refPalmLen;
                float prevLen = tracker.filteredRefPalmLen;
                tracker.filteredRefPalmLen = Mathf.Lerp(tracker.filteredRefPalmLen, refPalmLen, 1f - Mathf.Exp(-18f * dt));
                float instScaleVel = (tracker.filteredRefPalmLen - prevLen) / dt;
                tracker.scaleVelDeriv = Mathf.Lerp(tracker.scaleVelDeriv, instScaleVel, 1f - Mathf.Exp(-14f * dt));

                if (tracker.neutralPalmLen < 0.025f)
                {
                    tracker.neutralPalmLen = tracker.filteredRefPalmLen;
                }
                else if (planarSpeed < 0.35f && Mathf.Abs(tracker.scaleVelDeriv) < 0.18f * tracker.filteredRefPalmLen)
                {
                    tracker.neutralPalmLen = Mathf.Lerp(tracker.neutralPalmLen, tracker.filteredRefPalmLen, dt * 0.9f);
                }
            }

            float baseScale = Mathf.Max(tracker.neutralPalmLen, 0.04f);
            float relScaleVel = tracker.scaleVelDeriv / baseScale;
            float approachMps = tracker.depthKalman.isInitialized ? tracker.depthKalman.approachMps : 0f;

            // Ánh xạ độ sâu đơn mục thực tế Z_cam (m) sang chiều sâu Z trong thế giới 3D Unity
            float targetContZ = 0f;
            if (hasBasis && enableContinuousMonocularDepth && tracker.depthKalman.isInitialized)
            {
                float rawReachM = neutralCameraDepthM - tracker.depthKalman.depthMeters;
                // Vùng đệm mềm 8mm quanh điểm đứng yên để giữ tay 3D phẳng tuyệt đối khi không rướn tay
                float deadzoneM = 0.008f;
                float cleanReachM = Mathf.Abs(rawReachM) <= deadzoneM
                    ? 0f
                    : Mathf.Sign(rawReachM) * (Mathf.Abs(rawReachM) - deadzoneM);
                float punchVelLead = tracker.fistFactor > 0.42f
                    ? Mathf.Max(0f, approachMps - 0.30f) * 0.085f * tracker.fistFactor
                    : 0f;
                targetContZ = Mathf.Clamp(
                    cleanReachM * depthToWorldZGain + punchVelLead,
                    worldDepthOffsetClamp.x,
                    worldDepthOffsetClamp.y);
            }
            else if (hasBasis && tracker.fistFactor > 0.42f)
            {
                float relGrowth = (tracker.filteredRefPalmLen - baseScale) / baseScale;
                float excessGrowth = Mathf.Max(0f, relGrowth - 0.065f);
                float excessVel = Mathf.Max(0f, relScaleVel - 0.32f);
                float fistWeight = Mathf.Clamp01((tracker.fistFactor - 0.42f) / 0.35f);
                targetContZ = Mathf.Clamp((excessGrowth * 1.65f + excessVel * 0.11f) * fistWeight, 0f, 0.65f);
            }
            float zSmoothTime = Mathf.Abs(approachMps) > 0.45f ? 0.028f : 0.052f;
            tracker.continuousZOffset = Mathf.SmoothDamp(
                tracker.continuousZOffset, targetContZ, ref tracker.contZVel, zSmoothTime, Mathf.Infinity, dt);

            // Hằng số thời gian SmoothDamp thích ứng: êm ái (48-56ms) khi chạm ngón, phản xạ nhanh (20-26ms) khi vung đấm
            float depthUrgency = Mathf.Abs(approachMps) / 1.25f;
            float speedUrgency = Mathf.Clamp01(Mathf.Max(Mathf.Max(planarSpeed / 1.15f, Mathf.Abs(relScaleVel) / 1.5f), depthUrgency));
            float fistBoost = tracker.fistFactor * 0.55f;
            float urgency = Mathf.Clamp01(Mathf.Max(speedUrgency, fistBoost));

            float basePosSmooth = 1f / Mathf.Max(positionSmoothSpeed, 18f);
            float baseRotSmooth = 1f / Mathf.Max(rotationSmoothSpeed, 16f);
            float baseJointSmooth = 1f / Mathf.Max(jointSmoothSpeed, 20f);

            posSmoothTime = Mathf.Lerp(Mathf.Clamp(basePosSmooth, 0.044f, 0.056f), 0.023f, urgency);
            rotSmoothTime = Mathf.Lerp(Mathf.Clamp(baseRotSmooth, 0.048f, 0.060f), 0.026f, urgency);
            jointSmoothTime = Mathf.Lerp(Mathf.Clamp(baseJointSmooth, 0.042f, 0.052f), 0.020f, urgency);

            // Ngoại suy tiến đơn điệu + bù trễ lò xo (triệt tiêu hoàn toàn răng cưa giật lùi và giảm trễ vung tay)
            float elapsedSincePkt = Mathf.Clamp(Time.unscaledTime - tracker.packetUnityTime, 0f, 0.046f);
            float extrapFactor = Mathf.Clamp01((planarSpeed - 0.18f) / 0.70f);
            float leadTime = (elapsedSincePkt * 0.85f + posSmoothTime * 0.50f) * extrapFactor;
            Vector2 extrapDelta = Vector2.ClampMagnitude(tracker.palmVelDeriv * leadTime, 0.052f);
            predictedPalmPos = new Vector2(
                Mathf.Clamp01(tracker.filteredPalmPos.x + extrapDelta.x),
                Mathf.Clamp01(tracker.filteredPalmPos.y + extrapDelta.y));
        }

        private bool PrepareScaledLandmarksAndBasis(
            Vector3[] filteredLm, bool isLeft, HandMotionTracker tracker, bool snapImmediate,
            out Vector3 handForward, out Vector3 handAcross, out Vector3 palmNormal, out float refPalmLen)
        {
            Vector3 p0Base = ToAspectCorrectedHandSpace(filteredLm[0]);
            Vector3 p5Base = ToAspectCorrectedHandSpace(filteredLm[5]);
            Vector3 p9Base = ToAspectCorrectedHandSpace(filteredLm[9]);
            Vector3 p13Base = ToAspectCorrectedHandSpace(filteredLm[13]);
            Vector3 p17Base = ToAspectCorrectedHandSpace(filteredLm[17]);

            Vector3 knuckleCenterBase = (p5Base + p9Base + p13Base) * (1f / 3f);
            Vector3 rawFwdBase = knuckleCenterBase - p0Base;
            Vector3 rawAcrBase = isLeft ? (p5Base - p17Base) : (p17Base - p5Base);

            float fwdXY = new Vector2(rawFwdBase.x, rawFwdBase.y).magnitude;
            float acrXY = new Vector2(rawAcrBase.x, rawAcrBase.y).magnitude;
            if (rawFwdBase.sqrMagnitude < 1e-6f || rawAcrBase.sqrMagnitude < 1e-6f)
            {
                handForward = Vector3.forward;
                handAcross = Vector3.right;
                palmNormal = Vector3.down;
                refPalmLen = 0.08f;
                return false;
            }

            if (fwdXY > 0.03f && acrXY > 0.025f &&
                Mathf.Abs(rawFwdBase.z) < 0.20f * fwdXY &&
                Mathf.Abs(rawAcrBase.z) < 0.20f * acrXY)
            {
                float observedRatio = Mathf.Clamp(fwdXY / acrXY, 1.10f, 1.45f);
                tracker.palmAspect = Mathf.Lerp(tracker.palmAspect, observedRatio, 0.05f);
            }

            float baseZScale = 1.28f;
            MonocularDepthSample filtDepthSample = MonocularDepthEstimator.EstimateRigidPalmDepth(
                filteredLm, webcamAspect, palmRealLengthMeters, cameraFocalNorm, tracker.palmAspect);
            float fwd3D = new Vector3(rawFwdBase.x, rawFwdBase.y, rawFwdBase.z * baseZScale).magnitude;
            float acr3D = new Vector3(rawAcrBase.x, rawAcrBase.y, rawAcrBase.z * baseZScale).magnitude;
            refPalmLen = filtDepthSample.isValid
                ? Mathf.Max(filtDepthSample.invariantPalmScale, 0.02f)
                : Mathf.Max(Mathf.Max(fwd3D, acr3D * tracker.palmAspect), 0.02f);

            float expFwd = refPalmLen;
            float expAcr = refPalmLen / tracker.palmAspect;

            float targetZScale = baseZScale;
            if (fwdXY < 0.86f * expFwd && Mathf.Abs(rawFwdBase.z) > 0.06f * expFwd)
            {
                float pythFwdZ = Mathf.Sqrt(Mathf.Max(0f, expFwd * expFwd - fwdXY * fwdXY));
                float shorten = Mathf.Clamp01((0.86f * expFwd - fwdXY) / (0.42f * expFwd));
                float denom = Mathf.Max(Mathf.Abs(rawFwdBase.z), 0.08f * expFwd);
                float neededScale = Mathf.Clamp(pythFwdZ / denom, baseZScale, 2.20f);
                targetZScale = Mathf.Max(targetZScale, Mathf.Lerp(baseZScale, neededScale, shorten));
            }
            if (acrXY < 0.80f * expAcr && Mathf.Abs(rawAcrBase.z) > 0.07f * expAcr)
            {
                float pythAcrZ = Mathf.Sqrt(Mathf.Max(0f, expAcr * expAcr - acrXY * acrXY));
                float shorten = Mathf.Clamp01((0.80f * expAcr - acrXY) / (0.42f * expAcr));
                float denom = Mathf.Max(Mathf.Abs(rawAcrBase.z), 0.09f * expAcr);
                float neededScale = Mathf.Clamp(pythAcrZ / denom, baseZScale, 2.20f);
                targetZScale = Mathf.Max(targetZScale, Mathf.Lerp(baseZScale, neededScale, shorten));
            }

            // Làm mượt hệ số bù độ sâu Z theo thời gian để cổ tay không rung lắc
            tracker.smoothedZScale = snapImmediate
                ? targetZScale
                : Mathf.Lerp(tracker.smoothedZScale, targetZScale, 1f - Mathf.Exp(-8f * Mathf.Max(Time.deltaTime, 0.001f)));
            float zScale = tracker.smoothedZScale;

            float a = webcamAspect > 0.01f ? webcamAspect : 1f;
            for (int i = 0; i < 21; i++)
            {
                Vector3 p = filteredLm[i];
                _scaledLandmarksBuffer[i] = new Vector3(p.x * a, p.y, -p.z * a * zScale);
            }

            Vector3 p0 = _scaledLandmarksBuffer[0];
            Vector3 p5 = _scaledLandmarksBuffer[5];
            Vector3 p9 = _scaledLandmarksBuffer[9];
            Vector3 p13 = _scaledLandmarksBuffer[13];
            Vector3 p17 = _scaledLandmarksBuffer[17];

            Vector3 knuckleCenter = (p5 + p9 + p13) * (1f / 3f);
            Vector3 rawForward = knuckleCenter - p0;
            Vector3 rawAcross = isLeft ? (p5 - p17) : (p17 - p5);

            handForward = rawForward.normalized;
            Vector3 rawNormal = Vector3.Cross(rawAcross.normalized, handForward);
            if (rawNormal.sqrMagnitude < 1e-6f)
            {
                handAcross = Vector3.right;
                palmNormal = Vector3.down;
                return false;
            }

            palmNormal = rawNormal.normalized;
            handAcross = Vector3.Cross(handForward, palmNormal).normalized;
            if (!filtDepthSample.isValid)
            {
                refPalmLen = Mathf.Max(Mathf.Max(Vector3.Distance(p0, knuckleCenter), Vector3.Distance(p5, p17) * tracker.palmAspect), 0.02f);
            }
            return true;
        }

        private void ApplyWristOrientation(
            Vector3 handForward, Vector3 palmNormal, HandRigConfig rig,
            ref Vector4 rotDeriv, float rotSmoothTime, float dt, bool snapImmediate)
        {
            Quaternion targetWorldRot = Quaternion.LookRotation(handForward, -palmNormal)
                                        * Quaternion.Euler(rig.wristRotationOffset);

            if (snapImmediate)
            {
                rig.root.rotation = targetWorldRot;
                rotDeriv = Vector4.zero;
                return;
            }

            rig.root.rotation = SmoothDampQuaternion(rig.root.rotation, targetWorldRot, ref rotDeriv, rotSmoothTime, dt);
        }

        public static Vector3 ToUnityHandSpace(Vector3 p, float aspect = 16f / 9f)
        {
            float a = aspect > 0.01f ? aspect : 1f;
            // MediaPipe lm.x và lm.z dùng cùng thang với bề rộng ảnh, còn lm.y theo bề cao ảnh.
            // Nhân x và -z theo aspect để phục hồi tỷ lệ 1:1:1 khi xoay nghiêng bàn tay và đo góc gập.
            return new Vector3(p.x * a, p.y, -p.z * a);
        }

        public Vector3 ToAspectCorrectedHandSpace(Vector3 p) => ToUnityHandSpace(p, webcamAspect);

        public Vector3 MapNormalizedToWorld(float xUdp, float yUdp, float zOffset = 0f)
        {
            if (useCameraViewportMapping && Camera.main != null)
            {
                float clampedX = Mathf.Clamp(xUdp, viewportMargin.x, 1f - viewportMargin.x);
                float clampedY = Mathf.Clamp(yUdp, viewportMargin.y, 1f - viewportMargin.y);
                float depth = Mathf.Max(minCameraDepth, hitPlaneZ + zOffset);
                return Camera.main.ViewportToWorldPoint(new Vector3(clampedX, clampedY, depth));
            }

            float clampedNormX = Mathf.Clamp01(xUdp);
            float clampedNormY = Mathf.Clamp01(yUdp);
            float worldX = (clampedNormX - 0.5f) * playWidth;
            float worldY = (clampedNormY - 0.5f) * playHeight + centerY;
            return new Vector3(worldX, worldY, hitPlaneZ + zOffset);
        }

        private void DetectThumbFingerContactWeights(
            Vector3[] pts, bool isClassifierFist, float refPalmLen, float[] outWeights)
        {
            for (int k = 0; k < 4; k++) outWeights[k] = 0f;
            if (isClassifierFist || refPalmLen < 1e-4f) return;

            Vector3 p0 = pts[0];
            Vector3 p4 = pts[4];

            bool allFourTucked = true;
            float maxOtherExtension = 0f;
            for (int k = 0; k < 4; k++)
            {
                float chordRatio = Vector3.Distance(pts[FingerTipIds[k]], pts[FingerMcpIds[k]]) / (FingerFullLenRatios[k] * refPalmLen);
                if (chordRatio > 0.48f) allFourTucked = false;
                if (chordRatio > maxOtherExtension) maxOtherExtension = chordRatio;
            }

            int bestFingerIdx = -1;
            float bestAnisoRatio = 999f;
            for (int k = 0; k < 4; k++)
            {
                Vector3 pTip = pts[FingerTipIds[k]];
                float tipToWristRatio = Vector3.Distance(pTip, p0) / refPalmLen;
                if (tipToWristRatio < 0.56f) continue;
                if (allFourTucked && maxOtherExtension < 0.45f && tipToWristRatio < 0.70f) continue;

                Vector3 d = p4 - pTip;
                float absDzRatio = Mathf.Abs(d.z) / refPalmLen;
                if (absDzRatio > 0.40f) continue;

                float anisoDist = Mathf.Sqrt(d.x * d.x + d.y * d.y + 0.30f * d.z * d.z) / refPalmLen;
                if (anisoDist < bestAnisoRatio)
                {
                    bestAnisoRatio = anisoDist;
                    bestFingerIdx = k;
                }
            }

            if (bestFingerIdx >= 0 && bestAnisoRatio < 0.31f)
            {
                float t = Mathf.Clamp01((0.31f - bestAnisoRatio) / 0.145f);
                outWeights[bestFingerIdx] = t * t * (3f - 2f * t);
            }
        }

        private ThumbAngles ComputeThumbAngles(
            Vector3[] pts, HandRigConfig rig, bool isLeft,
            Vector3 handForward, Vector3 handAcross, Vector3 palmNormal, float refPalmLen,
            float handFistFactor, float contactWeight)
        {
            Vector3 p1 = pts[1];
            Vector3 p2 = pts[2];
            Vector3 p3 = pts[3];
            Vector3 p4 = pts[4];
            Vector3 p5 = pts[5];

            Vector3 closeDir = isLeft ? -handAcross : handAcross;
            Vector3 inwardDir = (closeDir * 0.78f + palmNormal * 0.62f).normalized;

            Vector3 s1 = p2 - p1;
            Vector3 s2 = p3 - p2;
            Vector3 s3 = p4 - p3;

            float gain = Mathf.Max(fingerBendGain, 1.18f);

            // 1. Khớp gốc CMC (thumb.01) 2 bậc tự do: khép ngang (+X local) & đối chiếu lòng bàn tay (±Z local)
            float f1 = Vector3.Dot(s1, handForward);
            float c1 = Vector3.Dot(s1, closeDir);
            float n1 = Vector3.Dot(s1, palmNormal);
            float inPalm1 = Mathf.Sqrt(f1 * f1 + c1 * c1);
            float s1Len = Mathf.Max(s1.magnitude, 1e-5f);

            float palmPlaneReliability = Mathf.Clamp01((inPalm1 / s1Len - 0.15f) / 0.35f);
            float rawLatDeg = Mathf.Atan2(c1, Mathf.Max(f1, -0.5f * s1Len)) * Mathf.Rad2Deg;
            float effectiveLatDeg = Mathf.Lerp(-14f, rawLatDeg, palmPlaneReliability);
            float maxCmcSweep = Mathf.Max(thumbMaxBendDeg.x, 72f);
            float cmcFineTune = Mathf.Clamp(thumbCmcRestOffsetDeg - 10f, -6f, 6f);
            float cmcSweepDeg = Mathf.Clamp((effectiveLatDeg - (rig.restThumbLateralDeg + cmcFineTune)) * 0.95f, -8f, maxCmcSweep);

            float rawOppDeg = Mathf.Atan2(n1, Mathf.Max(inPalm1, 1e-5f)) * Mathf.Rad2Deg;
            float cmcOppDeg = Mathf.Clamp((rawOppDeg - rig.restThumbPalmarDeg) * 0.95f, -8f, 66f);

            // 2. Góc bản lề 3D cho đốt MCP (thumb.02) và IP (thumb.03)
            float ang2 = Vector3.Angle(s1, s2);
            if (ang2 < 45f && s1.sqrMagnitude > 1e-8f && s2.sqrMagnitude > 1e-8f &&
                Vector3.Dot(s2.normalized - s1.normalized, inwardDir) < -0.10f)
            {
                ang2 = 0f;
            }
            float ang3 = Vector3.Angle(s2, s3);
            if (ang3 < 45f && s2.sqrMagnitude > 1e-8f && s3.sqrMagnitude > 1e-8f &&
                Vector3.Dot(s3.normalized - s2.normalized, inwardDir) < -0.10f)
            {
                ang3 = 0f;
            }

            float maxMcp = Mathf.Max(thumbMaxBendDeg.y, 66f);
            float maxIp = Mathf.Max(thumbMaxBendDeg.z, 78f);
            float a2 = Mathf.Clamp(Mathf.Max(0f, ang2 - 4f) * gain, 0f, maxMcp);
            float a3 = Mathf.Clamp(Mathf.Max(0f, ang3 - 3f) * gain, 0f, maxIp);

            // 3. Ôm gọn ngón cái chuẩn thế nắm đấm quyền anh khi không ở chế độ chạm đầu ngón
            if (contactWeight < 0.25f)
            {
                float crossIndexRatio = Vector3.Dot(p4 - p5, closeDir) / Mathf.Max(refPalmLen, 1e-4f);
                float crossTuck = crossIndexRatio > 0.06f ? Mathf.Clamp01((crossIndexRatio - 0.06f) / 0.40f) : 0f;
                // Chỉ khóa ngón cái vào nắm đấm khi chính ngón cái cũng không giơ thẳng (tránh khóa nhầm thế Thumb_Up 👍)
                float thumbChordRatio = Vector3.Distance(p4, p1) / Mathf.Max(0.68f * refPalmLen, 1e-4f);
                float fistGuard = handFistFactor > 0.58f && thumbChordRatio < 0.82f
                    ? Mathf.Clamp01((handFistFactor - 0.58f) / 0.30f) * Mathf.Clamp01((0.88f - thumbChordRatio) / 0.28f)
                    : 0f;
                float tuck = Mathf.Max(crossTuck, fistGuard * 0.85f) * (1f - contactWeight * 4f);
                if (tuck > 0f)
                {
                    cmcSweepDeg = Mathf.Max(cmcSweepDeg, 38f * tuck);
                    cmcOppDeg = Mathf.Max(cmcOppDeg, 26f * tuck);
                    a2 = Mathf.Max(a2, 46f * tuck);
                    a3 = Mathf.Max(a3, 56f * tuck);
                }
            }

            return new ThumbAngles
            {
                cmcSweep = cmcSweepDeg,
                cmcOpp = cmcOppDeg,
                mcp = a2,
                ip = a3
            };
        }

        private FingerAngles ComputeFingerAngles(
            Vector3[] pts, int wrist, int p1, int p2, int p3, int p4,
            Vector3 handForward, Vector3 handAcross, Vector3 palmNormal,
            float refPalmLen, float proximalLenRatio, float fullLenRatio,
            float restSplayDeg, bool isClassifierFist, bool isPinchingThisFinger)
        {
            Vector3 v0 = pts[wrist];
            Vector3 v1 = pts[p1];
            Vector3 v2 = pts[p2];
            Vector3 v3 = pts[p3];
            Vector3 v4 = pts[p4];

            Vector3 meta = v1 - v0;
            Vector3 s1 = v2 - v1;
            Vector3 s2 = v3 - v2;
            Vector3 s3 = v4 - v3;

            float gain = Mathf.Max(fingerBendGain, 1.18f);

            // Bù foreshortening cục bộ riêng cho đốt gốc s1 khi đầu ngón thu gần cổ tay (bất biến với xoè ngang)
            float frontWeight = Mathf.Clamp01((Mathf.Abs(palmNormal.z) - 0.30f) / 0.45f);
            float tipDist = Vector3.Distance(v4, v0);
            float mcpDist = Vector3.Distance(v1, v0);
            float foldWeight = Mathf.Clamp01((mcpDist + 0.55f * refPalmLen - tipDist) / (0.35f * refPalmLen));
            float expectedL1 = proximalLenRatio * refPalmLen;

            Vector3 s1Work = s1;
            if (frontWeight * foldWeight > 0f && s1.magnitude < expectedL1)
            {
                float missingZ1 = Mathf.Sqrt(Mathf.Max(0f, expectedL1 * expectedL1 - s1.sqrMagnitude));
                s1Work = s1 + palmNormal * (missingZ1 * frontWeight * foldWeight);
            }

            Vector3 radialFwd = Vector3.ProjectOnPlane(meta, palmNormal);
            radialFwd = radialFwd.sqrMagnitude > 1e-6f ? radialFwd.normalized : handForward;
            Vector3 radialAcross = Vector3.Cross(radialFwd, palmNormal).normalized;

            // 1. Khớp gốc MCP
            Vector3 b0Proj = Vector3.ProjectOnPlane(meta, radialAcross);
            Vector3 b1Proj = Vector3.ProjectOnPlane(s1Work, radialAcross);
            float ang1 = Vector3.Angle(b0Proj, b1Proj);
            if (ang1 < 65f && b1Proj.sqrMagnitude > 1e-8f && Vector3.Dot(b1Proj.normalized, palmNormal) < -0.15f)
            {
                ang1 = 0f;
            }
            float mcpDeadzone = Mathf.Clamp(mcpRestOffsetDeg, 3f, 7f);
            float a1 = Mathf.Clamp(Mathf.Max(0f, ang1 - mcpDeadzone) * gain, 0f, fingerMaxBendDeg.x);

            // 2. Khớp giữa PIP
            float ang2 = Vector3.Angle(s1Work, s2);
            if (ang2 < 50f && s1Work.sqrMagnitude > 1e-8f && s2.sqrMagnitude > 1e-8f &&
                Vector3.Dot(Vector3.Cross(s1Work.normalized, s2.normalized), radialAcross) < -0.12f)
            {
                ang2 = 0f;
            }
            float a2 = Mathf.Clamp(Mathf.Max(0f, ang2 - 4f) * gain, 0f, fingerMaxBendDeg.y);

            // 3. Khớp ngọn DIP
            Vector3 s3Work = s3;
            float expectedL3 = 0.22f * refPalmLen;
            if (ang2 > 55f && tipDist < Vector3.Distance(v2, v0) && s3.magnitude < expectedL3)
            {
                float missingZ3 = Mathf.Sqrt(Mathf.Max(0f, expectedL3 * expectedL3 - s3.sqrMagnitude));
                s3Work = s3 - palmNormal * (missingZ3 * frontWeight);
            }

            float ang3 = Vector3.Angle(s2, s3Work);
            if (ang3 < 50f && s2.sqrMagnitude > 1e-8f && s3Work.sqrMagnitude > 1e-8f &&
                Vector3.Dot(Vector3.Cross(s2.normalized, s3Work.normalized), radialAcross) < -0.12f)
            {
                ang3 = 0f;
            }
            float a3 = Mathf.Clamp(Mathf.Max(0f, ang3 - 3f) * gain, 0f, fingerMaxBendDeg.z);

            // 4. Bù độ cuộn nắm đấm bất biến mọi góc xoay cổ tay (đấm dọc, đấm ngang, móc chéo) dựa trên dây cung 3D |v4 - v1|
            // Lưu ý: |v4 - v1| hoàn toàn KHÔNG co lại khi xoè ngang ngón út hay khi chỉ gập MCP 90° (thế móng vuốt)!
            if (!isPinchingThisFinger && refPalmLen > 1e-4f)
            {
                float fullFingerLen = Mathf.Max(fullLenRatio * refPalmLen, 1e-4f);
                float chordRatio = Vector3.Distance(v4, v1) / fullFingerLen;
                bool foldedBack = Vector3.Dot(v4 - v2, s1) < 0.08f * s1.sqrMagnitude ||
                                  tipDist < Vector3.Distance(v2, v0) * 1.05f ||
                                  isClassifierFist;
                if (foldedBack && chordRatio < 0.56f)
                {
                    float fistCurl = Mathf.Clamp01((0.56f - chordRatio) / 0.26f);
                    if (isClassifierFist) fistCurl = Mathf.Max(fistCurl, 0.88f);
                    a1 = Mathf.Max(a1, fingerMaxBendDeg.x * fistCurl);
                    a2 = Mathf.Max(a2, fingerMaxBendDeg.y * fistCurl);
                    a3 = Mathf.Max(a3, fingerMaxBendDeg.z * fistCurl);
                }
            }

            // 5. Góc xoè ngang tự nhiên trên MCP
            float fwdComp = Vector3.Dot(s1, handForward);
            float acrComp = Vector3.Dot(s1, handAcross);
            float s1Mag = Mathf.Max(s1.magnitude, 1e-5f);
            float splayWeight = Mathf.Clamp01((fwdComp / s1Mag - 0.15f) / 0.45f) * Mathf.Clamp01(1f - a1 / 65f);
            float curSplayDeg = Mathf.Atan2(acrComp, Mathf.Max(fwdComp, 1e-4f)) * Mathf.Rad2Deg;
            float deltaSplayDeg = Mathf.Clamp((curSplayDeg - restSplayDeg) * 0.9f, -20f, 24f) * splayWeight;

            float totalMax = Mathf.Max(fingerMaxBendDeg.x + fingerMaxBendDeg.y + fingerMaxBendDeg.z, 1f);
            float curl01 = Mathf.Clamp01((a1 + a2 + a3) / totalMax);

            return new FingerAngles
            {
                mcp = a1,
                pip = a2,
                dip = a3,
                splay = deltaSplayDeg,
                curl01 = curl01
            };
        }

        private void SolveThumbFingerContactIK(
            HandRigConfig rig, bool isLeft, int fingerIdx, float contactWeight,
            ThumbAngles initThumb, FingerAngles initFinger,
            Transform[] fBones, Quaternion[] fInits,
            out Quaternion outIkThumb0, out Quaternion outIkThumb1, out Quaternion outIkThumb2)
        {
            outIkThumb0 = rig.thumb != null && rig.thumb.Length > 0 && rig.thumb[0] != null ? rig.thumb[0].localRotation : Quaternion.identity;
            outIkThumb1 = rig.thumb != null && rig.thumb.Length > 1 && rig.thumb[1] != null ? rig.thumb[1].localRotation : Quaternion.identity;
            outIkThumb2 = rig.thumb != null && rig.thumb.Length > 2 && rig.thumb[2] != null ? rig.thumb[2].localRotation : Quaternion.identity;

            if (rig.root == null || rig.thumb == null || rig.thumb.Length < 3 ||
                fBones == null || fBones.Length < 3 ||
                rig.thumb[0] == null || rig.thumb[1] == null || rig.thumb[2] == null ||
                fBones[0] == null || fBones[1] == null || fBones[2] == null)
            {
                return;
            }

            // Lưu góc FK thuần của ngón mục tiêu để nội suy mượt theo contactWeight riêng của ngón đó
            Quaternion fkFinger0 = fBones[0].localRotation;
            Quaternion fkFinger1 = fBones[1].localRotation;
            Quaternion fkFinger2 = fBones[2].localRotation;
            Quaternion fkPalmRing = rig.palmRing != null ? rig.palmRing.localRotation : Quaternion.identity;
            Quaternion fkPalmPinky = rig.palmPinky != null ? rig.palmPinky.localRotation : Quaternion.identity;

            float oppZSign = isLeft ? -1f : 1f;
            float fDir = Mathf.Sign(rig.fingerBendDirection == 0f ? 1f : rig.fingerBendDirection);

            // Khum nhẹ xương bàn tay thứ 4/5 (palm.03 / palm.04) giống giải phẫu thật khi ngón cái vươn sang chạm áp út / ngón út
            if (fingerIdx == 3 && rig.palmPinky != null && IsValidQuaternion(rig.palmPinkyInitRot))
            {
                Vector3 cupAxis = new Vector3(1f, 0f, 0.9f * oppZSign).normalized;
                rig.palmPinky.localRotation = rig.palmPinkyInitRot * Quaternion.AngleAxis(18f, cupAxis);
            }
            else if (fingerIdx == 2 && rig.palmRing != null && IsValidQuaternion(rig.palmRingInitRot))
            {
                Vector3 cupAxis = new Vector3(1f, 0f, 0.9f * oppZSign).normalized;
                rig.palmRing.localRotation = rig.palmRingInitRot * Quaternion.AngleAxis(10f, cupAxis);
            }

            // Khởi hành trực tiếp từ tư thế FK tự nhiên của bàn tay (không ép nhảy góc đột ngột)
            ThumbAngles tAng = initThumb;
            FingerAngles fAng = initFinger;

            float inwardSplaySign = isLeft ? 1f : -1f;
            float targetInwardSplay = inwardSplaySign * (fingerIdx == 3 ? 12f : (fingerIdx == 2 ? 8f : (fingerIdx == 1 ? 4f : 0f)));
            fAng.splay = Mathf.Lerp(fAng.splay, targetInwardSplay, 0.55f);
            fAng.mcp = Mathf.Clamp(fAng.mcp, 5f, 86f);
            fAng.pip = Mathf.Clamp(fAng.pip, 5f, 102f);
            fAng.dip = Mathf.Clamp(fAng.dip, 2f, 75f);

            WriteThumbPoseImmediate(rig, isLeft, tAng);
            WriteFingerPoseImmediate(fBones, fInits, fAng, rig.fingerBendAxis, fDir);

            // Chiều dài chuẩn hóa trong không gian Root (tự động thích ứng mọi Scale = 1, 3, 5...)
            float rigPalmLen = Mathf.Max(rig.localMiddleMcpOffset.magnitude, 0.05f);
            float minPalmarClearanceY = -0.44f * rigPalmLen;
            float padRadius = 0.030f * rigPalmLen;
            float fTipRatio = FingerTipRatios[fingerIdx];
            Vector3 thumbHingeAxis = rig.thumbBendAxis.normalized;
            Vector3 fingerHingeAxis = rig.fingerBendAxis.normalized;

            for (int iter = 0; iter < 12; iter++)
            {
                Vector3 tTip = GetChainTipInRoot(rig.root, rig.thumb, ThumbTipRatio);
                Vector3 fTip = GetChainTipInRoot(rig.root, fBones, fTipRatio);
                Vector3 mid = 0.5f * (tTip + fTip);
                if (mid.y > minPalmarClearanceY) mid.y = minPalmarClearanceY;

                Vector3 diff = tTip - fTip;
                float dist = diff.magnitude;
                Vector3 dn = dist > 1e-5f ? (diff / dist) : Vector3.up;

                Vector3 tGoal = Vector3.Lerp(mid + dn * (padRadius * 0.85f), fTip + dn * padRadius, 0.70f);
                Vector3 fGoal = Vector3.Lerp(mid - dn * (padRadius * 0.85f), tTip - dn * padRadius, 0.70f);
                if (tGoal.y > minPalmarClearanceY) tGoal.y = minPalmarClearanceY;
                if (fGoal.y > minPalmarClearanceY) fGoal.y = minPalmarClearanceY;

                // Cập nhật chuỗi ngón cái: IP -> MCP -> CMC Opp -> CMC Sweep
                tAng.ip = StepPostHingeInRoot(rig.root, rig.thumb[2], thumbHingeAxis, rig.thumbBendDirection, tAng.ip, 0f, 78f,
                    GetChainTipInRoot(rig.root, rig.thumb, ThumbTipRatio), tGoal, 0.75f);
                WriteThumbPoseImmediate(rig, isLeft, tAng);

                tAng.mcp = StepPostHingeInRoot(rig.root, rig.thumb[1], thumbHingeAxis, rig.thumbBendDirection, tAng.mcp, 0f, 66f,
                    GetChainTipInRoot(rig.root, rig.thumb, ThumbTipRatio), tGoal, 0.75f);
                WriteThumbPoseImmediate(rig, isLeft, tAng);

                tAng.cmcOpp = StepPostHingeInRoot(rig.root, rig.thumb[0], Vector3.forward, oppZSign, tAng.cmcOpp, 2f, 68f,
                    GetChainTipInRoot(rig.root, rig.thumb, ThumbTipRatio), tGoal, 0.75f);
                WriteThumbPoseImmediate(rig, isLeft, tAng);

                if (rig.thumb[0].parent != null)
                {
                    Vector3 sweepAxisWorld = rig.thumb[0].parent.TransformDirection(
                        rig.thumbInitRot[0] * (rig.thumbCmcBendAxis.normalized * rig.thumbCmcBendDirection));
                    Vector3 sweepAxisRoot = rig.root.InverseTransformDirection(sweepAxisWorld).normalized;
                    Vector3 j0 = rig.root.InverseTransformPoint(rig.thumb[0].position);
                    Vector3 p0 = GetChainTipInRoot(rig.root, rig.thumb, ThumbTipRatio);
                    tAng.cmcSweep = StepAroundRootAxis(j0, p0, tGoal, sweepAxisRoot, tAng.cmcSweep, -5f, 72f, 0.80f);
                    WriteThumbPoseImmediate(rig, isLeft, tAng);
                }

                // Cập nhật chuỗi ngón mục tiêu: DIP -> PIP -> MCP
                fAng.dip = StepPostHingeInRoot(rig.root, fBones[2], fingerHingeAxis, fDir, fAng.dip, 2f, 75f,
                    GetChainTipInRoot(rig.root, fBones, fTipRatio), fGoal, 0.65f);
                WriteFingerPoseImmediate(fBones, fInits, fAng, fingerHingeAxis, fDir);

                fAng.pip = StepPostHingeInRoot(rig.root, fBones[1], fingerHingeAxis, fDir, fAng.pip, 5f, 102f,
                    GetChainTipInRoot(rig.root, fBones, fTipRatio), fGoal, 0.75f);
                WriteFingerPoseImmediate(fBones, fInits, fAng, fingerHingeAxis, fDir);

                fAng.mcp = StepPostHingeInRoot(rig.root, fBones[0], fingerHingeAxis, fDir, fAng.mcp, 5f, 86f,
                    GetChainTipInRoot(rig.root, fBones, fTipRatio), fGoal, 0.75f);
                WriteFingerPoseImmediate(fBones, fInits, fAng, fingerHingeAxis, fDir);
            }

            outIkThumb0 = rig.thumb[0].localRotation;
            outIkThumb1 = rig.thumb[1].localRotation;
            outIkThumb2 = rig.thumb[2].localRotation;

            // Hòa trộn mượt ngón mục tiêu và xương bàn tay theo contactWeight riêng của từng ngón
            if (contactWeight < 0.999f)
            {
                fBones[0].localRotation = Quaternion.Slerp(fkFinger0, fBones[0].localRotation, contactWeight);
                fBones[1].localRotation = Quaternion.Slerp(fkFinger1, fBones[1].localRotation, contactWeight);
                fBones[2].localRotation = Quaternion.Slerp(fkFinger2, fBones[2].localRotation, contactWeight);
                if (fingerIdx == 2 && rig.palmRing != null)
                    rig.palmRing.localRotation = Quaternion.Slerp(fkPalmRing, rig.palmRing.localRotation, contactWeight);
                if (fingerIdx == 3 && rig.palmPinky != null)
                    rig.palmPinky.localRotation = Quaternion.Slerp(fkPalmPinky, rig.palmPinky.localRotation, contactWeight);
            }
        }

        private static Vector3 GetChainTipInRoot(Transform root, Transform[] chain, float tipRatio)
        {
            Transform b2 = chain[2];
            float refSegLen = b2.localPosition.magnitude;
            if (refSegLen < 1e-5f && chain[1] != null) refSegLen = chain[1].localPosition.magnitude;
            Vector3 tipWorld = b2.TransformPoint(new Vector3(0f, refSegLen * tipRatio, 0f));
            return root.InverseTransformPoint(tipWorld);
        }

        private static float StepPostHingeInRoot(
            Transform root, Transform bone, Vector3 localAxis, float sign,
            float curAngle, float minDeg, float maxDeg,
            Vector3 tipInRoot, Vector3 goalInRoot, float gain)
        {
            float clampedSign = Mathf.Sign(sign == 0f ? 1f : sign);
            Vector3 axisWorld = bone.TransformDirection(localAxis.normalized * clampedSign);
            Vector3 axisRoot = root.InverseTransformDirection(axisWorld);
            if (axisRoot.sqrMagnitude < 1e-8f) return curAngle;
            axisRoot.Normalize();
            Vector3 jointRoot = root.InverseTransformPoint(bone.position);
            return StepAroundRootAxis(jointRoot, tipInRoot, goalInRoot, axisRoot, curAngle, minDeg, maxDeg, gain);
        }

        private static float StepAroundRootAxis(
            Vector3 jointRoot, Vector3 tipRoot, Vector3 goalRoot, Vector3 axisRoot,
            float curAngle, float minDeg, float maxDeg, float gain)
        {
            Vector3 r = tipRoot - jointRoot;
            Vector3 t = goalRoot - jointRoot;
            Vector3 rProj = r - Vector3.Dot(r, axisRoot) * axisRoot;
            Vector3 tProj = t - Vector3.Dot(t, axisRoot) * axisRoot;
            if (rProj.sqrMagnitude < 1e-10f || tProj.sqrMagnitude < 1e-10f) return curAngle;
            float deltaDeg = Mathf.Atan2(
                Vector3.Dot(Vector3.Cross(rProj, tProj), axisRoot),
                Vector3.Dot(rProj, tProj)) * Mathf.Rad2Deg;
            return Mathf.Clamp(curAngle + deltaDeg * gain, minDeg, maxDeg);
        }

        private static void WriteThumbPoseImmediate(HandRigConfig rig, bool isLeft, ThumbAngles ang)
        {
            if (rig.thumb == null || rig.thumb.Length < 3 || rig.thumbInitRot == null || rig.thumbInitRot.Length < 3) return;
            float oppZSign = isLeft ? -1f : 1f;
            float cmcDir = Mathf.Sign(rig.thumbCmcBendDirection == 0f ? 1f : rig.thumbCmcBendDirection);
            float hDir = Mathf.Sign(rig.thumbBendDirection == 0f ? 1f : rig.thumbBendDirection);

            if (rig.thumb[0] != null && IsValidQuaternion(rig.thumbInitRot[0]))
            {
                Quaternion cmcDelta = Quaternion.AngleAxis(ang.cmcSweep * cmcDir, rig.thumbCmcBendAxis.normalized)
                                      * Quaternion.AngleAxis(ang.cmcOpp * oppZSign, Vector3.forward);
                rig.thumb[0].localRotation = rig.thumbInitRot[0] * cmcDelta;
            }
            if (rig.thumb[1] != null && IsValidQuaternion(rig.thumbInitRot[1]))
            {
                rig.thumb[1].localRotation = rig.thumbInitRot[1] * Quaternion.AngleAxis(ang.mcp * hDir, rig.thumbBendAxis.normalized);
            }
            if (rig.thumb[2] != null && IsValidQuaternion(rig.thumbInitRot[2]))
            {
                rig.thumb[2].localRotation = rig.thumbInitRot[2] * Quaternion.AngleAxis(ang.ip * hDir, rig.thumbBendAxis.normalized);
            }
        }

        private static void WriteFingerPoseImmediate(
            Transform[] bones, Quaternion[] initRots, FingerAngles ang, Vector3 axis, float dir)
        {
            if (bones == null || bones.Length < 3 || initRots == null || initRots.Length < 3) return;
            float clampedDir = Mathf.Sign(dir == 0f ? 1f : dir);
            Vector3 normAxis = axis.sqrMagnitude >= 0.0001f ? axis.normalized : Vector3.right;

            if (bones[0] != null && IsValidQuaternion(initRots[0]))
            {
                Quaternion mcpDelta = Quaternion.AngleAxis(-clampedDir * ang.splay, Vector3.forward)
                                      * Quaternion.AngleAxis(ang.mcp * clampedDir, normAxis);
                bones[0].localRotation = initRots[0] * mcpDelta;
            }
            if (bones[1] != null && IsValidQuaternion(initRots[1]))
            {
                bones[1].localRotation = initRots[1] * Quaternion.AngleAxis(ang.pip * clampedDir, normAxis);
            }
            if (bones[2] != null && IsValidQuaternion(initRots[2]))
            {
                bones[2].localRotation = initRots[2] * Quaternion.AngleAxis(ang.dip * clampedDir, normAxis);
            }
        }

        private void SnapshotBoneRotations(HandRigConfig rig)
        {
            int idx = 0;
            SaveChainSnapshot(rig.thumb, ref idx);
            SaveChainSnapshot(rig.index, ref idx);
            SaveChainSnapshot(rig.middle, ref idx);
            SaveChainSnapshot(rig.ring, ref idx);
            SaveChainSnapshot(rig.pinky, ref idx);
            _prevBoneRots[15] = rig.palmRing != null ? rig.palmRing.localRotation : Quaternion.identity;
            _prevBoneRots[16] = rig.palmPinky != null ? rig.palmPinky.localRotation : Quaternion.identity;
        }

        private void SaveChainSnapshot(Transform[] chain, ref int idx)
        {
            for (int i = 0; i < 3; i++)
            {
                _prevBoneRots[idx++] = (chain != null && i < chain.Length && chain[i] != null)
                    ? chain[i].localRotation
                    : Quaternion.identity;
            }
        }

        private void SmoothBoneRotationsDamped(HandRigConfig rig, Vector4[] derivs, float smoothTime, float dt)
        {
            int idx = 0;
            SmoothChainDamped(rig.thumb, derivs, ref idx, smoothTime, dt);
            SmoothChainDamped(rig.index, derivs, ref idx, smoothTime, dt);
            SmoothChainDamped(rig.middle, derivs, ref idx, smoothTime, dt);
            SmoothChainDamped(rig.ring, derivs, ref idx, smoothTime, dt);
            SmoothChainDamped(rig.pinky, derivs, ref idx, smoothTime, dt);
            if (rig.palmRing != null)
                rig.palmRing.localRotation = SmoothDampQuaternion(_prevBoneRots[15], rig.palmRing.localRotation, ref derivs[15], smoothTime, dt);
            if (rig.palmPinky != null)
                rig.palmPinky.localRotation = SmoothDampQuaternion(_prevBoneRots[16], rig.palmPinky.localRotation, ref derivs[16], smoothTime, dt);
        }

        private void SmoothChainDamped(Transform[] chain, Vector4[] derivs, ref int idx, float smoothTime, float dt)
        {
            for (int i = 0; i < 3; i++)
            {
                Quaternion prev = _prevBoneRots[idx];
                if (chain != null && i < chain.Length && chain[i] != null)
                {
                    chain[i].localRotation = SmoothDampQuaternion(prev, chain[i].localRotation, ref derivs[idx], smoothTime, dt);
                }
                idx++;
            }
        }

        private static Quaternion SmoothDampQuaternion(Quaternion rot, Quaternion target, ref Vector4 deriv, float smoothTime, float dt)
        {
            if (dt < 1e-5f || smoothTime < 1e-4f)
            {
                deriv = Vector4.zero;
                return target;
            }
            if (Quaternion.Dot(rot, target) < 0f)
            {
                target = new Quaternion(-target.x, -target.y, -target.z, -target.w);
            }

            Vector4 res = new Vector4(
                Mathf.SmoothDamp(rot.x, target.x, ref deriv.x, smoothTime, Mathf.Infinity, dt),
                Mathf.SmoothDamp(rot.y, target.y, ref deriv.y, smoothTime, Mathf.Infinity, dt),
                Mathf.SmoothDamp(rot.z, target.z, ref deriv.z, smoothTime, Mathf.Infinity, dt),
                Mathf.SmoothDamp(rot.w, target.w, ref deriv.w, smoothTime, Mathf.Infinity, dt));

            float mag = res.magnitude;
            if (mag < 1e-6f)
            {
                deriv = Vector4.zero;
                return target;
            }
            res /= mag;

            // Chiếu đạo hàm lên mặt phẳng tiếp tuyến mặt cầu S3 để giữ vận tốc góc liên tục, không bị trôi hướng kính
            deriv -= Vector4.Project(deriv, res);
            return new Quaternion(res.x, res.y, res.z, res.w);
        }

        private void RotateBoneRelative(
            Transform bone, Quaternion initRot, float angleDeg, Vector3 axis, float dir, bool snapImmediate)
        {
            if (bone == null || axis.sqrMagnitude < 0.0001f || !IsValidQuaternion(initRot)) return;
            float clampedDir = Mathf.Sign(dir == 0f ? 1f : dir);
            Quaternion delta = Quaternion.AngleAxis(angleDeg * clampedDir, axis.normalized);
            Quaternion targetRot = initRot * delta;
            if (Application.isPlaying && !snapImmediate)
            {
                bone.localRotation = Quaternion.Slerp(bone.localRotation, targetRot, Time.deltaTime * jointSmoothSpeed);
            }
            else
            {
                bone.localRotation = targetRot;
            }
        }

        private static bool IsValidQuaternion(Quaternion q)
        {
            float sq = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
            return sq > 0.5f;
        }

        [ContextMenu("Reset Bones to Flat Pose")]
        public void ResetBonesToFlatPose()
        {
            enableManualCurlTest = false;
            debugTestCurl = 0f;
            if (Application.isPlaying && leftHandRig.isInitialized && rightHandRig.isInitialized)
            {
                ResetRigToRest(leftHandRig);
                ResetRigToRest(rightHandRig);
            }
            else
            {
                WipeBoneOverridesAndRevertToRestPose();
            }
            Debug.Log("[Hand3DVisualizer] Đã reset toàn bộ khớp ngón tay 2 bàn tay về vị trí duỗi thẳng ban đầu.");
        }

        private void ResetRigToRest(HandRigConfig rig)
        {
            if (rig == null || !rig.isInitialized) return;
            ResetChain(rig.thumb, rig.thumbInitRot);
            ResetChain(rig.index, rig.indexInitRot);
            ResetChain(rig.middle, rig.middleInitRot);
            ResetChain(rig.ring, rig.ringInitRot);
            ResetChain(rig.pinky, rig.pinkyInitRot);
            if (rig.palmRing != null && IsValidQuaternion(rig.palmRingInitRot))
                rig.palmRing.localRotation = rig.palmRingInitRot;
            if (rig.palmPinky != null && IsValidQuaternion(rig.palmPinkyInitRot))
                rig.palmPinky.localRotation = rig.palmPinkyInitRot;
        }

        private void ResetChain(Transform[] bones, Quaternion[] initRots)
        {
            if (bones == null || initRots == null) return;
            for (int i = 0; i < Mathf.Min(bones.Length, initRots.Length); i++)
            {
                if (bones[i] != null && IsValidQuaternion(initRots[i]))
                {
                    bones[i].localRotation = initRots[i];
                }
            }
        }

        [ContextMenu("Fix Hierarchy: Remove Duplicate Child Models")]
        public void CleanupDuplicateChildModels()
        {
            CleanupRootChildren(leftHandRig.root, "LeftHand", "LeftHand_FromRight");
            CleanupRootChildren(rightHandRig.root, "RightHand", null);
        }

        private void CleanupRootChildren(Transform root, string primaryModelName, string duplicateNamePattern)
        {
            if (root == null) return;
            System.Collections.Generic.List<Transform> toRemove = new System.Collections.Generic.List<Transform>();
            foreach (Transform child in root)
            {
                if (!string.IsNullOrEmpty(duplicateNamePattern) &&
                    child.name.IndexOf(duplicateNamePattern, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    toRemove.Add(child);
                }
            }
            foreach (var t in toRemove)
            {
                Debug.LogWarning($"[Hand3DVisualizer] Đã tự động xóa bỏ model con trùng lặp '{t.name}' dưới '{root.name}'.");
                if (Application.isPlaying)
                {
                    Destroy(t.gameObject);
                }
                else
                {
#if UNITY_EDITOR
                    DestroyImmediate(t.gameObject);
#endif
                }
            }
        }

        [ContextMenu("Wipe Bone Transform Overrides & Revert to Clean Rest Pose")]
        public void WipeBoneOverridesAndRevertToRestPose()
        {
            WipeRigBones(leftHandRig);
            WipeRigBones(rightHandRig);
            debugTestCurl = 0f;
#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.EditorUtility.SetDirty(gameObject);
            if (!Application.isPlaying && gameObject.scene.IsValid())
            {
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(gameObject.scene);
            }
#endif
            Debug.Log("[Hand3DVisualizer] Đã xóa sạch mọi dirty override trên 30 đốt xương, đưa cả 2 bàn tay về thế mở phẳng (Flat Open Rest Pose).");
        }

        private void WipeRigBones(HandRigConfig rig)
        {
            if (rig == null) return;
            WipeChain(rig.thumb);
            WipeChain(rig.index);
            WipeChain(rig.middle);
            WipeChain(rig.ring);
            WipeChain(rig.pinky);
        }

        private void WipeChain(Transform[] bones)
        {
            if (bones == null) return;
            foreach (var b in bones)
            {
                if (b != null)
                {
#if UNITY_EDITOR
                    if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(b))
                    {
                        var so = new UnityEditor.SerializedObject(b);
                        var prop = so.FindProperty("m_LocalRotation");
                        if (prop != null && prop.prefabOverride)
                        {
                            UnityEditor.PrefabUtility.RevertPropertyOverride(
                                prop,
                                UnityEditor.InteractionMode.AutomatedAction
                            );
                        }
                    }
#endif
                }
            }
        }

        [ContextMenu("Auto-Map Blender Bones (.L / .R)")]
        public void AutoMapBlenderBones()
        {
            // Tự động nhận diện hậu tố .L hoặc .R
            MapRigAutoSuffix(leftHandRig, ".L", ".R");
            MapRigAutoSuffix(rightHandRig, ".R", ".L");

            ApplyVerifiedBendAxes();

            // Căn chỉnh góc xoay mô hình con để ngón tay hướng +Z (Root) và mu bàn tay hướng +Y (Root)
            AlignChildModelRotation(leftHandRig.root, "LeftHand", LeftModelEuler);
            AlignChildModelRotation(rightHandRig.root, "RightHand", RightModelEuler);

#if UNITY_EDITOR
            UnityEditor.EditorUtility.SetDirty(this);
            UnityEditor.EditorUtility.SetDirty(gameObject);
#endif
            Debug.Log("[Hand3DVisualizer] Đã tự động ánh xạ 30 đốt xương và cài đặt trục gập chuẩn cho cả 2 tay.");
        }

        private void ApplyVerifiedBendAxes()
        {
            // Thiết lập trục gập chuẩn theo kiểm chứng ma trận Unity từ Blender FBX:
            if (leftHandRig != null)
            {
                // TAY TRÁI (LeftHand):
                // - 4 ngón dài: gập quanh Vector3.right theo chiều -1f
                leftHandRig.fingerBendAxis = Vector3.right;
                leftHandRig.fingerBendDirection = -1f;
                // - Ngón cái CMC (.01): khép ngang quanh Vector3.right (+1f), đối chiếu quanh -Z trong ApplyThumbChain
                leftHandRig.thumbCmcBendAxis = Vector3.right;
                leftHandRig.thumbCmcBendDirection = 1f;
                // - Ngón cái MCP/IP (.02, .03): gập quanh trục (1, 0, -0.35) (+1f)
                leftHandRig.thumbBendAxis = new Vector3(1f, 0f, -0.35f).normalized;
                leftHandRig.thumbBendDirection = 1f;
            }

            if (rightHandRig != null)
            {
                // TAY PHẢI (RightHand):
                // - 4 ngón dài: gập quanh Vector3.right theo chiều +1f
                rightHandRig.fingerBendAxis = Vector3.right;
                rightHandRig.fingerBendDirection = 1f;
                // - Ngón cái CMC (.01): khép ngang quanh Vector3.right (+1f), đối chiếu quanh +Z trong ApplyThumbChain
                rightHandRig.thumbCmcBendAxis = Vector3.right;
                rightHandRig.thumbCmcBendDirection = 1f;
                // - Ngón cái MCP/IP (.02, .03): gập quanh trục (1, 0, +0.35) (+1f)
                rightHandRig.thumbBendAxis = new Vector3(1f, 0f, 0.35f).normalized;
                rightHandRig.thumbBendDirection = 1f;
            }
        }

        // Trong Unity tại Euler(0,0,0):
        // - RightHand.fbx: ngón -X, mu +Y, lòng -Y, cái -Z, út +Z -> Euler(0, 90, 0) đưa ngón về +Z, mu +Y, cái -X, út +X.
        // - LeftHand.fbx:  ngón +X, mu +Y, lòng -Y, cái -Z, út +Z -> Euler(0, -90, 0) đưa ngón về +Z, mu +Y, cái +X, út -X.
        private static readonly Vector3 RightModelEuler = new Vector3(0f, 90f, 0f);
        private static readonly Vector3 LeftModelEuler = new Vector3(0f, -90f, 0f);

        private void AlignChildModelRotation(Transform root, string modelName, Vector3 targetEuler)
        {
            if (root == null) return;
            foreach (Transform child in root)
            {
                if (child.name.IndexOf(modelName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    // Cổ tay (xương hand.L / hand.R) nằm ở gốc FBX: đặt model trùng gốc Root để xoay quanh cổ tay.
                    // Prefab đang lưu LeftHand ở x = -1 (sót từ bản FBX cũ chưa căn giữa), làm tay trái lệch và văng vòng khi xoay.
                    child.localPosition = Vector3.zero;
                    child.localEulerAngles = targetEuler;
#if UNITY_EDITOR
                    UnityEditor.EditorUtility.SetDirty(child);
#endif
                    Debug.Log($"[Hand3DVisualizer] Đã tự động đặt góc xoay mô hình '{child.name}' về {targetEuler}.");
                    return;
                }
            }
        }

        private void MapRigAutoSuffix(HandRigConfig rig, string primarySuffix, string fallbackSuffix)
        {
            if (rig == null || rig.root == null) return;

            string suffix = HasAnyBoneWithSuffix(rig.root, primarySuffix) ? primarySuffix : fallbackSuffix;
            rig.thumb  = FindChainAliases(rig.root, new[] { "thumb", "finger_thumb" }, suffix);
            rig.index  = FindChainAliases(rig.root, new[] { "finger_index", "index", "f_index" }, suffix);
            rig.middle = FindChainAliases(rig.root, new[] { "finger_middle", "middle", "f_middle" }, suffix);
            rig.ring   = FindChainAliases(rig.root, new[] { "finger_ring", "ring", "f_ring" }, suffix);
            rig.pinky  = FindChainAliases(rig.root, new[] { "finger_pinky", "pinky", "f_pinky", "finger_little", "little" }, suffix);
        }

        private bool HasAnyBoneWithSuffix(Transform root, string suffix)
        {
            Transform[] allChildren = root.GetComponentsInChildren<Transform>(true);
            foreach (Transform t in allChildren)
            {
                if (t.name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private Transform[] FindChainAliases(Transform root, string[] prefixes, string suffix)
        {
            Transform[] result = new Transform[3];
            Transform[] allChildren = root.GetComponentsInChildren<Transform>(true);

            for (int i = 0; i < 3; i++)
            {
                string num = $"0{i + 1}";
                foreach (string prefix in prefixes)
                {
                    string exactDot = $"{prefix}.{num}{suffix}";
                    string exactUnder = $"{prefix}_{num}{suffix}";
                    foreach (Transform t in allChildren)
                    {
                        if (string.Equals(t.name, exactDot, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(t.name, exactUnder, StringComparison.OrdinalIgnoreCase))
                        {
                            result[i] = t;
                            break;
                        }
                    }
                    if (result[i] != null) break;
                }
            }
            return result;
        }
    }
}
