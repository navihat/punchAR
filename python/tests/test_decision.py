"""Decision logic tests with synthetic FrameResult sequences. Run: python -m pytest tests/"""
import pytest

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


def test_open_palm_needs_forward_travel_before_locking_the_hand():
    logic = DecisionLogic(load_config()["decision"], debug_hud=True)
    for t_ms, size in ((0, 0.25), (24, 0.262), (48, 0.295)):
        hand = make_hand(shape="Open_Palm", size=size)
        assert logic.update(FrameResult(t_ms, t_ms, [hand])) == []
    diagnostic = logic.strike_debug_snapshot(48)["left"]["motion"]["palm"]
    assert diagnostic["metric"] == "travel"
    assert diagnostic["progress"] < 1.0

    pushed = make_hand(shape="Open_Palm", size=0.39)
    assert [(event.t, event.kind) for event in logic.update(FrameResult(82, 82, [pushed]))] == [
        (82, "OPEN_PALM"),
    ]
    assert logic.update(FrameResult(120, 120, [pushed])) == []


def test_cooldown_blocks_immediate_repeat():
    logic = DecisionLogic(load_config()["decision"])
    events1 = []
    events1.extend(logic.update(FrameResult(0, 0, [make_hand(size=0.10)])))
    events1.extend(logic.update(FrameResult(1, 40, [make_hand(size=0.16)])))
    assert len([e for e in events1 if e.kind == "PUNCH_STRAIGHT"]) == 1

    # Immediately in cooldown (t=70 < cooldown 250ms)
    events2 = logic.update(FrameResult(2, 70, [make_hand(size=0.25)]))
    assert len(events2) == 0


@pytest.mark.parametrize(("shape", "kind"), [("Closed_Fist", "PUNCH_STRAIGHT"), ("Open_Palm", "OPEN_PALM")])
@pytest.mark.parametrize("side", ["Left", "Right"])
def test_dynamic_strike_requires_a_confirmed_return(shape, kind, side):
    logic = DecisionLogic(load_config()["decision"])

    def update(t_ms, scale):
        events = logic.update(FrameResult(t_ms, t_ms, [make_hand(side, shape, size=scale)]))
        return [(e.t, e.hand, e.kind) for e in events]

    assert update(0, 0.10) == []
    assert update(40, 0.16) == [(40, side, kind)]
    # Continued extension, partial withdrawal, and a one-frame scale drop all stay locked.
    for t_ms, scale in (
        (180, 0.18), (300, 0.22), (420, 0.15), (460, 0.20),
        (600, 0.10), (630, 0.22), (900, 0.22),
        (960, 0.10), (990, 0.10), (1020, 0.10),
    ):
        assert update(t_ms, scale) == []
    assert update(1053, 0.16) == [(1053, side, kind)]


def test_dynamic_strike_lock_is_shared_by_gestures_but_independent_per_hand():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", "Open_Palm", x=0.7)
    assert logic.update(FrameResult(0, 0, [left, right])) == []
    left_extended = make_hand("Left", size=0.16, x=0.3)
    events = logic.update(FrameResult(1, 40, [left_extended, right]))
    assert [(e.hand, e.kind) for e in events] == [("Left", "PUNCH_STRAIGHT")]
    right_extended = make_hand("Right", "Open_Palm", size=0.16, x=0.7)
    events = logic.update(FrameResult(2, 80, [left_extended, right_extended]))
    assert [(e.hand, e.kind) for e in events] == [("Right", "OPEN_PALM")]

    # A tracking gap and a switch to open palm do not rearm the extended left hand.
    assert logic.update(FrameResult(3, 500, [])) == []
    left_palm = make_hand("Left", "Open_Palm", size=0.16, x=0.3)
    assert logic.update(FrameResult(4, 550, [left_palm])) == []
    farther_extension = make_hand("Left", "Open_Palm", size=0.22, x=0.3)
    assert logic.update(FrameResult(5, 590, [farther_extension])) == []


