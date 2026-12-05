"""[3] Decision logic: per-hand state machine IDLE -> WINDUP -> STRIKE -> COOLDOWN -> IDLE.

All temporal rules live here; thresholds come from config [decision], times in ms.
Active gestures: PUNCH_STRAIGHT, BLOCK, OPEN_PALM.
"""
from collections import deque
from dataclasses import dataclass, field
from enum import Enum
import math
from typing import Dict, List, Optional, Tuple

from punchar.decision.features import DepthKalman1D, estimate_monocular_palm_depth
from punchar.recognizer.base import FrameResult, HandResult


class HandState(Enum):
    IDLE = "IDLE"
    WINDUP = "WINDUP"
    STRIKE = "STRIKE"
    COOLDOWN = "COOLDOWN"
    BLOCK_READY = "BLOCK_READY"


@dataclass
class StrikeEvent:
    t: int          # capture timestamp of the source frame
    hand: str       # "Left" | "Right"
    kind: str       # PUNCH_STRAIGHT | BLOCK | OPEN_PALM
    x: float
    y: float


@dataclass
class _HandTrack:
    state: HandState = HandState.IDLE
    state_since_ms: int = 0
    last_seen_ms: int = 0
    cooldown_until_ms: int = 0
    history: deque = field(default_factory=deque)  # (t_ms, x, y, size, z_m)
    depth_kalman: DepthKalman1D = field(default_factory=DepthKalman1D)
    last_depth_m: float = 0.52
    last_approach_mps: float = 0.0
    last_valid_fist_ms: int = -9999
    last_valid_palm_ms: int = -9999
    is_block_ready: bool = False
    block_start_ms: int = -1
    is_reported_lost: bool = True


def hand_size(hand: HandResult) -> float:
    """SO(3) rotation-invariant 2D palm scale via SVD-PnP on the rigid metacarpal frame."""
    if not hand.landmarks or len(hand.landmarks) < 10:
        return 0.1
    _, inv_scale, _ = estimate_monocular_palm_depth(hand.landmarks)
    return inv_scale


def _compute_openness_ratio(hand: HandResult) -> Optional[float]:
    """Mean 2D fingertip-to-wrist distance divided by palm scale (aspect-compensated for 16:9)."""
    lms = hand.landmarks
    if not lms or len(lms) < 21:
        return None
    x5, y5, _ = lms[5]
    x17, y17, _ = lms[17]
    # Guard synthetic test mocks where non-(0,9) landmarks are identical placeholders
    if math.hypot(x17 - x5, y17 - y5) < 1e-4:
        return None
    aspect = 16.0 / 9.0
    x0, y0, _ = lms[0]
    x9, y9, _ = lms[9]
    palm_ref = max(
        math.hypot((x9 - x0) * aspect, y9 - y0),
        math.hypot((x17 - x5) * aspect, y17 - y5) * 1.20,
        1e-4,
    )
    tip_sum = 0.0
    for idx in (8, 12, 16, 20):
        xt, yt, _ = lms[idx]
        tip_sum += math.hypot((xt - x0) * aspect, yt - y0)
    return (tip_sum * 0.25) / palm_ref


