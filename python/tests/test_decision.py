"""Decision logic tests with synthetic FrameResult sequences. Run: python -m pytest tests/"""
from punchar.config import load_config
from punchar.decision import DecisionLogic
from punchar.recognizer.base import FrameResult, HandResult


def make_hand(handedness="Left", shape="Closed_Fist", size=0.1, score=0.9, x=0.5, y=0.5):
    """Fake hand whose wrist->middle-MCP distance equals `size`."""
    lms = [(x, y, 0.0)] * 21
    lms[0] = (x, y, 0.0)
    lms[9] = (x, y - size, 0.0)
    return HandResult(handedness, shape, score, lms, lms)


def test_no_hands_no_events():
    logic = DecisionLogic(load_config()["decision"])
    assert logic.update(FrameResult(0, 0, [])) == []


def test_idle_fist_does_not_strike():
    logic = DecisionLogic(load_config()["decision"])
    for i in range(10):
        # Stationary fist held less than block_hold_ms or moving around
        # Here size=0.10, but at 0..10 * 10 ms (total 90ms < block_hold_ms 120ms)
        assert logic.update(FrameResult(i, i * 10, [make_hand(size=0.1)])) == []


def test_fast_growing_fist_emits_punch():
    logic = DecisionLogic(load_config()["decision"])
    events = []
    # Frame 0: small fist at t=0
    events.extend(logic.update(FrameResult(0, 0, [make_hand(size=0.10)])))
    # Frame 1: fist growing at t=33 (growth > 15%)
    events.extend(logic.update(FrameResult(1, 33, [make_hand(size=0.15)])))
    punches = [e for e in events if e.kind == "PUNCH_STRAIGHT"]
    assert len(punches) == 1
    assert punches[0].hand == "Left"


def test_open_palm_push_emits_strike():
    logic = DecisionLogic(load_config()["decision"])
    events = []
    # Frame 0: palm at t=0
    events.extend(logic.update(FrameResult(0, 0, [make_hand(shape="Open_Palm", size=0.10)])))
    # Frame 1: pushing palm at t=40
    events.extend(logic.update(FrameResult(1, 40, [make_hand(shape="Open_Palm", size=0.15)])))
    palms = [e for e in events if e.kind == "OPEN_PALM"]
    assert len(palms) == 1
    assert palms[0].hand == "Left"


def test_cooldown_blocks_immediate_repeat():
    logic = DecisionLogic(load_config()["decision"])
    events1 = []
    events1.extend(logic.update(FrameResult(0, 0, [make_hand(size=0.10)])))
    events1.extend(logic.update(FrameResult(1, 40, [make_hand(size=0.16)])))
    assert len([e for e in events1 if e.kind == "PUNCH_STRAIGHT"]) == 1

    # Immediately in cooldown (t=70 < cooldown 250ms)
    events2 = logic.update(FrameResult(2, 70, [make_hand(size=0.25)]))
    assert len(events2) == 0


def test_block_held_fist_emits_block():
    logic = DecisionLogic(load_config()["decision"])
    events = []
    # Hold stationary fist for 200ms (> block_hold_ms 120ms)
    for i in range(8):
        t_ms = i * 30
        ev = logic.update(FrameResult(i, t_ms, [make_hand(size=0.10)]))
        events.extend(ev)

    block_events = [e for e in events if e.kind == "BLOCK"]
    assert len(block_events) == 1
    assert block_events[0].kind == "BLOCK"


def test_get_corrected_handedness():
    from punchar.decision.features import get_corrected_handedness

    # String input
    assert get_corrected_handedness("Left", 0.9) == ("Left", 0.9)
    assert get_corrected_handedness("Left", 0.9, invert=True) == ("Right", 0.9)
    assert get_corrected_handedness("Right", 0.8, invert_handedness=True) == ("Left", 0.8)

    # MediaPipe Classification mock
    class MockClassification:
        label = "Left"
        score = 0.95

    class MockHandedness:
        classification = [MockClassification()]

    label, score = get_corrected_handedness(MockHandedness(), invert_handedness=False)
    assert label == "Left" and score == 0.95

    label_inv, _ = get_corrected_handedness(MockHandedness(), invert_handedness=True)
    assert label_inv == "Right"


def test_snap_jab_after_idle_windup_is_detected():
    """Fast jab preceded by idle/windup frames inside the window must still trigger immediately."""
    logic = DecisionLogic(load_config()["decision"])
    events = []
    events.extend(logic.update(FrameResult(0, 0, [make_hand(size=0.12)])))
    events.extend(logic.update(FrameResult(1, 45, [make_hand(size=0.115)])))  # slight pull-back
    events.extend(logic.update(FrameResult(2, 90, [make_hand(size=0.130)])))  # fast jab forward!
    punches = [e for e in events if e.kind == "PUNCH_STRAIGHT"]
    assert len(punches) == 1


