"""Run a `main.py --record` clip through the pipeline offline, as a session for tools/eval_strikes.py.

Landmarks are cached in <out>/frames.jsonl, so later runs only repeat the decision logic (seconds, no MediaPipe).
Use --refresh after changing [recognizer] settings.
--overlay also writes <out>/overlay.mp4: the clip with the hand skeleton, MediaPipe labels and decision state drawn
on it. Its clock is in ms from the start of the clip, the same unit as ref_ms in labels.csv.

Usage (from python/):
    python -m tools.replay_clip data/videos/clip1.avi --out ../results/clip1 --overlay
    python -m tools.eval_strikes --session ../results/clip1 --labels ../results/clip1/labels.csv
"""
import argparse
import csv
import json
from collections import Counter
from dataclasses import asdict
from pathlib import Path

import cv2

from punchar.config import load_config
from punchar.decision import DecisionLogic
from punchar.paths import CONFIG_PATH
from punchar.recognizer import ReplayRecognizer, create_from_config
from punchar.recognizer.mediapipe_recognizer import HAND_CONNECTIONS

OVERLAY_FPS = 30
PANEL_HEIGHT = 230
BANNER_MS = 400
COLORS = {"Left": (255, 180, 60), "Right": (80, 160, 255)}  # BGR
WHITE, GREY, GREEN, RED = (255, 255, 255), (150, 150, 150), (90, 220, 90), (70, 70, 255)
STATES = {"ready": ("READY", GREEN), "returning": ("WAIT FOR RETURN", RED), "holding": ("HOLD AT RETURN", RED),
          "cooldown": ("COOLDOWN", RED), "lost": ("HAND LOST", GREY)}


def put(image, text, x, y, color=WHITE, scale=0.6, thick=1):
    cv2.putText(image, text, (int(x), int(y)), cv2.FONT_HERSHEY_SIMPLEX, scale, color, thick, cv2.LINE_AA)


def draw_overlay(image, result, elapsed_ms, debug, recent):
    """Return the frame with skeletons, plus a panel below it with one column per hand."""
    height, width = image.shape[:2]
    canvas = cv2.copyMakeBorder(image, 0, PANEL_HEIGHT, 0, 0, cv2.BORDER_CONSTANT, value=(25, 25, 25))
    for hand in result.hands:
        color = COLORS[hand.handedness]
        points = [(int(x * width), int(y * height)) for x, y, _ in hand.landmarks]
        for a, b in HAND_CONNECTIONS:
            cv2.line(canvas, points[a], points[b], color, 2, cv2.LINE_AA)
        for point in points:
            cv2.circle(canvas, point, 4, WHITE, -1)
        top = max(25, min(y for _, y in points) - 12)
        put(canvas, f"{hand.handedness}: {hand.shape} {hand.score:.2f}", min(x for x, _ in points), top, color, 0.7, 2)
    put(canvas, f"{elapsed_ms} ms  frame {result.frame_id}", 12, 32, (0, 255, 255), 0.9, 2)

    for column, side in enumerate(("Left", "Right")):
        x = 20 + column * width // 2
        hand = debug[side.lower()]
        state, state_color = STATES[hand["state"]]
        put(canvas, side.upper(), x, height + 30, COLORS[side], 0.8, 2)
        put(canvas, state, x + 100, height + 30, state_color, 0.8, 2)
        if hand["state"] in ("returning", "holding"):
            put(canvas, f"returned {hand['returned_fraction']:.0%} / {debug['return_fraction']:.0%}",
                x + 360, height + 30, state_color)
        elif hand["state"] == "cooldown":
            put(canvas, f"{hand['cooldown_ms']} ms", x + 360, height + 30, state_color)
        motion = hand["motion"]
        if motion:
            put(canvas, f"MediaPipe: {motion['shape']} {motion['score']:.2f} (min {motion['min_score']:.2f})"
                        f"   openness {motion['openness']:.2f}", x, height + 62)
            for row, kind in enumerate(("punch", "palm")):
                path, y = motion[kind], height + 98 + row * 42
                # The bar is full when the movement passes its threshold.
                put(canvas, kind, x, y)
                cv2.rectangle(canvas, (x + 65, y - 14), (x + 215, y + 2), GREY, 1)
                filled = int(150 * min(1.0, path["progress"]))
                cv2.rectangle(canvas, (x + 65, y - 14), (x + 65 + filled, y + 2),
                              GREEN if path["progress"] >= 1 else GREY, -1)
                detail = f"{path['metric']} {path['value']:.2f}/{path['limit']:.2f}  shape: {path['source']}"
                if path.get("confirm_wait_ms"):
                    detail += f"  confirm {path['confirm_wait_ms']} ms"
                put(canvas, detail, x + 228, y, scale=0.5)
        fired = [event for event in recent if event.hand == side]
        if fired:
            put(canvas, f"last strike: {fired[-1].kind}  {result.timestamp_ms - fired[-1].t} ms ago", x, height + 185)
            if result.timestamp_ms - fired[-1].t <= BANNER_MS:
                put(canvas, fired[-1].kind, x + 60, height - 30, COLORS[side], 1.5, 4)
    put(canvas, "punch/palm bar full = movement passes its threshold. shape: model | geometry | grace | none",
        20, height + 217, GREY, 0.5)
    return canvas


