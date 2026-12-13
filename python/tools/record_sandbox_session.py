"""Record timed Sandbox_Duy trials from the live pipeline's UDP output."""

import argparse
import csv
import json
import re
import select
import socket
import struct
import time
import tomllib
from collections import Counter
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from datetime import datetime
from pathlib import Path
from threading import Event, Lock

from punchar.paths import CONFIG_PATH, RESULTS_DIR


LOOPBACK = "127.0.0.1"
VIDEO_HEADER = struct.Struct("<iq")
GESTURES = {
    "PUNCH_STRAIGHT": "Nam tay, dam nhanh ve phia webcam roi thu tay ve.",
    "BLOCK": "Nam ca hai tay va giu yen dong thoi mot nhip, sau do tha long.",
    "OPEN_PALM": "Xoe long ban tay, day ve phia webcam roi thu tay ve.",
}
COUNTDOWN_SECONDS = 3
TRIAL_SECONDS = 3
NEUTRAL_SECONDS = 8
TRIAL_FIELDS = (
    "trial_id", "hand", "kind", "start_ms", "end_ms", "status",
    "expected_strikes", "matching_strikes", "other_strikes", "pose_frames", "video_frames", "note",
)


def epoch_ms():
    return time.time_ns() // 1_000_000


def make_trials(repetitions):
    cases = [(hand, "PUNCH_STRAIGHT", 1) for hand in ("Left", "Right") for _ in range(repetitions)]
    cases += [("Both", "BLOCK", 2)] * repetitions
    cases += [(hand, "OPEN_PALM", 1) for hand in ("Left", "Right") for _ in range(repetitions)]
    cases += [("Both", "BLOCK", 2), ("Left", "BLOCK", 0), ("Right", "BLOCK", 0), ("", "NO_STRIKE", 0)]
    return [dict(trial_id=i, hand=hand, kind=kind, expected_strikes=expected, status="pending")
            for i, (hand, kind, expected) in enumerate(cases, 1)]


def count_matching_strikes(trial, strikes):
    if trial["expected_strikes"] == 0:
        return 0
    kind = trial["kind"]
    hand = trial["hand"]
    if hand != "Both":
        return sum(event.get("hand") == hand and event.get("kind") == kind for event in strikes)

    # Both packets must come from the same source frame.
    by_frame = Counter((event["t"], event.get("hand")) for event in strikes if event.get("kind") == kind)
    return 2 * sum(min(count, by_frame[timestamp, "Right"])
                   for (timestamp, side), count in by_frame.items() if side == "Left")


def write_trials(path, trials):
    temporary = path.with_suffix(".tmp")
    with temporary.open("w", newline="", encoding="utf-8-sig") as stream:
        writer = csv.DictWriter(stream, fieldnames=TRIAL_FIELDS)
        writer.writeheader()
        writer.writerows(trials)
    temporary.replace(path)


def relay_port(source, section, port):
    pattern = rf"(?m)(^\[{section}\][^\n]*\n[^\[]*?^port[ \t]*=[ \t]*)\d+"
    updated, count = re.subn(pattern, lambda match: f"{match[1]}{port}", source, count=1)
    if count != 1:
        raise ValueError(f"Cannot find an explicit port in [{section}] in {CONFIG_PATH}")
    return updated


