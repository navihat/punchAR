using UnityEngine;

namespace PunchAR.Hand3D
{
    public struct MonocularDepthSample
    {
        public float rawDepthMeters;
        public float sigmaMaxPerMeter;
        public float invariantPalmScale;
        public float palmTiltSin;
        public bool isValid;
    }

    /// <summary>
    /// Ước lượng độ sâu vật lý thực tế Z_cam (mét) và vận tốc tiến V_z (m/s) chỉ từ 1 webcam RGB thường.
    /// Nguyên lý: Giải nghiệm đóng giá trị kỳ dị (SVD-PnP Gram Matrix 2x2) trên khung xương bàn tay cứng
    /// (landmarks 0, 5, 9, 13, 17) — bất biến 100% trước mọi góc xoay Pitch/Yaw/Roll 3D trong SO(3),
    /// kết hợp bộ lọc Kalman động học 2 trạng thái [z_m, v_approach_mps].
    /// </summary>
    public static class MonocularDepthEstimator
    {
        public static MonocularDepthSample EstimateRigidPalmDepth(
            Vector3[] lm,
            float webcamAspect,
            float palmRealLenMeters,
            float cameraFocalNorm,
            float palmAspectRatio)
        {
            var result = new MonocularDepthSample
            {
                rawDepthMeters = 0.52f,
                sigmaMaxPerMeter = 2.8f,
                invariantPalmScale = 0.10f,
                palmTiltSin = 0f,
                isValid = false
            };

            if (lm == null || lm.Length < 18) return result;

            float a = webcamAspect > 0.01f ? webcamAspect : (16f / 9f);
            float lf = Mathf.Max(palmRealLenMeters, 0.035f);
            float la = lf / Mathf.Clamp(palmAspectRatio, 1.05f, 1.50f);
            float focal = Mathf.Max(cameraFocalNorm, 0.4f);

            Vector2 q0 = new Vector2(lm[0].x * a, lm[0].y);
            Vector2 q5 = new Vector2(lm[5].x * a, lm[5].y);
            Vector2 q9 = new Vector2(lm[9].x * a, lm[9].y);
            Vector2 q13 = new Vector2(lm[13].x * a, lm[13].y);
            Vector2 q17 = new Vector2(lm[17].x * a, lm[17].y);

            // Điểm neo trực giao trên hàng khớp gốc (vuông góc ~90° với trục ngang 5->17 trên cả 2 tay)
            Vector2 qKnuckle = 0.25f * q5 + 0.35f * q9 + 0.25f * q13 + 0.15f * q17;

            Vector2 u = (qKnuckle - q0) / lf;
            Vector2 v = (q17 - q5) / la;

            float e = u.sqrMagnitude;
            float f = v.sqrMagnitude;
            if (e < 1e-6f && f < 1e-6f) return result;

            float c = Vector2.Dot(u, v);
            float diff = e - f;
            float disc = Mathf.Sqrt(Mathf.Max(0f, diff * diff + 4f * c * c));

            float lamMax = Mathf.Max(1e-7f, 0.5f * (e + f + disc));
            float lamMin = Mathf.Max(0f, 0.5f * (e + f - disc));

            float sigmaMax = Mathf.Sqrt(lamMax);
            float sigmaMin = Mathf.Sqrt(lamMin);

            float rawZ = Mathf.Clamp(focal / sigmaMax, 0.15f, 1.80f);
            float cosGamma = Mathf.Clamp01(sigmaMin / sigmaMax);
            float sinGamma = Mathf.Sqrt(Mathf.Max(0f, 1f - cosGamma * cosGamma));

            result.rawDepthMeters = rawZ;
            result.sigmaMaxPerMeter = sigmaMax;
            result.invariantPalmScale = sigmaMax * lf;
            result.palmTiltSin = sinGamma;
            result.isValid = true;
            return result;
        }
    }

    public struct DepthKalmanFilter1D
    {
        public bool isInitialized;
        public float depthMeters;
        public float approachMps; // Dương (+): đang lao về phía webcam; Âm (-): đang thu về người

        private float _p00;
        private float _p01;
        private float _p11;

        public void Reset()
        {
            isInitialized = false;
            approachMps = 0f;
            _p00 = 0.01f;
            _p01 = 0f;
            _p11 = 1f;
        }

        public void UpdatePacket(float measuredDepthM, float dtSec, float sigmaAccel = 8.5f, float sigmaMeasBase = 0.011f)
        {
            float clampedMeas = Mathf.Clamp(measuredDepthM, 0.15f, 1.80f);
            if (!isInitialized || dtSec <= 0.001f)
            {
                depthMeters = clampedMeas;
                approachMps = 0f;
                _p00 = 0.005f;
                _p01 = 0f;
                _p11 = 0.5f;
                isInitialized = true;
                return;
            }

            float dt = Mathf.Clamp(dtSec, 0.005f, 0.25f);

            // Dự đoán trạng thái: z_k = z_{k-1} - approachMps * dt
            float zPred = depthMeters - approachMps * dt;
            float vPred = approachMps * Mathf.Exp(-2.0f * dt);

            float sa2 = sigmaAccel * sigmaAccel;
            float dt2 = dt * dt;
            float dt3 = dt2 * dt;
            float dt4 = dt2 * dt2;

            float q00 = 0.25f * sa2 * dt4;
            float q01 = -0.5f * sa2 * dt3;
            float q11 = sa2 * dt2;

            float p00 = _p00 - 2f * dt * _p01 + dt2 * _p11 + q00;
            float p01 = _p01 - dt * _p11 + q01;
            float p11 = _p11 + q11;

            // Nhiễu đo phối cảnh tăng bậc hai theo khoảng cách (Z / 0.5)^2
            float distRatio = clampedMeas / 0.50f;
            float distScale = Mathf.Clamp(distRatio * distRatio, 0.35f, 3.5f);
            float rMeas = sigmaMeasBase * distScale;
            float rVar = rMeas * rMeas;

            float innov = clampedMeas - zPred;
            float sCov = Mathf.Max(p00 + rVar, 1e-8f);
            float k0 = p00 / sCov;
            float k1 = p01 / sCov;

            depthMeters = Mathf.Clamp(zPred + k0 * innov, 0.15f, 1.80f);
            approachMps = Mathf.Clamp(vPred + k1 * innov, -6f, 6f);

            _p00 = Mathf.Max(1e-7f, (1f - k0) * p00);
            _p01 = (1f - k0) * p01;
            _p11 = Mathf.Max(1e-7f, p11 - k1 * p01);
        }
    }
}