def cache_landmarks(video: Path, cfg: dict, path: Path) -> None:
    timestamps = [int(line) for line in video.with_suffix(".ts.txt").read_text().split()]
    cap = cv2.VideoCapture(str(video))
    recognizer = create_from_config(cfg)
    recognizer.load()
    tmp = path.with_suffix(".tmp")
    with tmp.open("w", encoding="utf-8") as stream:
        for frame_id, t_ms in enumerate(timestamps):
            ok, image = cap.read()
            if not ok:
                raise RuntimeError(f"{video}: only {frame_id} of {len(timestamps)} frames could be read")
            stream.write(json.dumps(asdict(recognizer.predict(image, frame_id, t_ms))) + "\n")
    recognizer.close()
    cap.release()
    tmp.replace(path)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("video", type=Path)
    parser.add_argument("--out", type=Path, required=True, help="Session directory")
    parser.add_argument("--config", default=CONFIG_PATH)
    parser.add_argument("--refresh", action="store_true", help="Run MediaPipe again instead of using the cache")
    parser.add_argument("--overlay", action="store_true", help="Write overlay.mp4 with recognition and decision state")
    args = parser.parse_args()

    cfg = load_config(args.config)
    args.out.mkdir(parents=True, exist_ok=True)
    frames = args.out / "frames.jsonl"
    if args.refresh or not frames.exists():
        cache_landmarks(args.video, cfg, frames)

    replay = ReplayRecognizer(frames)
    replay.load()
    decision = DecisionLogic(cfg["decision"], debug_hud=args.overlay)
    counts, times, recent = Counter(), [], []
    video = cv2.VideoCapture(str(args.video)) if args.overlay else None
    writer, canvas, written = None, None, 0
    with (args.out / "strikes.jsonl").open("w", encoding="utf-8") as stream:
        while (result := replay.predict()) is not None:
            times.append(result.timestamp_ms)
            events = decision.update(result)
            if video:
                ok, image = video.read()
                if not ok:
                    raise RuntimeError(f"{args.video}: cannot read frame {result.frame_id}")
                recent += events
                elapsed = result.timestamp_ms - times[0]
                # Capture intervals vary, so repeat the previous frame to keep the real speed.
                while writer and written * 1000 / OVERLAY_FPS < elapsed:
                    writer.write(canvas)
                    written += 1
                canvas = draw_overlay(image, result, elapsed, decision.strike_debug_snapshot(result.timestamp_ms), recent)
                if writer is None:
                    writer = cv2.VideoWriter(str(args.out / "overlay.mp4"), cv2.VideoWriter_fourcc(*"mp4v"),
                                             OVERLAY_FPS, canvas.shape[1::-1])
                    if not writer.isOpened():
                        raise RuntimeError("Cannot write overlay.mp4")
            for event in events:
                counts[event.hand, event.kind] += 1
                stream.write(json.dumps({"type": "strike", "trial_id": 1, **asdict(event)}) + "\n")

    if writer:
        writer.write(canvas)
        writer.release()
        video.release()
        print(f"Overlay: {(args.out / 'overlay.mp4').resolve()}")

    trial = {"trial_id": 1, "hand": "", "kind": "", "start_ms": times[0], "end_ms": times[-1],
             "status": "review", "expected_strikes": 0}
    with (args.out / "trials.csv").open("w", encoding="utf-8", newline="") as stream:
        table = csv.DictWriter(stream, fieldnames=trial)
        table.writeheader()
        table.writerow(trial)

    print(f"{len(times)} frames, {(times[-1] - times[0]) / 1000:.1f} s -> {args.out.resolve()}")
    for (hand, kind), count in sorted(counts.items()):
        print(f"  {hand:5} {kind:15} {count}")


if __name__ == "__main__":
    main()
