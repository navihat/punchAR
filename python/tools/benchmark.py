"""Benchmark the pipeline on recorded videos (not live webcam) -> p50/p95/p99, FPS, CPU%, RAM.

Usage (from python/):
    python -m tools.benchmark data/videos/clip.mp4 [more.mp4 ...]
    python -m tools.benchmark data/videos/clip.mp4 --full --label baseline
Weak-device simulation (1 core):
    taskset -c 0 python -m tools.benchmark data/videos/clip.mp4 --full --label baseline_1core

Videos from `python -m punchar.main --record data/videos/clip` come with clip.ts.txt (real frame timing)
and are already mirrored: pass --no-mirror.

Modes:
  default  recognize + decision. Use it to compare techniques (same video, same code path).
  --full   also the sending stage of main.py: pose JSON over UDP and the JPEG background
           (sent to the configured ports, nobody needs to listen). Use it for the pipeline FPS.

What the numbers mean:
  fps_throughput  frames / wall time, frames processed back to back (maximum the Python side can do;
                  live capture is capped by the camera, usually 30 FPS).
  cpu_pct         process CPU time / wall time; 100 = one full core, can exceed 100 with threads.
  rss_mb          peak resident memory of this process.
  Latency columns cover the first `--warmup` frames excluded.
Results are also written to results/benchmark_<label>_<video>.json (results/ is git-ignored).
"""
import argparse
import json
import time
from pathlib import Path

import cv2
import numpy as np
import psutil

from punchar.config import load_config
from punchar.decision import DecisionLogic
from punchar.metrics import StageTimer
from punchar.paths import CONFIG_PATH, RESULTS_DIR
from punchar.recognizer import create_from_config
from punchar.transport import FrameSender, UdpSender


def run_video(video: Path, cfg: dict, full: bool, mirror: bool, warmup: int, max_frames: int | None):
    cap = cv2.VideoCapture(str(video))
    if not cap.isOpened():
        raise SystemExit(f"Cannot open {video}")
    fps = cap.get(cv2.CAP_PROP_FPS) or 30
    ts_path = video.with_suffix(".ts.txt")  # written by `main.py --record`: real capture times
    stamps = [int(x) for x in ts_path.read_text().split()] if ts_path.exists() else None
    recognizer = create_from_config(cfg)
    recognizer.load()
    decision = DecisionLogic(cfg["decision"])
    timer = StageTimer()
    sender = frame_sender = None
    if full:
        sender = UdpSender(**cfg["transport"])
        vcfg = dict(cfg.get("video", {}))
        vcfg.pop("enabled", None)
        frame_sender = FrameSender(timer=timer, **vcfg)

    proc = psutil.Process()
    strikes = 0
    frame_id = 0
    measured = 0
    cpu0 = wall0 = None
    peak_rss = 0
    while max_frames is None or frame_id < max_frames:
        t_frame = time.perf_counter()
        with timer.stage("capture"):  # decode + the mirror flip camera.py would do
            ok, img = cap.read()
            if ok and mirror:
                img = cv2.flip(img, 1)
        if not ok:
            break
        # video time (real capture times if recorded by main.py), so decisions are reproducible
        ts = stamps[frame_id] - stamps[0] if stamps and frame_id < len(stamps) else int(frame_id * 1000 / fps)
        with timer.stage("recognize"):
            result = recognizer.predict(img, frame_id, ts)
        with timer.stage("decision"):
            events = decision.update(result)
        strikes += len(events)
        if full:
            with timer.stage("send"):
                sender.send_pose(result)
                for ev in events:
                    sender.send_strike(ev)
                frame_sender.submit(img, frame_id, ts)
        timer.add("frame_total", (time.perf_counter() - t_frame) * 1000)

        frame_id += 1
        if frame_id == warmup:  # start the clocks after warm-up
            t = proc.cpu_times()
            cpu0, wall0 = t.user + t.system, time.perf_counter()
            timer.drop_first(warmup)
        elif frame_id > warmup:
            measured += 1
            if measured % 30 == 0:
                peak_rss = max(peak_rss, proc.memory_info().rss)
    wall = time.perf_counter() - wall0 if wall0 else 0.0
    t = proc.cpu_times()
    cpu = (t.user + t.system) - cpu0 if cpu0 is not None else 0.0
    peak_rss = max(peak_rss, proc.memory_info().rss)

    if frame_sender:
        frame_sender.close()
        sender.close()
    recognizer.close()
    cap.release()

    if measured == 0:
        raise SystemExit(f"{video}: only {frame_id} frames, need more than --warmup ({warmup})")
    return {
        "video": str(video),
        "mode": "full" if full else "core",
        "frames": frame_id,
        "measured_frames": measured,
        "strike_events": strikes,
        "fps_throughput": round(measured / wall, 2),
        "cpu_pct": round(100 * cpu / wall, 1),
        "rss_mb": round(peak_rss / 2**20, 1),
        "stages_ms": timer.stats(),
    }, timer


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("videos", nargs="+", type=Path)
    parser.add_argument("--config", default=CONFIG_PATH)
    parser.add_argument("--full", action="store_true", help="also encode/send pose and background (UDP)")
    parser.add_argument("--no-mirror", action="store_true", help="video is already mirrored")
    parser.add_argument("--warmup", type=int, default=30, help="frames excluded from statistics")
    parser.add_argument("--max-frames", type=int, default=None)
    parser.add_argument("--label", default="run", help="name of this run, used in the output file name")
    parser.add_argument("--out", type=Path, default=RESULTS_DIR)
    args = parser.parse_args()
    cfg = load_config(args.config)
    mirror = cfg["capture"].get("mirror", True) and not args.no_mirror
    args.out.mkdir(parents=True, exist_ok=True)

    for video in args.videos:
        res, timer = run_video(video, cfg, args.full, mirror, args.warmup, args.max_frames)
        res["label"] = args.label
        res["logical_cpus"] = len(psutil.Process().cpu_affinity())
        path = args.out / f"benchmark_{args.label}_{video.stem}.json"
        path.write_text(json.dumps(res, indent=2))
        print(f"== {video} [{res['mode']}] {res['measured_frames']} frames, "
              f"{res['strike_events']} strikes, {res['logical_cpus']} cpu(s) allowed")
        print(f"fps {res['fps_throughput']}   cpu {res['cpu_pct']}%   rss {res['rss_mb']} MB")
        print(f"{timer.summary()}\n-> {path}\n")


if __name__ == "__main__":
    main()
