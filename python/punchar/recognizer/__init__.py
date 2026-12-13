from punchar.recognizer.base import FrameResult, HandResult, Recognizer
from punchar.recognizer.replay_recognizer import ReplayRecognizer


def create_from_config(cfg: dict) -> Recognizer:
    rcfg = cfg["recognizer"]
    if rcfg["type"] == "mediapipe":
        from punchar.recognizer.mediapipe_recognizer import MediaPipeRecognizer
        return MediaPipeRecognizer(rcfg["num_hands"], rcfg["det_conf"],
                                   rcfg["presence_conf"], rcfg["track_conf"],
                                   handedness_memory_ms=rcfg.get("handedness_memory_ms", 250),
                                   handedness_match_radius=rcfg.get("handedness_match_radius", 0.18),
                                   duplicate_hand_radius=rcfg.get("duplicate_hand_radius", 0.055))
    if rcfg["type"] == "replay":
        return ReplayRecognizer(rcfg["path"])
    raise ValueError(f"Unknown recognizer type: {rcfg['type']}")


__all__ = ["FrameResult", "HandResult", "Recognizer", "ReplayRecognizer", "create_from_config"]