def test_strike_debug_snapshot_reports_return_hold_and_cooldown():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", shape="Open_Palm", x=0.7)
    logic.update(FrameResult(0, 0, [left, right]))
    assert logic.strike_debug_snapshot(0)["left"]["state"] == "ready"
    extended = make_hand("Left", size=0.16, x=0.3)
    logic.update(FrameResult(1, 40, [extended, right]))
    assert logic.strike_debug_snapshot(40)["left"]["state"] == "returning"
    half_back = make_hand("Left", size=0.13, x=0.3)
    logic.update(FrameResult(2, 80, [half_back, right]))
    snapshot = logic.strike_debug_snapshot(80)
    assert snapshot["left"]["returned_fraction"] == pytest.approx(0.5)
    assert snapshot["left"]["state"] == "returning"
    assert snapshot["left"]["held_ms"] == 0
    assert snapshot["right"]["state"] == "ready"

    logic.update(FrameResult(3, 110, [left, right]))
    logic.update(FrameResult(4, 145, [left]))
    snapshot = logic.strike_debug_snapshot(145)
    assert snapshot["left"]["state"] == "holding"
    assert snapshot["left"]["held_ms"] == 35
    assert snapshot["left"]["returned_fraction"] == pytest.approx(1.0)
    assert snapshot["right"]["state"] == "lost"

    logic.update(FrameResult(5, 170, [left, right]))
    snapshot = logic.strike_debug_snapshot(170)
    assert snapshot["left"]["state"] == "cooldown"
    assert snapshot["left"]["cooldown_ms"] == 70
    logic.update(FrameResult(6, 240, [left, right]))
    assert logic.strike_debug_snapshot(240)["left"]["state"] == "ready"


def test_current_open_palm_overrides_recent_fist_during_a_push():
    cfg = load_config()["decision"]
    logic = DecisionLogic(cfg, debug_hud=True)
    logic.update(FrameResult(0, 0, [make_hand(size=0.10)]))
    palm = make_hand(shape="Open_Palm", size=0.16)
    # A second observation with the same handedness must not hide what fired.
    events = logic.update(FrameResult(1, 50, [palm, make_hand(shape="None")]))
    assert [e.kind for e in events] == ["OPEN_PALM"]
    snapshot = logic.strike_debug_snapshot(50)["left"]
    assert snapshot["motion"]["punch"]["progress"] >= 1
    assert snapshot["motion"]["punch"]["source"] == "none"
    assert snapshot["motion"]["palm"]["progress"] >= 1
    assert snapshot["motion"]["palm"]["source"] == "model"
    assert snapshot["last_strike"] == {
        "t": 50, "kind": "OPEN_PALM", "shape": "Open_Palm", "score": 0.9, "openness": -1.0,
        "source": "model", "grace_age_ms": 0, "trigger": "gain", "palm_also_ready": False,
    }
    logic.update(FrameResult(2, 80, [palm]))
    assert logic.strike_debug_snapshot(80)["left"]["last_strike"] == snapshot["last_strike"]


def test_strike_debug_depth_progress_requires_both_speed_and_travel():
    cfg = load_config()["decision"]
    cfg.update(punch_size_growth=0.40, palm_min_scale_gain=0.40)
    logic = DecisionLogic(cfg, debug_hud=True)
    punch, palm = logic._motion_debug(0.12, 0.0, 2 * logic.punch_min_approach_mps, 0.5 * logic.punch_min_travel_m)
    assert punch["metric"] == "depth"
    assert punch["progress"] == pytest.approx(0.5)
    assert palm["metric"] == "travel"
    assert palm["progress"] == pytest.approx(0.5 * logic.punch_min_travel_m / logic.palm_min_travel_m)


def test_slight_windup_then_open_palm_emits_only_open_palm():
    logic = DecisionLogic(load_config()["decision"], debug_hud=True)
    assert logic.update(FrameResult(0, 0, [make_hand(size=0.10)])) == []
    assert logic.update(FrameResult(1, 40, [make_hand(size=0.106)])) == []
    assert logic.strike_debug_snapshot(40)["left"]["motion"]["punch"]["progress"] < 1
    assert logic.update(FrameResult(2, 80, [make_hand(size=0.118)])) == []
    assert logic.strike_debug_snapshot(80)["left"]["motion"]["punch"]["confirm_wait_ms"] == 120
    events = logic.update(FrameResult(3, 120, [make_hand(shape="Open_Palm", size=0.15)]))
    assert [(e.kind, e.t) for e in events] == [("OPEN_PALM", 120)]


