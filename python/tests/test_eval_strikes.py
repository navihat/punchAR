import csv
import json

import pytest

from tools.eval_strikes import Strike, combine_blocks, main, read_labels, score_clip


def test_exact_matching_maximizes_pairs_before_picking_nearest():
    labels = [Strike(100, "Left", "PUNCH_STRAIGHT"), Strike(200, "Left", "PUNCH_STRAIGHT")]
    events = [Strike(40, "Left", "PUNCH_STRAIGHT"), Strike(110, "Left", "PUNCH_STRAIGHT")]
    result = list(score_clip(labels, events, [], tolerance_ms=90))
    assert [(status, label.t_ms, event.t_ms) for status, label, event, _ in result] == [
        ("correct", 100, 40), ("correct", 200, 110),
    ]


def test_block_pairs_only_when_both_packets_have_the_same_timestamp():
    packets = [Strike(100, "Left", "BLOCK"), Strike(100, "Right", "BLOCK"),
               Strike(100, "Left", "BLOCK"), Strike(101, "Right", "BLOCK")]
    assert combine_blocks(packets) == [Strike(100, "Both", "BLOCK"), Strike(100, "Left", "BLOCK"),
                                      Strike(101, "Right", "BLOCK")]


def test_refuses_empty_reference_time(tmp_path):
    labels = tmp_path / "labels.csv"
    labels.write_text("clip_id,hand,kind,ref_ms\n1,Right,OPEN_PALM,\n", encoding="utf-8")
    with pytest.raises(ValueError, match="fill ref_ms"):
        read_labels(labels, {"1": {"start_ms": 0, "end_ms": 3000}})


def test_cli_outputs_errors_and_counts_negative_union(tmp_path, monkeypatch):
    (tmp_path / "trials.csv").write_text("trial_id,status,start_ms,end_ms\n1,review,10000,13500\n", encoding="utf-8")
    labels = tmp_path / "labels.csv"
    labels.write_text(
        "clip_id,hand,kind,ref_ms,start_ms,end_ms\n"
        "1,Right,PUNCH_STRAIGHT,100,,\n1,Left,OPEN_PALM,400,,\n1,Left,PUNCH_STRAIGHT,700,,\n"
        "1,Right,OPEN_PALM,1000,,\n1,Both,BLOCK,1300,,\n1,Left,OPEN_PALM,1700,,\n"
        "1,,NO_STRIKE,,2000,3000\n1,,NO_STRIKE,,2800,3500\n", encoding="utf-8"
    )
    events = [(102, "Right", "PUNCH_STRAIGHT"), (130, "Right", "PUNCH_STRAIGHT"),
              (400, "Right", "OPEN_PALM"), (707, "Left", "OPEN_PALM"), (1000, "Left", "PUNCH_STRAIGHT"),
              (1302, "Left", "BLOCK"), (1302, "Right", "BLOCK"), (2350, "Left", "OPEN_PALM"),
              (2850, "Left", "BLOCK"), (2850, "Right", "BLOCK")]
    (tmp_path / "strikes.jsonl").write_text("\n".join(
        json.dumps({"type": "strike", "trial_id": 1, "t": 10000 + t_ms, "hand": hand, "kind": kind})
        for t_ms, hand, kind in events
    ), encoding="utf-8")
    output = tmp_path / "report"
    monkeypatch.setattr("sys.argv", ["eval_strikes", "--session", str(tmp_path), "--labels", str(labels), "--output", str(output)])
    main()
    with (output / "summary.csv").open(encoding="utf-8-sig", newline="") as stream:
        total = next(csv.DictReader(stream))
    assert total == {"hand": "All", "kind": "All", "labels": "6", "correct": "2", "missed": "1",
                     "wrong_hand": "1", "wrong_kind": "1", "wrong_both": "1", "extra": "3",
                     "false_activations": "2", "negative_seconds": "1.5", "false_per_min": "80.0"}
    with (output / "details.csv").open(encoding="utf-8-sig", newline="") as stream:
        assert len(list(csv.DictReader(stream))) == 9