def test_foreshortened_straight_punch_and_blur_fallback():
    """Straight punch where 0->9 foreshortens and MediaPipe drops shape to 'None' still fires via 5->17 & r_open."""
    logic = DecisionLogic(load_config()["decision"])

    def make_real_fist(scale, shape, score, x=0.5, y=0.5):
        lms = [(x, y, 0.0)] * 21
        lms[0] = (x, y, 0.0)
        # Pitch forward reduces y9-y0, while knuckle width x17-x5 grows with scale
        lms[9] = (x, y - 0.55 * scale, 0.0)
        lms[5] = (x - 0.35 * scale, y - 0.50 * scale, 0.0)
        lms[17] = (x + 0.35 * scale, y - 0.50 * scale, 0.0)
        # Curled fingertips close to wrist (r_open < fist_max_r_open)
        for tid in (8, 12, 16, 20):
            lms[tid] = (x, y - 0.45 * scale, 0.0)
        return HandResult("Right", shape, score, lms, lms)

    events = []
    events.extend(logic.update(FrameResult(0, 0, [make_real_fist(0.10, "Closed_Fist", 0.85)])))
    # Motion-blurred frame drops classifier shape to 'None', fist approaches camera (scale 0.10 -> 0.135)
    events.extend(logic.update(FrameResult(1, 45, [make_real_fist(0.135, "None", 0.0)])))
    punches = [e for e in events if e.kind == "PUNCH_STRAIGHT"]
    assert len(punches) == 1
    assert punches[0].hand == "Right"


def _project_3d_palm(z_dist_m: float, pitch_deg: float, roll_deg: float, yaw_deg: float):
    """Build a synthetic rigid 3D palm in meters, rotate in SO(3), and project onto a 16:9 RGB webcam."""
    import math
    import numpy as np

    lf = 0.085
    la = lf / 1.25
    focal_norm = 1.47
    aspect = 16.0 / 9.0

    # Construct rigid palm anchors so k_anchor = 0.25*p5 + 0.35*p9 + 0.25*p13 + 0.15*p17 = (0, lf, 0)
    # and p17 - p5 = (la, 0, 0) (strictly orthogonal in 3D of exact lengths lf and la)
    p0 = np.array([0.0, 0.0, 0.0])
    p5 = np.array([-0.46 * la, lf, 0.0])
    p9 = np.array([-0.08 * la, lf, 0.0])
    p13 = np.array([+0.25 * la, lf, 0.0])
    p17 = np.array([+0.54 * la, lf, 0.0])
    #Verify 0.25*(-0.46) + 0.35*(-0.08) + 0.25*(0.25) + 0.15*(0.54) = -0.115 - 0.028 + 0.0625 + 0.081 = +0.0005 ~ 0

    rx, ry, rz = map(math.radians, (pitch_deg, roll_deg, yaw_deg))
    cx, sx = math.cos(rx), math.sin(rx)
    cy, sy = math.cos(ry), math.sin(ry)
    cz, sz = math.cos(rz), math.sin(rz)
    rot_x = np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]])
    rot_y = np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]])
    rot_z = np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]])
    rot = rot_z @ rot_y @ rot_x

    pts_local = {0: p0, 5: p5, 9: p9, 13: p13, 17: p17}
    lms = [(0.5, 0.5, 0.0)] * 21
    for idx, pt in pts_local.items():
        pr = rot @ pt
        # Weak-perspective / pinhole projection around palm center at z_dist_m
        uy = 0.5 + (pr[1] * focal_norm) / z_dist_m
        ux = 0.5 + ((pr[0] * focal_norm) / z_dist_m) / aspect
        lms[idx] = (float(ux), float(uy), float(pr[2]))
    # Curled fingertips near palm center
    for tid in (8, 12, 16, 20):
        lms[tid] = lms[9]
    return lms


def test_svd_pnp_depth_is_invariant_under_3d_rotations():
    """Monocular SVD-PnP depth must stay constant (<1% error) across arbitrary 3D wrist rotations."""
    from punchar.decision.features import estimate_monocular_palm_depth

    true_z = 0.50
    logic = DecisionLogic(load_config()["decision"])
    frame_id = 0
    for pitch in (-65, -35, 0, 35, 65):
        for roll in (-70, -40, 0, 40, 70):
            for yaw in (-40, 0, 40):
                lms = _project_3d_palm(true_z, pitch, roll, yaw)
                z_est, _, _ = estimate_monocular_palm_depth(lms)
                assert abs(z_est - true_z) < 0.005, f"Expected {true_z}m at ({pitch},{roll},{yaw}), got {z_est:.4f}m"

                # Rotating a fist in place at constant Z=0.50m must NEVER trigger a false PUNCH_STRAIGHT
                ev = logic.update(FrameResult(frame_id, frame_id * 35, [HandResult("Right", "Closed_Fist", 0.9, lms, lms)]))
                assert [e for e in ev if e.kind == "PUNCH_STRAIGHT"] == []
                frame_id += 1


def test_monocular_depth_approach_triggers_punch():
    """Approaching from 0.58m -> 0.38m on RGB webcam triggers PUNCH_STRAIGHT and tracks metric Z & Vz."""
    logic = DecisionLogic(load_config()["decision"])
    events = []
    for i, z_m in enumerate((0.58, 0.49, 0.38)):
        lms = _project_3d_palm(z_m, pitch_deg=45.0, roll_deg=30.0, yaw_deg=10.0)
        events.extend(logic.update(FrameResult(i, i * 40, [HandResult("Left", "Closed_Fist", 0.9, lms, lms)])))

    punches = [e for e in events if e.kind == "PUNCH_STRAIGHT"]
    assert len(punches) == 1
    assert logic.tracks["Left"].last_depth_m < 0.45
    assert logic.tracks["Left"].last_approach_mps > 0.8