def test_projected_palm_during_windup_overrides_recent_fist():
    logic = DecisionLogic(load_config()["decision"], debug_hud=True)
    assert logic.update(FrameResult(0, 0, [make_hand(size=0.10)])) == []

    # 40% growth is part of the windup, and still requires confirmation.
    assert logic.update(FrameResult(1, 40, [make_hand(size=0.14)])) == []
    assert logic.strike_debug_snapshot(40)["left"]["motion"]["punch"]["confirm_wait_ms"] > 0

    # Fingers point towards the camera, shortening their image-plane projection.
    lms = [(0.5, 0.55, 0.0)] * 21
    lms[5] = (0.45, 0.46, 0.0)
    lms[9] = (0.5, 0.45, 0.0)
    lms[13] = (0.53, 0.45, 0.0)
    lms[17] = (0.55, 0.46, 0.0)
    for tip in (8, 12, 16, 20):
        lms[tip] = (0.5, 0.27, -0.12)
    palm = HandResult("Left", "None", 0.8, lms, [])
    events = logic.update(FrameResult(2, 80, [palm]))
    assert [(e.kind, e.t) for e in events] == [("OPEN_PALM", 80)]
    debug = logic.strike_debug_snapshot(80)["left"]["last_strike"]
    assert debug["source"] == "geometry"
    assert logic.update(FrameResult(3, 110, [palm])) == []


def test_smaller_punch_confirms_with_a_sustained_fist():
    logic = DecisionLogic(load_config()["decision"])
    for t_ms, scale in ((0, 0.10), (40, 0.108), (80, 0.120), (120, 0.125), (150, 0.128), (180, 0.132), (199, 0.139)):
        assert logic.update(FrameResult(t_ms, t_ms, [make_hand(size=scale)])) == []
    events = logic.update(FrameResult(200, 200, [make_hand(size=0.14)]))
    assert [(e.kind, e.t) for e in events] == [("PUNCH_STRAIGHT", 200)]


def test_depth_only_punch_rearms_after_returning_in_depth():
    cfg = load_config()["decision"]
    cfg.update(punch_size_growth=9.0, punch_min_vel_scale=99.0)
    logic = DecisionLogic(cfg)
    events = []
    for t_ms, depth_m in (
        (0, 0.62), (40, 0.48), (80, 0.37), (300, 0.35), (340, 0.32), (500, 0.32),
        (560, 0.62), (590, 0.62), (620, 0.62), (650, 0.62), (680, 0.62), (710, 0.62),
        (750, 0.45), (790, 0.34),
    ):
        scale = cfg["camera_focal_norm"] * cfg["palm_real_len_m"] / depth_m
        events.extend(logic.update(FrameResult(t_ms, t_ms, [make_hand(size=scale)])))

    assert [(e.t, e.kind) for e in events] == [(80, "PUNCH_STRAIGHT"), (790, "PUNCH_STRAIGHT")]


def test_two_hand_block_can_follow_a_dynamic_strike_while_waiting_for_return():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    left_extended = make_hand("Left", size=0.16, x=0.3)
    assert logic.update(FrameResult(0, 0, [left, right])) == []
    assert [e.kind for e in logic.update(FrameResult(1, 40, [left_extended, right]))] == ["PUNCH_STRAIGHT"]
    assert logic.update(FrameResult(2, 250, [left_extended, right])) == []
    events = logic.update(FrameResult(3, 370, [left_extended, right]))
    assert [(e.hand, e.kind, e.t) for e in events] == [("Left", "BLOCK", 370), ("Right", "BLOCK", 370)]


def test_block_hold_starts_during_open_palm_cooldown():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    palm = make_hand("Right", "Open_Palm", x=0.7)
    push = make_hand("Right", "Open_Palm", size=0.16, x=0.7)
    right = make_hand("Right", size=0.16, x=0.7)
    assert logic.update(FrameResult(0, 0, [left, palm])) == []
    assert [e.kind for e in logic.update(FrameResult(1, 40, [left, push]))] == ["OPEN_PALM"]

    for f, t in enumerate((80, 140, 199), start=2):
        assert logic.update(FrameResult(f, t, [left, right])) == []
    events = logic.update(FrameResult(5, 200, [left, right]))
    assert [(e.hand, e.kind, e.t) for e in events] == [("Left", "BLOCK", 200), ("Right", "BLOCK", 200)]
    for f, t in enumerate(range(230, 930, 30), start=6):
        assert logic.update(FrameResult(f, t, [left, right])) == []


