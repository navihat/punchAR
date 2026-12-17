"""Full pipeline: Capture -> Recognizer -> Decision Logic -> UDP to Unity.

Usage (from python/): python -m punchar.main [--config path.toml]
"""
import argparse
import time

from punchar.capture import Camera
from punchar.capture.recorder import Recorder
from punchar.config import load_config
from punchar.decision import DecisionLogic
from punchar.metrics import StageTimer
from punchar.paths import CONFIG_PATH
from punchar.recognizer import create_from_config
from punchar.transport import FrameSender, UdpSender


STRIKE_DEBUG_PORT = 5007


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--config", default=CONFIG_PATH)
    parser.add_argument("--camera", type=int, default=None, help="Camera index override (e.g. 0, 1, 2)")
    parser.add_argument("--debug-hud", action="store_true", help="Send live strike recovery to the Unity debug HUD")
    parser.add_argument("--record", metavar="PATH", help="Save processed frames to PATH.avi (+ .ts.txt) for tools/benchmark.py")
    args = parser.parse_args()
    cfg = load_config(args.config)
    if args.camera is not None:
        cfg["capture"]["camera"] = args.camera

    camera = Camera(**cfg["capture"]).start()
    recognizer = create_from_config(cfg)
    recognizer.load()
    decision = DecisionLogic(cfg["decision"], debug_hud=args.debug_hud)
    sender = UdpSender(**cfg["transport"])
    debug_sender = UdpSender(port=STRIKE_DEBUG_PORT) if args.debug_hud else None
    timer = StageTimer()
    recorder = None
    vcfg = dict(cfg.get("video", {}))
    video = FrameSender(timer=timer, **vcfg) if vcfg.pop("enabled", False) else None

    print(f"Sending to {sender.addr}" + (f", video to {video.addr}" if video else "") + ". Ctrl+C to stop.")
    if debug_sender is not None:
        print(f"Strike debug HUD: {debug_sender.addr}")
    try:
        while True:
            frame = camera.read()
            if frame is None:
                time.sleep(0.001)
                continue
            if args.record:
                if recorder is None:  # size known from the first real frame
                    h, w = frame.image.shape[:2]
                    recorder = Recorder(args.record, cfg["capture"]["fps"], (w, h))
                recorder.submit(frame.image, frame.timestamp_ms)
            with timer.stage("recognize"):
                result = recognizer.predict(frame.image, frame.frame_id, frame.timestamp_ms)
            with timer.stage("decision"):
                events = decision.update(result)
            with timer.stage("send"):
                sender.send_pose(result)
                for ev in events:
                    sender.send_strike(ev)
                for side in getattr(decision, "lost_hands", []):
                    sender.send_hand_lost(result.timestamp_ms, side)
                if video:  # after pose, so the background frame matches the hand pose
                    video.submit(frame.image, frame.frame_id, frame.timestamp_ms)
            if debug_sender is not None:
                try:
                    debug_sender.send_strike_debug(decision.strike_debug_snapshot(result.timestamp_ms))
                except OSError:
                    pass  # Diagnostics are optional; a dropped debug packet never interrupts the game.
            timer.add("since_capture", time.time_ns() / 1e6 - frame.timestamp_ms)
    except KeyboardInterrupt:
        pass
    finally:
        camera.stop()
        recognizer.close()
        sender.close()
        if debug_sender is not None:
            debug_sender.close()
        if video:
            video.close()
        if recorder:
            recorder.close()
        print(timer.summary())


if __name__ == "__main__":
    main()