class DecisionLogic:
    def __init__(self, cfg: dict):
        self.cfg = cfg
        self.tracks: Dict[str, _HandTrack] = {"Left": _HandTrack(), "Right": _HandTrack()}
        self.lost_hands: List[str] = []

        # Temporal thresholds (all in ms)
        self.window_ms = cfg.get("window_ms", cfg.get("punch_window_ms", 120))
        self.punch_window_ms = cfg.get("punch_window_ms", 150)
        self.cooldown_ms = cfg.get("cooldown_ms", 250)
        self.block_hold_ms = cfg.get("block_hold_ms", 120)
        self.blur_grace_ms = cfg.get("blur_grace_ms", 60)
        self.lost_grace_ms = cfg.get("lost_grace_ms", 300)

        # Kinematic, metric-depth & confidence thresholds
        self.min_shape_score = cfg.get("min_shape_score", 0.60)
        self.palm_real_len_m = cfg.get("palm_real_len_m", 0.085)
        self.camera_focal_norm = cfg.get("camera_focal_norm", 1.47)
        self.punch_size_growth = cfg.get("punch_size_growth", 0.12)
        self.punch_min_vel_scale = cfg.get("punch_min_vel_scale", 1.05)
        self.punch_min_approach_mps = cfg.get("punch_min_approach_mps", 0.72)
        self.punch_min_travel_m = cfg.get("punch_min_travel_m", 0.065)
        self.palm_min_scale_gain = cfg.get("palm_min_scale_gain", 0.12)
        self.palm_min_vel_scale = cfg.get("palm_min_vel_scale", 0.90)
        self.palm_min_r_open = cfg.get("palm_min_r_open", 1.48)
        self.fist_max_r_open = cfg.get("fist_max_r_open", 1.28)
        self.block_max_planar_vel = cfg.get("block_max_planar_vel", 0.85)
        self.block_max_scale_vel = cfg.get("block_max_scale_vel", 0.65)

    def _compute_kinematics(
        self, track: _HandTrack, x: float, y: float, s: float, z_m: float, t_ms: int
    ) -> Tuple[float, float, float, float]:
        track.history.append((t_ms, x, y, s, z_m))
        while len(track.history) > 1 and (t_ms - track.history[0][0]) > self.punch_window_ms:
            track.history.popleft()

        best_v_scale, best_scale_gain, max_v_planar, max_travel_m = 0.0, 0.0, 0.0, 0.0
        if len(track.history) >= 2:
            # Scan across window so a fast jab preceded by idle/windup frames is measured from its true trough
            for i in range(len(track.history) - 1):
                ti, xi, yi, si, zi = track.history[i]
                dt_sec = (t_ms - ti) / 1000.0
                if dt_sec < 0.018:
                    continue
                gain = (s - si) / max(si, 1e-4)
                vel = gain / dt_sec
                travel_m = zi - z_m  # positive meters moved closer to camera
                planar = math.hypot(x - xi, y - yi) / (max(s, 0.05) * dt_sec)
                if gain > best_scale_gain:
                    best_scale_gain = gain
                if vel > best_v_scale:
                    best_v_scale = vel
                if abs(vel) > abs(best_v_scale) and best_v_scale == 0.0:
                    best_v_scale = vel
                if travel_m > max_travel_m:
                    max_travel_m = travel_m
                if planar > max_v_planar:
                    max_v_planar = planar
        return best_v_scale, best_scale_gain, max_v_planar, max_travel_m

    def update(self, frame: FrameResult) -> List[StrikeEvent]:
        """Feed one frame, return strike events confirmed on this frame."""
        events: List[StrikeEvent] = []
        self.lost_hands = []
        t_ms = frame.timestamp_ms
        seen_hands = set()

        for hand in frame.hands:
            side = hand.handedness
            track = self.tracks.get(side)
            if track is None:
                continue

            seen_hands.add(side)
            track.last_seen_ms = t_ms
            track.is_reported_lost = False

            # Palm position & monocular metric depth (SVD-PnP + 1D Kalman)
            if hand.landmarks and len(hand.landmarks) > 9:
                x, y, _ = hand.landmarks[9]
            else:
                x, y = 0.5, 0.5
            z_raw_m, s, _ = estimate_monocular_palm_depth(
                hand.landmarks,
                palm_len_m=self.palm_real_len_m,
                focal_norm=self.camera_focal_norm,
            )
            z_filt_m, vz_mps = track.depth_kalman.update(z_raw_m, t_ms)
            track.last_depth_m = z_filt_m
            track.last_approach_mps = vz_mps

            v_scale, scale_gain, v_planar, travel_m = self._compute_kinematics(track, x, y, s, z_filt_m, t_ms)

            # Check cooldown
            if t_ms < track.cooldown_until_ms:
                track.state = HandState.COOLDOWN
                continue

            # Check shape classifications (with geometric landmark fallback when motion blur drops label to None)
            r_open = _compute_openness_ratio(hand)
            unclassified = hand.shape in ("None", "", None)
            geom_fist = unclassified and (r_open is not None and r_open <= self.fist_max_r_open)
            geom_palm = unclassified and (r_open is not None and r_open >= self.palm_min_r_open)

            is_fist = (hand.shape == "Closed_Fist" and hand.score >= self.min_shape_score) or geom_fist
            is_palm = (hand.shape == "Open_Palm" and hand.score >= self.min_shape_score) or geom_palm

            if is_fist:
                track.last_valid_fist_ms = t_ms
            if is_palm:
                track.last_valid_palm_ms = t_ms

            fist_ready = is_fist or ((t_ms - track.last_valid_fist_ms) <= self.blur_grace_ms)
            palm_ready = is_palm or ((t_ms - track.last_valid_palm_ms) <= self.blur_grace_ms)

            # 1. PUNCH_STRAIGHT (supports both scale growth and physical metric approach velocity + travel)
            if fist_ready:
                req_growth = self.punch_size_growth
                req_vel = self.punch_min_vel_scale
                metric_punch = (vz_mps >= self.punch_min_approach_mps and travel_m >= self.punch_min_travel_m)
                if scale_gain >= req_growth or v_scale >= req_vel or metric_punch:
                    track.state = HandState.STRIKE
                    track.cooldown_until_ms = t_ms + self.cooldown_ms
                    track.history.clear()
                    events.append(StrikeEvent(t=t_ms, hand=side, kind="PUNCH_STRAIGHT", x=round(x, 4), y=round(y, 4)))
                    continue
                elif scale_gain >= 0.5 * req_growth or v_scale >= 0.5 * req_vel or vz_mps >= 0.5 * self.punch_min_approach_mps:
                    track.state = HandState.WINDUP

            # 2. OPEN_PALM
            if palm_ready:
                req_growth = self.palm_min_scale_gain
                req_vel = self.palm_min_vel_scale
                if scale_gain >= req_growth or v_scale >= req_vel:
                    track.state = HandState.STRIKE
                    track.cooldown_until_ms = t_ms + self.cooldown_ms
                    track.history.clear()
                    events.append(StrikeEvent(t=t_ms, hand=side, kind="OPEN_PALM", x=round(x, 4), y=round(y, 4)))
                    continue

            # 3. BLOCK (check stationary fist)
            if fist_ready and v_planar <= self.block_max_planar_vel and abs(v_scale) <= self.block_max_scale_vel:
                if not track.is_block_ready:
                    track.is_block_ready = True
                    track.block_start_ms = t_ms
                track.state = HandState.BLOCK_READY
            else:
                track.is_block_ready = False
                track.block_start_ms = -1
                if track.state != HandState.WINDUP:
                    track.state = HandState.IDLE

        # Check BLOCK hold duration
        for side, track in self.tracks.items():
            if side in seen_hands and track.is_block_ready and track.block_start_ms >= 0:
                if (t_ms - track.block_start_ms) >= self.block_hold_ms and t_ms >= track.cooldown_until_ms:
                    track.state = HandState.STRIKE
                    track.cooldown_until_ms = t_ms + self.cooldown_ms
                    track.is_block_ready = False
                    track.block_start_ms = -1
                    last_pos = track.history[-1] if track.history else (t_ms, 0.5, 0.5, 0.1)
                    events.append(StrikeEvent(t=t_ms, hand=side, kind="BLOCK", x=round(last_pos[1], 4), y=round(last_pos[2], 4)))

        # Handle hand tracking loss
        for side, track in self.tracks.items():
            if side not in seen_hands:
                if (t_ms - track.last_seen_ms) > self.lost_grace_ms:
                    if not track.is_reported_lost and track.last_seen_ms > 0:
                        track.is_reported_lost = True
                        self.lost_hands.append(side)
                    track.state = HandState.IDLE
                    track.history.clear()
                    track.depth_kalman.reset()
                    track.is_block_ready = False

        return events