class SessionRecorder:
    def __init__(self, stack, directory, source, config, save_samples):
        self.directory = directory
        self.lock = Lock()
        self.stop = Event()
        self.active = None
        self.strikes = []
        self.pose_count = 0
        self.video_count = 0
        self.inputs = {}
        self.strike_log = stack.enter_context((directory / "strikes.jsonl").open("w", encoding="utf-8", buffering=1))
        self.sender = stack.enter_context(socket.socket(socket.AF_INET, socket.SOCK_DGRAM))
        self.pose_log = None
        self.frame_index = None
        if save_samples:
            (directory / "frames").mkdir()
            self.pose_log = stack.enter_context((directory / "poses.jsonl").open("w", encoding="utf-8", buffering=1))
            stream = stack.enter_context((directory / "frames.csv").open("w", newline="", encoding="utf-8", buffering=1))
            self.frame_index = csv.writer(stream)
            self.frame_index.writerow(("trial_id", "frame", "t_ms", "path"))

        for section in ("transport", "video"):
            channel = config[section]
            if channel["host"] != LOOPBACK:
                raise ValueError(f"[{section}] must use {LOOPBACK} for a local Sandbox session")
            listener = stack.enter_context(socket.socket(socket.AF_INET, socket.SOCK_DGRAM))
            listener.bind((LOOPBACK, 0))
            self.inputs[listener] = (section, (LOOPBACK, channel["port"]))
            source = relay_port(source, section, listener.getsockname()[1])

        self.pipeline_config = directory / "pipeline.toml"
        self.pipeline_config.write_text(source, encoding="utf-8")

    def run(self):
        while not self.stop.is_set():
            ready, _, _ = select.select(list(self.inputs), [], [], 0.1)
            for listener in ready:
                packet, _ = listener.recvfrom(65535)
                section, destination = self.inputs[listener]
                self.sender.sendto(packet, destination)
                with self.lock:
                    if section == "transport":
                        self.record_message(packet)
                    else:
                        self.record_frame(packet)

    def trial_id_at(self, timestamp):
        if self.active is not None and timestamp >= self.active["start_ms"]:
            return self.active["trial_id"]
        return None

    def record_message(self, packet):
        try:
            message = json.loads(packet)
        except (ValueError, UnicodeError):
            return
        if not isinstance(message, dict) or not isinstance(message.get("t"), int):
            return
        trial_id = self.trial_id_at(message["t"])
        if message.get("type") == "strike":
            self.strike_log.write(json.dumps({**message, "trial_id": trial_id}) + "\n")
            if trial_id is not None:
                self.strikes.append(message)
        elif message.get("type") == "pose":
            self.pose_count += 1
            if trial_id is not None:
                self.active["pose_frames"] += 1
                if self.pose_log is not None:
                    self.pose_log.write(json.dumps({**message, "trial_id": trial_id}) + "\n")

    def record_frame(self, packet):
        if len(packet) <= VIDEO_HEADER.size:
            return
        self.video_count += 1
        if self.active is None:
            return
        frame, timestamp = VIDEO_HEADER.unpack_from(packet)
        trial_id = self.trial_id_at(timestamp)
        if trial_id is None:
            return
        self.active["video_frames"] += 1
        if self.frame_index is not None:
            path = Path("frames") / f"{trial_id:03d}_{timestamp}_{frame}.jpg"
            (self.directory / path).write_bytes(packet[VIDEO_HEADER.size:])
            self.frame_index.writerow((trial_id, frame, timestamp, path.as_posix()))

    def start_trial(self, trial):
        with self.lock:
            trial.update(start_ms=epoch_ms(), status="recording", pose_frames=0, video_frames=0)
            self.active = trial
            self.strikes.clear()

    def finish_trial(self, interrupted=False):
        with self.lock:
            trial, self.active = self.active, None
            trial["end_ms"] = epoch_ms()
            matching = count_matching_strikes(trial, self.strikes)
            other = len(self.strikes) - matching
            trial.update(matching_strikes=matching, other_strikes=other)
            if interrupted:
                trial["status"] = "interrupted"
            elif not trial["pose_frames"] or not trial["video_frames"]:
                trial["status"] = "no_data"
            elif matching == trial["expected_strikes"] and other == 0:
                trial["status"] = "pass"
            else:
                trial["status"] = "review"
            return list(self.strikes)