def test_block_geometric_fist_rejects_one_extended_finger():
    logic = DecisionLogic(load_config()["decision"])
    pts = [(0.3, 0.60, 0.0)] * 21
    pts[5], pts[9], pts[13], pts[17] = (
        (0.275, 0.52, 0.0), (0.3, 0.50, 0.0), (0.31, 0.50, 0.0), (0.325, 0.52, 0.0),
    )
    for tip in (8, 12, 16, 20):
        pts[tip] = (0.3, 0.53, 0.0)
    curled = HandResult("Left", "Closed_Fist", 0.52, pts.copy(), [])
    pts[8] = (0.3, 0.41, 0.0)
    pointing = HandResult("Left", "None", 0.8, pts, [])
    right = make_hand("Right", x=0.7, y=0.60)
    for f, t in enumerate((0, 60, 120, 180)):
        assert logic.update(FrameResult(f, t, [pointing, right])) == []
    assert logic.update(FrameResult(4, 240, [curled, right])) == []
    assert [(e.hand, e.t) for e in logic.update(FrameResult(5, 360, [curled, right]))] == [
        ("Left", 360), ("Right", 360),
    ]


def test_block_requires_both_hands():
    for side in ("Left", "Right"):
        logic = DecisionLogic(load_config()["decision"])
        held_fist = [make_hand(handedness=side)]
        for frame_id, t_ms in enumerate(range(0, 1200, 30)):
            assert logic.update(FrameResult(frame_id, t_ms, held_fist)) == []


def test_block_rejects_a_lower_second_hand_until_both_fists_are_in_guard():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3, y=0.65)
    low_right = make_hand("Right", x=0.7, y=0.80)
    right = make_hand("Right", x=0.7, y=0.67)
    for frame_id, t_ms in enumerate(range(0, 360, 30)):
        assert logic.update(FrameResult(frame_id, t_ms, [left, low_right])) == []
    assert logic.update(FrameResult(12, 360, [left, right])) == []
    assert logic.update(FrameResult(13, 450, [left, right])) == []
    assert [(e.hand, e.t) for e in logic.update(FrameResult(14, 480, [left, right]))] == [
        ("Left", 480), ("Right", 480),
    ]


def test_block_emits_one_pair_for_a_sustained_guard():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    for t_ms in (0, 60, 119):
        assert logic.update(FrameResult(t_ms, t_ms, [left, right])) == []

    events = logic.update(FrameResult(120, 120, [right, left]))
    assert [(e.hand, e.kind, e.t, e.x) for e in events] == [
        ("Left", "BLOCK", 120, 0.3), ("Right", "BLOCK", 120, 0.7),
    ]
    for t_ms in range(150, 1500, 30):
        assert logic.update(FrameResult(t_ms, t_ms, [left, right])) == []


def test_block_counts_only_an_uninterrupted_overlap_of_two_fists():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    right_open = make_hand("Right", shape="Open_Palm", x=0.7)
    for t_ms, hands in (
        (0, [left, right_open]), (150, [left, right_open]),
        (180, [left, right]), (270, [left, right]), (290, [left]),
        (320, [left, right]), (439, [left, right]),
    ):
        assert logic.update(FrameResult(t_ms, t_ms, hands)) == []

    events = logic.update(FrameResult(440, 440, [left, right]))
    assert [(e.hand, e.kind, e.t) for e in events] == [
        ("Left", "BLOCK", 440), ("Right", "BLOCK", 440),
    ]


def test_block_requires_separate_fists_for_the_full_hold():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.40)
    close_right = make_hand("Right", x=0.43)
    right = make_hand("Right", x=0.65)

    for t_ms, second_fist in (
        (0, close_right), (60, close_right), (120, close_right), (180, close_right),
        (210, right), (270, right), (300, close_right),
        (330, right), (390, right), (449, right),
    ):
        assert logic.update(FrameResult(t_ms, t_ms, [left, second_fist])) == []

    events = logic.update(FrameResult(450, 450, [left, right]))
    assert [(e.hand, e.kind, e.t) for e in events] == [
        ("Left", "BLOCK", 450), ("Right", "BLOCK", 450),
    ]


