"""Score individual gesture labels against a Sandbox recording's strike packets."""

import argparse
import csv
import json
from collections import Counter, defaultdict
from dataclasses import dataclass
from datetime import datetime
from pathlib import Path

from punchar.paths import RESULTS_DIR


KINDS = {"PUNCH_STRAIGHT", "OPEN_PALM", "BLOCK"}
SIDES = {"Left", "Right"}
LABEL_FIELDS = ("clip_id", "hand", "kind", "ref_ms", "start_ms", "end_ms")
OUTCOMES = ("correct", "missed", "wrong_hand", "wrong_kind", "wrong_both", "extra")
SUMMARY_FIELDS = ("hand", "kind", "labels", *OUTCOMES, "false_activations", "negative_seconds", "false_per_min")
DETAIL_FIELDS = ("clip_id", "outcome", "expected_ms", "expected_hand", "expected_kind", "predicted_ms",
                 "predicted_hand", "predicted_kind", "delta_ms", "false_activation")


@dataclass(frozen=True)
class Strike:
    t_ms: int
    hand: str
    kind: str

    @property
    def signature(self) -> tuple[str, str]:
        return self.hand, self.kind


def csv_rows(path: Path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        yield from csv.DictReader(stream)


def write_csv(path: Path, fields, rows) -> None:
    with path.open("x", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=fields)
        writer.writeheader()
        writer.writerows(rows)


def completed_trials(session: Path) -> dict:
    trials = {row["trial_id"]: row for row in csv_rows(session / "trials.csv") if row["status"] in {"pass", "review"}}
    if not trials:
        raise ValueError("The session has no completed trials with data.")
    return trials


def trial_duration(trial: dict) -> int:
    return int(trial["end_ms"]) - int(trial["start_ms"])


def label_template(trials: dict):
    for clip_id, trial in trials.items():
        if trial["kind"] == "NO_STRIKE":
            yield {"clip_id": clip_id, "kind": "NO_STRIKE", "start_ms": 0, "end_ms": trial_duration(trial)}
        elif int(trial["expected_strikes"]) > 0 and (trial["kind"] != "BLOCK" or trial["hand"] == "Both"):
            yield {"clip_id": clip_id, "hand": trial["hand"], "kind": trial["kind"]}


def read_labels(path: Path, trials: dict) -> tuple[dict[str, list[Strike]], dict[str, list[tuple[int, int]]]]:
    labels = defaultdict(list)
    windows = defaultdict(list)
    for line, row in enumerate(csv_rows(path), 2):
        try:
            clip_id = row["clip_id"].strip()
            kind = row["kind"].strip().upper()
            if clip_id not in trials:
                raise ValueError(f"unknown or incomplete clip_id {clip_id!r}")
            duration = trial_duration(trials[clip_id])
            if kind == "NO_STRIKE":
                start, end = int(row["start_ms"]), int(row["end_ms"])
                if not 0 <= start < end <= duration:
                    raise ValueError(f"negative interval must fit inside 0–{duration} ms")
                windows[clip_id].append((start, end))
                continue
            hand = row["hand"].strip().title()
            if kind not in KINDS or hand not in ({"Both"} if kind == "BLOCK" else SIDES):
                raise ValueError("expected Left/Right for PUNCH_STRAIGHT or OPEN_PALM, Both for BLOCK")
            ref_ms = row["ref_ms"].strip()
            if not ref_ms:
                raise ValueError("fill ref_ms from the recorded frames before scoring")
            timestamp = int(ref_ms)
            if not 0 <= timestamp <= duration:
                raise ValueError(f"ref_ms must fit inside 0–{duration} ms")
            labels[clip_id].append(Strike(timestamp, hand, kind))
        except (KeyError, AttributeError, TypeError, ValueError) as error:
            raise ValueError(f"{path}:{line}: {error}") from error

    if not labels and not windows:
        raise ValueError("Add at least one strike label or NO_STRIKE interval.")
    for clip_id, intervals in windows.items():
        merged: list[tuple[int, int]] = []
        for start, end in sorted(intervals):
            if merged and start <= merged[-1][1]:
                previous_start, previous_end = merged.pop()
                merged.append((previous_start, max(previous_end, end)))
            else:
                merged.append((start, end))
        windows[clip_id] = merged
        if any(start <= event.t_ms < end for event in labels.get(clip_id, []) for start, end in merged):
            raise ValueError(f"{path}: clip {clip_id} has a positive label inside a NO_STRIKE interval")
    return labels, windows


def read_predictions(session: Path, trials: dict, clips: set[str]) -> tuple[dict[str, list[Strike]], int]:
    predictions = defaultdict(list)
    ignored = 0
    path = session / "strikes.jsonl"
    with path.open(encoding="utf-8-sig") as stream:
        for line, raw in enumerate(stream, 1):
            if not raw.strip():
                continue
            try:
                packet = json.loads(raw)
                clip_id = str(packet["trial_id"])
                if clip_id not in clips:
                    ignored += 1
                    continue
                hand, kind, timestamp = packet["hand"], packet["kind"], packet["t"]
                if packet["type"] != "strike" or hand not in SIDES or kind not in KINDS or type(timestamp) is not int:
                    raise ValueError("invalid strike packet")
                elapsed = timestamp - int(trials[clip_id]["start_ms"])
                if not 0 <= elapsed <= trial_duration(trials[clip_id]):
                    raise ValueError(f"strike timestamp is outside clip {clip_id}")
                predictions[clip_id].append(Strike(elapsed, hand, kind))
            except (KeyError, TypeError, ValueError) as error:
                raise ValueError(f"{path}:{line}: {error}") from error
    return predictions, ignored


def combine_blocks(packets: list[Strike]) -> list[Strike]:
    strikes = [event for event in packets if event.kind != "BLOCK"]
    blocks = Counter((event.t_ms, event.hand) for event in packets if event.kind == "BLOCK")
    for timestamp in sorted({stamp for stamp, _ in blocks}):
        pairs = min(blocks[timestamp, "Left"], blocks[timestamp, "Right"])
        strikes.extend([Strike(timestamp, "Both", "BLOCK")] * pairs)
        for side in ("Left", "Right"):
            strikes.extend([Strike(timestamp, side, "BLOCK")] * (blocks[timestamp, side] - pairs))
    return sorted(strikes, key=lambda event: event.t_ms)


def align_times(expected: list[Strike], observed: list[Strike], left: list[int], right: list[int],
                tolerance_ms: int) -> list[tuple[int, int]]:
    """Match in chronological order, maximizing pairs and then minimizing timestamp error."""
    n, m = len(left), len(right)
    scores = [[(0, 0)] * (m + 1) for _ in range(n + 1)]
    steps = [bytearray(m) for _ in left]
    for i in range(n - 1, -1, -1):
        for j in range(m - 1, -1, -1):
            best, step = scores[i + 1][j], 1
            if scores[i][j + 1] > best:
                best, step = scores[i][j + 1], 2
            error = abs(expected[left[i]].t_ms - observed[right[j]].t_ms)
            if error <= tolerance_ms:
                count, cost = scores[i + 1][j + 1]
                if (count + 1, cost - error) >= best:
                    best, step = (count + 1, cost - error), 3
            scores[i][j], steps[i][j] = best, step

    pairs = []
    i = j = 0
    while i < n and j < m:
        step = steps[i][j]
        if step == 3:
            pairs.append((left[i], right[j]))
        if step != 2:
            i += 1
        if step != 1:
            j += 1
    return pairs


def score_clip(expected: list[Strike], packets: list[Strike], windows: list[tuple[int, int]], tolerance_ms: int):
    expected = sorted(expected, key=lambda event: event.t_ms)
    observed = []
    for event in combine_blocks(packets):
        if any(start <= event.t_ms < end for start, end in windows):
            yield "extra", None, event, True
        else:
            observed.append(event)

    pending, free = set(range(len(expected))), set(range(len(observed)))
    signatures = {event.signature for event in expected}
    for signature in sorted(signatures):
        left = [i for i, event in enumerate(expected) if event.signature == signature]
        right = [j for j, event in enumerate(observed) if event.signature == signature]
        for i, j in align_times(expected, observed, left, right, tolerance_ms):
            pending.remove(i)
            free.remove(j)
            yield "correct", expected[i], observed[j], False

    for i, j in align_times(expected, observed, sorted(pending), sorted(free), tolerance_ms):
        pending.remove(i)
        free.remove(j)
        label, prediction = expected[i], observed[j]
        if label.hand == prediction.hand:
            outcome = "wrong_kind"
        elif label.kind == prediction.kind:
            outcome = "wrong_hand"
        else:
            outcome = "wrong_both"
        yield outcome, label, prediction, False
    for i in sorted(pending):
        yield "missed", expected[i], None, False
    for j in sorted(free):
        yield "extra", None, observed[j], False


def summarize(labels: dict, windows: dict, predictions: dict, tolerance_ms: int):
    totals = Counter()
    groups = defaultdict(Counter)
    details = []
    for clip_id in sorted(labels.keys() | windows.keys(), key=int):
        for outcome, label, prediction, false in score_clip(labels.get(clip_id, []), predictions.get(clip_id, []),
                                                            windows.get(clip_id, []), tolerance_ms):
            event = label or prediction
            for counts in (totals, groups[event.signature]):
                counts[outcome] += 1
                counts["labels"] += label is not None
                counts["false_activations"] += false
            details.append({"clip_id": clip_id, "outcome": outcome,
                            "expected_ms": label.t_ms if label else "", "expected_hand": label.hand if label else "",
                            "expected_kind": label.kind if label else "",
                            "predicted_ms": prediction.t_ms if prediction else "",
                            "predicted_hand": prediction.hand if prediction else "",
                            "predicted_kind": prediction.kind if prediction else "",
                            "delta_ms": prediction.t_ms - label.t_ms if label and prediction else "",
                            "false_activation": int(false)})
    duration_ms = sum(end - start for intervals in windows.values() for start, end in intervals)
    summary = []
    for (hand, kind), counts in [(('All', 'All'), totals), *sorted(groups.items())]:
        summary.append({"hand": hand, "kind": kind, **{key: counts[key] for key in ("labels", *OUTCOMES, "false_activations")},
                        "negative_seconds": duration_ms / 1000,
                        "false_per_min": round(counts["false_activations"] * 60000 / duration_ms, 3) if duration_ms else ""})
    return summary, details


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--session", type=Path, required=True, help="Directory containing trials.csv and strikes.jsonl")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--template", type=Path, help="Create an editable label CSV with blank ref_ms for each planned strike")
    mode.add_argument("--labels", type=Path, help="CSV of reviewed strike labels and NO_STRIKE windows")
    parser.add_argument("--tolerance-ms", type=int, default=150, help="Match within ±N ms (default: 150)")
    parser.add_argument("--output", type=Path, help="New report directory (defaults to results/strike-eval-<timestamp>)")
    args = parser.parse_args()
    if args.tolerance_ms < 0:
        parser.error("--tolerance-ms must be non-negative")
    try:
        trials = completed_trials(args.session)
        if args.template:
            args.template.parent.mkdir(parents=True, exist_ok=True)
            write_csv(args.template, LABEL_FIELDS, label_template(trials))
            print(f"Label template: {args.template.resolve()}")
            return

        labels, windows = read_labels(args.labels, trials)
        predictions, ignored = read_predictions(args.session, trials, labels.keys() | windows.keys())
        summary, details = summarize(labels, windows, predictions, args.tolerance_ms)
        output = args.output or RESULTS_DIR / datetime.now().strftime("strike-eval-%Y%m%d-%H%M%S-%f")
        output.mkdir(parents=True, exist_ok=False)
        write_csv(output / "summary.csv", SUMMARY_FIELDS, summary)
        write_csv(output / "details.csv", DETAIL_FIELDS, details)
        totals = summary[0]
        rate = totals["false_per_min"] if totals["false_per_min"] != "" else "N/A"
        report = (f"Session: {args.session.resolve()}\nLabels: {args.labels.resolve()}\n"
                  f"Tolerance: ±{args.tolerance_ms} ms\nUnscored raw packets: {ignored}\n"
                  f"Labels: {totals['labels']}\n" + "\n".join(f"{key}: {totals[key]}" for key in OUTCOMES)
                  + f"\nFalse activations: {totals['false_activations']} in {totals['negative_seconds']:g} s\n"
                  f"False activations/min: {rate}\n")
        (output / "report.txt").write_text(report, encoding="utf-8")
        print(f"{report}Report: {output.resolve()}")
    except (OSError, ValueError, KeyError) as error:
        parser.exit(1, f"Cannot score strikes: {error}\n")


if __name__ == "__main__":
    main()