def run_trials(recorder, worker, trials):
    table = recorder.directory / "trials.csv"
    write_trials(table, trials)
    while True:
        command = input("Bat Play trong Sandbox_Duy. Enter kiem tra ket noi, q ket thuc: ")
        if worker.done():
            worker.result()
        if command.strip().lower() == "q":
            return
        with recorder.lock:
            pose_count, video_count = recorder.pose_count, recorder.video_count
        print(f"Da nhan {pose_count} pose, {video_count} frame webcam.")
        if pose_count and video_count:
            break
        print("Chua du du lieu. Giu nguyen terminal nay va kiem tra terminal chay punchar.main.")
        print(f'Lenh pipeline phai co --config "{recorder.pipeline_config}".')
        print("Neu pipeline cu dang chay voi cong mac dinh 5005/5006, dung no bang Ctrl+C roi chay lai lenh cua phien.")

    print("Da ket noi. Cac luot chay tu dong. Nhan Ctrl+C de dung va luu ket qua.")
    for trial in trials:
        if worker.done():
            worker.result()
        kind = trial["kind"]
        hand = {"Left": "Tay trai", "Right": "Tay phai", "Both": "Ca hai tay"}.get(trial["hand"], "")
        case = f"{hand} {kind}".strip()
        duration = TRIAL_SECONDS
        if kind == "NO_STRIKE":
            instruction = "Di chuyen nhe hoac xoe tay tai cho, khong chu y danh."
            duration = NEUTRAL_SECONDS
        elif kind == "BLOCK" and trial["expected_strikes"] == 0:
            instruction = "Chi nam tay duoc chi dinh khoang 1 giay; tay kia tha long. Khong duoc phat BLOCK."
        elif trial is trials[-4]:
            instruction = "Nam ca hai tay dong thoi va giu khoang 1 giay de kiem tra phat lap."
        else:
            instruction = GESTURES[kind]
        print(f"\n[{trial['trial_id']:02d}/{len(trials)}] {case}. {instruction}")
        print("Tha long tay trong khi dem nguoc.")
        for remaining in range(COUNTDOWN_SECONDS, 0, -1):
            print(f"{remaining}...", flush=True)
            time.sleep(1)

        try:
            recorder.start_trial(trial)
            print(f"DANG GHI ({duration} giay) - {instruction}", flush=True)
            time.sleep(duration)
        except KeyboardInterrupt:
            if recorder.active is not None:
                recorder.finish_trial(interrupted=True)
                write_trials(table, trials)
            raise
        events = recorder.finish_trial()
        write_trials(table, trials)
        if worker.done():
            worker.result()
        labels = ", ".join(f"{event.get('hand')} {event.get('kind')}" for event in events)
        print(f"HET LUOT - {trial['status']}: {labels or 'khong co strike'}")
        if trial["status"] == "no_data":
            print("Mat luong pose hoac webcam trong luot ghi. Kiem tra pipeline truoc khi chay phien tiep theo.")
            break


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repetitions", type=int, default=5, help="Trials per gesture/hand combination (default: 5)")
    parser.add_argument("--save-samples", action="store_true", help="Save pose packets and webcam JPEGs during each trial")
    parser.add_argument("--output", type=Path, help="New session directory (defaults to results/sandbox-duy-<timestamp>)")
    args = parser.parse_args()
    if args.repetitions < 1:
        parser.error("--repetitions must be at least 1")

    directory = (args.output or RESULTS_DIR / datetime.now().strftime("sandbox-duy-%Y%m%d-%H%M%S-%f")).resolve()
    source = CONFIG_PATH.read_text(encoding="utf-8")
    config = tomllib.loads(source)
    if not config.get("video", {}).get("enabled"):
        parser.error(f"Enable [video] in {CONFIG_PATH} before recording a Sandbox session")
    try:
        directory.mkdir(parents=True, exist_ok=False)
        with ExitStack() as stack:
            recorder = SessionRecorder(stack, directory, source, config, args.save_samples)
            print("Mo terminal Python thu hai tai thu muc python/ va chay:")
            print(f'.\\.venv\\Scripts\\python.exe -m punchar.main --config "{recorder.pipeline_config}" --debug-hud')
            print("Cong phien: " + ", ".join(f"{section}={listener.getsockname()[1]}"
                                             for listener, (section, _) in recorder.inputs.items()))
            with ThreadPoolExecutor(max_workers=1) as executor:
                worker = executor.submit(recorder.run)
                try:
                    run_trials(recorder, worker, make_trials(args.repetitions))
                finally:
                    recorder.stop.set()
                    worker.result()
    except (KeyboardInterrupt, EOFError):
        print("Da dung phien ghi.")
    except (OSError, ValueError) as exc:
        parser.exit(1, f"Loi ghi phien: {exc}\n")
    print(f"Ket qua: {directory}")


if __name__ == "__main__":
    main()