def test_block_restarts_hold_after_camera_gap_or_guard_movement():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    moved = make_hand("Right", x=0.76)
    for f, (t, hand) in enumerate(((0, right), (300, right), (360, right), (420, moved), (480, moved))):
        assert logic.update(FrameResult(f, t, [left, hand])) == []
    assert [(e.hand, e.t) for e in logic.update(FrameResult(5, 540, [left, moved]))] == [
        ("Left", 540), ("Right", 540),
    ]


def test_block_rearms_only_after_a_confirmed_release():
    logic = DecisionLogic(load_config()["decision"])
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    right_open = make_hand("Right", shape="Open_Palm", x=0.7)
    assert logic.update(FrameResult(0, 0, [left, right])) == []
    assert len(logic.update(FrameResult(120, 120, [left, right]))) == 2

    # Losing tracking or briefly misclassifying a fist must not rearm the guard.
    for t_ms, hands in (
        (150, [left]), (540, [left]), (570, [left, right]), (700, [left, right]),
        (730, [left, right_open]), (760, [left, right]), (900, [left, right]),
        (930, [left, right_open]), (990, [left, right_open]), (1050, [left, right_open]),
        (1080, [left, right]), (1199, [left, right]),
    ):
        assert logic.update(FrameResult(t_ms, t_ms, hands)) == []

    events = logic.update(FrameResult(1200, 1200, [left, right]))
    assert [(e.hand, e.kind, e.t) for e in events] == [
        ("Left", "BLOCK", 1200), ("Right", "BLOCK", 1200),
    ]


def test_open_palm_after_one_hand_occlusion_allows_a_new_block():
    cfg = load_config()["decision"]
    logic = DecisionLogic(cfg)
    left = make_hand("Left", x=0.3)
    right = make_hand("Right", x=0.7)
    opened_left = make_hand("Left", shape="Open_Palm", x=0.3)
    assert logic.update(FrameResult(0, 0, [left, right])) == []
    assert len(logic.update(FrameResult(1, 120, [left, right]))) == 2

    for t_ms in (160, 225, 290):
        assert logic.update(FrameResult(t_ms, t_ms, [right])) == []
    # Reacquiring the fist alone cannot release the previous guard.
    for t_ms in (320, 400, 480):
        assert logic.update(FrameResult(t_ms, t_ms, [left, right])) == []

    for t_ms in (520, 580, 645):
        assert logic.update(FrameResult(t_ms, t_ms, [right])) == []
    assert logic.update(FrameResult(675, 675, [opened_left, right])) == []
    assert logic.update(FrameResult(710, 710, [left, right])) == []
    assert logic.update(FrameResult(800, 800, [left, right])) == []
    assert [(e.hand, e.t) for e in logic.update(FrameResult(830, 830, [left, right]))] == [
        ("Left", 830), ("Right", 830),
    ]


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


def test_clear_thrust_after_idle_windup_is_detected_immediately():
    logic = DecisionLogic(load_config()["decision"])
    events = []
    events.extend(logic.update(FrameResult(0, 0, [make_hand(size=0.12)])))
    events.extend(logic.update(FrameResult(1, 45, [make_hand(size=0.115)])))  # slight pull-back
    events.extend(logic.update(FrameResult(2, 90, [make_hand(size=0.17)])))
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
    # Motion blur drops the classifier to 'None' during a strong forward thrust.
    events.extend(logic.update(FrameResult(1, 45, [make_real_fist(0.15, "None", 0.0)])))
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


def test_tightly_curled_unclassified_fist_confirms_on_strong_forward_travel():
    logic = DecisionLogic(load_config()["decision"], debug_hud=True)

    def frame(t_ms, depth):
        pts = _project_3d_palm(depth, pitch_deg=0, roll_deg=0, yaw_deg=0)
        wrist, knuckle = pts[0], pts[9]
        closed_tip = tuple(a + 0.6 * (b - a) for a, b in zip(wrist, knuckle))
        for tip in (8, 12, 16, 20):
            pts[tip] = closed_tip
        return FrameResult(t_ms, t_ms, [HandResult("Left", "None", 0.85, pts, pts)])

    assert logic.update(frame(0, 0.86)) == []
    assert logic.update(frame(45, 0.74)) == []
    events = logic.update(frame(80, 0.65))
    assert [(e.t, e.kind) for e in events] == [(80, "PUNCH_STRAIGHT")]
    assert logic.strike_debug_snapshot(80)["left"]["last_strike"]["trigger"] == "depth"
    assert logic.update(frame(115, 0.58)) == []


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



