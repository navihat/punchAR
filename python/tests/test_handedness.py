from punchar.recognizer.base import HandResult
from punchar.recognizer.handedness import HandednessStabilizer


def observation(side, x, y=0.5):
    landmarks = [(x, y, 0.0)] * 21
    landmarks[0] = (x, y + 0.1, 0.0)
    return HandResult(side, "Closed_Fist", 0.9, landmarks, landmarks)


def test_right_hand_keeps_its_label_during_a_model_flip_and_overlapping_detection():
    tracker = HandednessStabilizer()
    assert [h.handedness for h in tracker.update([observation("Right", 0.61)], 0)] == ["Right"]
    assert [h.handedness for h in tracker.update([observation("Left", 0.64)], 40)] == ["Right"]
    duplicate = [observation("Left", 0.65), observation("Right", 0.66)]
    assert [h.handedness for h in tracker.update(duplicate, 80)] == ["Right"]


def test_overlapping_single_hand_with_different_palm_estimates_keeps_one_track():
    tracker = HandednessStabilizer()
    original = observation("Right", 0.64)
    tracker.update([observation("Left", 0.30), original], 0)
    second = observation("Right", 0.54)
    second.landmarks[0] = original.landmarks[0]
    assert [h.handedness for h in tracker.update([original, second], 40)] == ["Right"]


def test_distinct_hands_keep_their_identity_even_when_the_model_reuses_one_label():
    tracker = HandednessStabilizer()
    tracker.update([observation("Left", 0.34), observation("Right", 0.65)], 0)
    hands = tracker.update([observation("Left", 0.63), observation("Left", 0.36)], 40)
    assert [h.handedness for h in hands] == ["Right", "Left"]


def test_nested_detection_on_close_fist_keeps_the_larger_geometry_and_track_side():
    tracker = HandednessStabilizer()
    before = observation("Left", 0.409, 0.438)
    before.landmarks[0] = (0.363, 0.545, 0.0)
    tracker.update([before], 0)
    small = observation("Left", 0.420, 0.438)
    small.landmarks[0] = (0.376, 0.569, 0.0)
    small.landmarks[8] = (0.479, 0.577, 0.0)
    large = observation("Right", 0.393, 0.315)
    large.landmarks[0] = (0.337, 0.540, 0.0)
    large.landmarks[8] = (0.287, 0.552, 0.0)
    large.landmarks[12] = (0.505, 0.315, 0.0)

    (kept,) = tracker.update([small, large], 81)
    assert kept.handedness == "Left"
    assert kept.landmarks == large.landmarks
    assert [h.handedness for h in tracker.update([large], 155)] == ["Left"]


def test_reappearing_hand_uses_model_label_after_tracking_history_expires():
    tracker = HandednessStabilizer(memory_ms=250)
    tracker.update([observation("Right", 0.68)], 0)
    assert [h.handedness for h in tracker.update([observation("Left", 0.67)], 251)] == ["Left"]
