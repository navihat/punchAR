"""[3] Decision logic: dynamic strikes per hand and a shared two-hand BLOCK.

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
    RECOVERY = "RECOVERY"
    BLOCK_READY = "BLOCK_READY"


@dataclass
class StrikeEvent:
    t: int          # capture timestamp of the source frame
    hand: str       # "Left" | "Right"
    kind: str       # PUNCH_STRAIGHT | BLOCK | OPEN_PALM
    x: float
    y: float


@dataclass
class _StrikeReach:
    start: float
    peak: float
    use_depth: bool
    returned_fraction: float = 0.0
    returned_since_ms: Optional[int] = None


@dataclass
class _HandTrack:
    state: HandState = HandState.IDLE
    state_since_ms: int = 0
    last_seen_ms: int = 0
    cooldown_until_ms: int = 0
    history: deque = field(default_factory=deque)  # (t_ms, size, z_m)
    strike_reach: Optional[_StrikeReach] = None
    punch_candidate_since_ms: Optional[int] = None
    depth_kalman: DepthKalman1D = field(default_factory=DepthKalman1D)
    last_depth_m: float = 0.52
    last_approach_mps: float = 0.0
    last_valid_fist_ms: int = -9999
    last_valid_palm_ms: int = -9999
    is_reported_lost: bool = True
    motion_debug: Optional[dict] = None
    last_strike_debug: Optional[dict] = None


def hand_size(hand: HandResult) -> float:
    """SO(3) rotation-invariant 2D palm scale via SVD-PnP on the rigid metacarpal frame."""
    if not hand.landmarks or len(hand.landmarks) < 10:
        return 0.1
    _, inv_scale, _ = estimate_monocular_palm_depth(hand.landmarks)
    return inv_scale


def _compute_openness_ratio(
    hand: HandResult, *, include_depth: bool = False, furthest_tip: bool = False
) -> Optional[float]:
    """Wrist-to-tip distances relative to palm size in image-height units."""
    lms = hand.landmarks
    if not lms or len(lms) < 21:
        return None
    x5, y5, _ = lms[5]
    x17, y17, _ = lms[17]
    # Guard synthetic test mocks where non-(0,9) landmarks are identical placeholders
    if math.hypot(x17 - x5, y17 - y5) < 1e-4:
        return None
    aspect = 16.0 / 9.0
    depth_scale = aspect if include_depth else 0.0

    def distance(first: int, second: int) -> float:
        x1, y1, z1 = lms[first]
        x2, y2, z2 = lms[second]
        return math.hypot((x1 - x2) * aspect, y1 - y2, (z1 - z2) * depth_scale)

    palm_ref = max(
        distance(9, 0),
        distance(17, 5) * 1.20,
        1e-4,
    )
    tip_distances = (distance(tip, 0) for tip in (8, 12, 16, 20))
    tip_distance = max(tip_distances) if furthest_tip else sum(tip_distances) / 4
    return tip_distance / palm_ref


class DecisionLogic:
    def __init__(self, cfg: dict, *, debug_hud: bool = False):
        self.cfg = cfg
        self.debug_hud = debug_hud
        self.tracks: Dict[str, _HandTrack] = {"Left": _HandTrack(), "Right": _HandTrack()}
        self.lost_hands: List[str] = []
        self._block_hold_start_ms: Optional[int] = None
        self._block_release_start_ms: Optional[int] = None
        self._block_partial_since_ms: Optional[int] = None
        self._block_last_sample_ms: Optional[int] = None
        self._block_anchor: Dict[str, Tuple[float, float, float]] = {}
        self._block_latched = False

        # Temporal thresholds (all in ms)
        self.window_ms = cfg.get("window_ms", cfg.get("punch_window_ms", 120))
        self.punch_window_ms = cfg.get("punch_window_ms", 150)
        self.punch_confirm_ms = cfg.get("punch_confirm_ms", 120)
        self.punch_depth_confirm_ms = cfg.get("punch_depth_confirm_ms", 30)
        self.cooldown_ms = cfg.get("cooldown_ms", 250)
        self.strike_return_hold_ms = cfg.get("strike_return_hold_ms", 60)
        self.block_hold_ms = cfg.get("block_hold_ms", 120)
        self.block_release_ms = cfg.get("block_release_ms", 120)
        self.block_max_sample_gap_ms = cfg.get("block_max_sample_gap_ms", 150)
        self.blur_grace_ms = cfg.get("blur_grace_ms", 60)
        self.lost_grace_ms = cfg.get("lost_grace_ms", 300)

        # Kinematic, metric-depth & confidence thresholds
        self.min_shape_score = cfg.get("min_shape_score", 0.60)
        self.palm_real_len_m = cfg.get("palm_real_len_m", 0.085)
        self.camera_focal_norm = cfg.get("camera_focal_norm", 1.47)
        self.punch_size_growth = cfg.get("punch_size_growth", 0.12)
        self.punch_min_forward_growth = cfg.get("punch_min_forward_growth", 0.12)
        self.punch_immediate_growth = cfg.get("punch_immediate_growth", 0.45)
        self.punch_min_vel_scale = cfg.get("punch_min_vel_scale", 1.05)
        self.punch_min_approach_mps = cfg.get("punch_min_approach_mps", 0.72)
        self.punch_min_travel_m = cfg.get("punch_min_travel_m", 0.065)
        self.punch_depth_confirm_growth = cfg.get("punch_depth_confirm_growth", 0.31)
        self.punch_depth_confirm_travel_m = cfg.get("punch_depth_confirm_travel_m", 0.13)
        self.punch_depth_confirm_max_r_open = cfg.get("punch_depth_confirm_max_r_open", 0.75)
        self.palm_min_scale_gain = cfg.get("palm_min_scale_gain", 0.12)
        self.palm_min_travel_m = cfg.get("palm_min_travel_m", 0.15)
        self.strike_return_fraction = cfg.get("strike_return_fraction", 0.75)
        self.palm_min_r_open = cfg.get("palm_min_r_open", 1.48)
        self.fist_max_r_open = cfg.get("fist_max_r_open", 1.28)
        hold_seconds = self.block_hold_ms / 1000.0
        legacy_planar_vel = cfg.get("block_max_planar_vel")
        default_planar_shift = legacy_planar_vel * hold_seconds if legacy_planar_vel is not None else 0.32
        self.block_max_planar_shift = cfg.get("block_max_planar_shift", default_planar_shift)
        self.block_max_scale_change = cfg.get("block_max_scale_change", cfg.get("block_max_scale_vel", 1.08) * hold_seconds)
        self.block_max_tip_ratio = cfg.get("block_max_tip_ratio", 1.40)
        self.block_min_horizontal_gap = cfg.get("block_min_horizontal_gap", 1.0)
        self.block_max_height_gap = cfg.get("block_max_height_gap", 0.65)

    def _compute_kinematics(
        self, track: _HandTrack, s: float, z_m: float, t_ms: int
    ) -> Tuple[float, float, float]:
        track.history.append((t_ms, s, z_m))
        while len(track.history) > 1 and (t_ms - track.history[0][0]) > self.punch_window_ms:
            track.history.popleft()

        best_v_scale, best_scale_gain, max_travel_m = 0.0, 0.0, 0.0
        if len(track.history) >= 2:
            # Scan across window so a fast jab preceded by idle/windup frames is measured from its true trough
            for i in range(len(track.history) - 1):
                ti, si, zi = track.history[i]
                dt_sec = (t_ms - ti) / 1000.0
                if dt_sec < 0.018:
                    continue
                gain = (s - si) / max(si, 1e-4)
                vel = gain / dt_sec
                travel_m = zi - z_m  # positive meters moved closer to camera
                if gain > best_scale_gain:
                    best_scale_gain = gain
                if vel > best_v_scale:
                    best_v_scale = vel
                if abs(vel) > abs(best_v_scale) and best_v_scale == 0.0:
                    best_v_scale = vel
                if travel_m > max_travel_m:
                    max_travel_m = travel_m
        return best_v_scale, best_scale_gain, max_travel_m

    def _start_dynamic_strike(self, track: _HandTrack, t_ms: int, use_depth: bool) -> None:
        # Choose the signal that triggered the strike. Both signals increase towards the camera.
        if use_depth:
            start = -max(sample[2] for sample in track.history)
            peak = -track.history[-1][2]
        else:
            start = min(sample[1] for sample in track.history)
            peak = track.history[-1][1]
        track.strike_reach = _StrikeReach(start, peak, use_depth)
        track.punch_candidate_since_ms = None
        track.state = HandState.STRIKE
        track.cooldown_until_ms = t_ms + self.cooldown_ms
        track.history.clear()

    def _update_strike_return(self, track: _HandTrack, t_ms: int, scale: float, depth_m: float) -> None:
        reach = track.strike_reach
        if reach is None:
            return
        position = -depth_m if reach.use_depth else scale
        reach.peak = max(reach.peak, position)
        travel = reach.peak - reach.start
        reach.returned_fraction = min(1.0, (reach.peak - position) / travel) if travel > 0.0 else 0.0
        if reach.returned_fraction < self.strike_return_fraction:
            reach.returned_since_ms = None
            return
        if reach.returned_since_ms is None:
            reach.returned_since_ms = t_ms
        if t_ms - reach.returned_since_ms >= self.strike_return_hold_ms:
            track.strike_reach = None
            # The next outward movement must use a fresh history starting at the return pose.
            current_sample = track.history[-1]
            track.history.clear()
            track.history.append(current_sample)

    def strike_debug_snapshot(self, t_ms: int) -> dict:
        """Return the observed rearm progress for the frame just processed."""
        hands = {}
        for side, track in self.tracks.items():
            reach = track.strike_reach
            cooldown = max(0, track.cooldown_until_ms - t_ms)
            held_ms = 0
            if track.is_reported_lost or track.last_seen_ms != t_ms:
                state = "lost"
            elif reach is not None:
                state = "returning"
                if reach.returned_since_ms is not None:
                    held_ms = t_ms - reach.returned_since_ms
                    state = "holding"
            else:
                state = "cooldown" if cooldown else "ready"
            hands[side.lower()] = {
                "state": state,
                "returned_fraction": reach.returned_fraction if reach is not None and state != "lost" else 0.0,
                "held_ms": held_ms,
                "cooldown_ms": cooldown,
                "motion": track.motion_debug if state != "lost" else None,
                "last_strike": track.last_strike_debug,
            }
        return {"t": t_ms, "return_fraction": self.strike_return_fraction,
                "return_hold_ms": self.strike_return_hold_ms, **hands}

    def _motion_debug(self, scale_gain: float, v_scale: float, vz_mps: float, travel_m: float) -> tuple[dict, dict]:
        def criterion(metric: str, value: float, limit: float) -> dict:
            progress = max(0.0, value / limit) if limit > 0.0 else float(value >= limit)
            return {"metric": metric, "progress": progress, "value": round(value, 4), "limit": limit}

        depth = criterion("depth", vz_mps, self.punch_min_approach_mps)
        travel = criterion("travel", travel_m, self.punch_min_travel_m)
        depth.update(progress=min(depth["progress"], travel["progress"]),
                     travel=travel["value"], travel_limit=travel["limit"])
        punch = max((criterion("gain", scale_gain, self.punch_size_growth),
                     criterion("speed", v_scale, self.punch_min_vel_scale), depth), key=lambda path: path["progress"])
        punch_floor = criterion("gain", scale_gain, self.punch_min_forward_growth)
        if punch_floor["progress"] < punch["progress"]:
            punch = punch_floor
        palm = min((criterion("gain", scale_gain, self.palm_min_scale_gain),
                    criterion("travel", travel_m, self.palm_min_travel_m)), key=lambda path: path["progress"])
        return punch, palm

    def _update_block(
        self, t_ms: int, ready: Dict[str, Tuple[float, float, float]], visible_count: int,
        release_seen: bool, open_palm_seen: bool,
    ) -> List[StrikeEvent]:
        sample_gap = (self._block_last_sample_ms is not None
                      and t_ms - self._block_last_sample_ms > self.block_max_sample_gap_ms)
        self._block_last_sample_ms = t_ms
        if self._block_latched:
            if self._block_released(t_ms, visible_count, release_seen, open_palm_seen, sample_gap):
                self._block_latched = False
                self._block_release_start_ms = None
                self._block_partial_since_ms = None
            return []

        if len(ready) != len(self.tracks) or not self._fists_form_guard(ready):
            self._block_hold_start_ms = None
            self._block_anchor.clear()
            return []
        if self._block_hold_start_ms is None or sample_gap or not self._guard_stayed_in_place(ready):
            self._block_hold_start_ms = t_ms
            self._block_anchor = ready
        if t_ms - self._block_hold_start_ms < self.block_hold_ms:
            return []

        self._block_latched = True
        self._block_hold_start_ms = None
        self._block_anchor = {}
        events = []
        for side, track in self.tracks.items():
            x, y, _ = ready[side]
            track.state = HandState.STRIKE
            track.cooldown_until_ms = t_ms + self.cooldown_ms
            events.append(StrikeEvent(t_ms, side, "BLOCK", round(x, 4), round(y, 4)))
        return events

    def _block_released(
        self, t_ms: int, visible_count: int, release_seen: bool, open_palm_seen: bool, sample_gap: bool,
    ) -> bool:
        if sample_gap:
            self._block_partial_since_ms = None
            self._block_release_start_ms = None

        partial_since = self._block_partial_since_ms
        # After an occlusion, an observed open palm confirms what tracking loss alone cannot.
        open_after_occlusion = (open_palm_seen and partial_since is not None
                                and t_ms - partial_since >= self.block_release_ms)
        if visible_count == 1:
            if partial_since is None:
                self._block_partial_since_ms = t_ms
        else:
            self._block_partial_since_ms = None

        if not release_seen:
            self._block_release_start_ms = None
            return False
        if self._block_release_start_ms is None:
            self._block_release_start_ms = t_ms
        return open_after_occlusion or t_ms - self._block_release_start_ms >= self.block_release_ms

    def _fists_form_guard(self, ready: Dict[str, Tuple[float, float, float]]) -> bool:
        left_x, left_y, left_scale = ready["Left"]
        right_x, right_y, right_scale = ready["Right"]
        mean_scale = (left_scale + right_scale) * 0.5
        horizontal_gap = abs(left_x - right_x) * (16.0 / 9.0)
        return (horizontal_gap >= self.block_min_horizontal_gap * mean_scale
                and abs(left_y - right_y) <= self.block_max_height_gap * mean_scale)

    def _guard_stayed_in_place(self, ready: Dict[str, Tuple[float, float, float]]) -> bool:
        for side, (x, y, scale) in ready.items():
            start_x, start_y, start_scale = self._block_anchor[side]
            shift = math.hypot((x - start_x) * (16.0 / 9.0), y - start_y)
            if shift > self.block_max_planar_shift * start_scale:
                return False
            if abs(scale - start_scale) > self.block_max_scale_change * start_scale:
                return False
        return True

    def update(self, frame: FrameResult) -> List[StrikeEvent]:
        """Feed one frame, return strike events confirmed on this frame."""
        events: List[StrikeEvent] = []
        self.lost_hands = []
        t_ms = frame.timestamp_ms
        seen_hands = set()
        block_ready: Dict[str, Tuple[float, float, float]] = {}
        block_release_seen = False
        block_open_palm_seen = False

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

            v_scale, scale_gain, travel_m = self._compute_kinematics(track, s, z_filt_m, t_ms)
            recovering = track.strike_reach is not None
            if recovering and hand.landmarks and len(hand.landmarks) > 9:
                self._update_strike_return(track, t_ms, s, z_filt_m)
            elif track.strike_reach is not None:
                track.strike_reach.returned_since_ms = None

            # Check shape classifications (with geometric landmark fallback when motion blur drops label to None)
            r_open = _compute_openness_ratio(hand)
            unclassified = hand.shape in ("None", "", None)
            geom_fist = unclassified and (r_open is not None and r_open <= self.fist_max_r_open)
            geom_palm = unclassified and (r_open is not None and r_open >= self.palm_min_r_open)

            model_fist = hand.shape == "Closed_Fist" and hand.score >= self.min_shape_score
            is_fist = model_fist or geom_fist
            is_palm = (hand.shape == "Open_Palm" and hand.score >= self.min_shape_score) or geom_palm
            dynamic_palm = is_palm
            palm_shape_uncertain = unclassified or hand.shape == "Open_Palm" or hand.score < self.min_shape_score
            if not is_palm and palm_shape_uncertain and r_open is not None:
                # Projected fingers look shorter when pointed towards the camera.
                # Use landmark depth for the ambiguous interval between fist and open palm.
                if self.fist_max_r_open < r_open < self.palm_min_r_open:
                    depth_openness = _compute_openness_ratio(hand, include_depth=True)
                    if depth_openness is not None:
                        r_open = max(r_open, depth_openness)
                dynamic_palm = r_open >= self.palm_min_r_open

            if self._block_latched:
                confirmed_non_fist = not unclassified and not is_fist and hand.score >= self.min_shape_score
                block_release_seen |= is_palm or confirmed_non_fist
                block_open_palm_seen |= is_palm
            elif not dynamic_palm:
                if model_fist:
                    block_ready[side] = (x, y, s)
                elif ((unclassified or hand.shape == "Closed_Fist")
                      and r_open is not None and r_open <= self.fist_max_r_open):
                    # Keep a low-confidence fist only if its fingertips support it.
                    furthest_tip = _compute_openness_ratio(hand, include_depth=True, furthest_tip=True)
                    if furthest_tip is not None and furthest_tip <= self.block_max_tip_ratio:
                        block_ready[side] = (x, y, s)

            cooling_down = t_ms < track.cooldown_until_ms
            if not cooling_down:
                if is_fist:
                    track.last_valid_fist_ms = t_ms
                if dynamic_palm:
                    track.last_valid_palm_ms = t_ms

            fist_age = t_ms - track.last_valid_fist_ms
            palm_age = t_ms - track.last_valid_palm_ms
            fist_ready = not dynamic_palm and (is_fist or fist_age <= min(self.blur_grace_ms, palm_age))
            palm_ready = dynamic_palm or (not is_fist and palm_age <= self.blur_grace_ms and palm_age < fist_age)

            scale_punch = scale_gain >= self.punch_size_growth or v_scale >= self.punch_min_vel_scale
            metric_punch = vz_mps >= self.punch_min_approach_mps and travel_m >= self.punch_min_travel_m
            punch_candidate = (not cooling_down and not recovering and fist_ready
                               and scale_gain >= self.punch_min_forward_growth and (scale_punch or metric_punch))
            punch_wait_ms = 0
            punch_depth_supported = False
            if punch_candidate:
                if track.punch_candidate_since_ms is None:
                    track.punch_candidate_since_ms = t_ms
                if scale_gain < self.punch_immediate_growth:
                    # A curled fist can lose the model label as it approaches the camera.
                    # Confirm sooner when geometry and metric travel both support the thrust.
                    punch_depth_supported = (
                        geom_fist and r_open is not None and r_open <= self.punch_depth_confirm_max_r_open
                        and scale_gain >= self.punch_depth_confirm_growth and metric_punch
                        and travel_m >= self.punch_depth_confirm_travel_m
                    )
                    confirm_ms = self.punch_depth_confirm_ms if punch_depth_supported else self.punch_confirm_ms
                    punch_wait_ms = max(0, confirm_ms - (t_ms - track.punch_candidate_since_ms))
            else:
                track.punch_candidate_since_ms = None

            if self.debug_hud:
                fist_source = ("geometry" if geom_fist else "model") if fist_ready and is_fist else ("grace" if fist_ready else "none")
                palm_source = ("model" if is_palm and not geom_palm else "geometry") if dynamic_palm else ("grace" if palm_ready else "none")
                punch_debug, palm_debug = self._motion_debug(scale_gain, v_scale, vz_mps, travel_m)
                punch_debug.update(source=fist_source, grace_age_ms=fist_age if fist_source == "grace" else 0,
                                   confirm_wait_ms=punch_wait_ms)
                palm_debug.update(source=palm_source, grace_age_ms=palm_age if palm_source == "grace" else 0)
                # MediaPipe can label both observations with the same side. Keep the
                # observation that fired on this frame visible in the HUD.
                if track.last_strike_debug is None or track.last_strike_debug["t"] != t_ms:
                    track.motion_debug = {
                        "shape": hand.shape or "None", "score": hand.score, "min_score": self.min_shape_score,
                        "openness": round(r_open, 3) if r_open is not None else -1.0,
                        "punch": punch_debug, "palm": palm_debug,
                    }

            if cooling_down:
                track.state = HandState.COOLDOWN
                continue

            # 1. PUNCH_STRAIGHT (scale growth or physical approach velocity + travel)
            kind = None
            use_depth = False
            if not recovering and fist_ready:
                if punch_candidate and punch_wait_ms == 0:
                    kind = "PUNCH_STRAIGHT"
                    use_depth = not scale_punch
                elif punch_candidate:
                    track.state = HandState.WINDUP

            # 2. OPEN_PALM
            palm_can_strike = (palm_ready and scale_gain >= self.palm_min_scale_gain
                               and travel_m >= self.palm_min_travel_m)
            if not recovering and kind is None and palm_can_strike:
                kind = "OPEN_PALM"

            if kind is not None:
                block_ready.pop(side, None)
                if self.debug_hud:
                    is_punch = kind == "PUNCH_STRAIGHT"
                    gain_limit = self.punch_size_growth if is_punch else self.palm_min_scale_gain
                    trigger = "depth" if use_depth or (is_punch and punch_depth_supported) else (
                        "gain" if scale_gain >= gain_limit else "speed"
                    )
                    candidate = punch_debug if is_punch else palm_debug
                    track.last_strike_debug = {
                        "t": t_ms, "kind": kind, "shape": hand.shape or "None", "score": hand.score,
                        "openness": track.motion_debug["openness"],
                        "source": candidate["source"], "grace_age_ms": candidate["grace_age_ms"], "trigger": trigger,
                        "palm_also_ready": is_punch and palm_can_strike,
                    }
                self._start_dynamic_strike(track, t_ms, use_depth)
                events.append(StrikeEvent(t_ms, side, kind, round(x, 4), round(y, 4)))
                continue

            if side in block_ready:
                track.state = HandState.BLOCK_READY
            elif track.strike_reach is not None:
                track.state = HandState.RECOVERY
            elif track.state != HandState.WINDUP:
                track.state = HandState.IDLE

        events.extend(self._update_block(t_ms, block_ready, len(seen_hands), block_release_seen, block_open_palm_seen))

        # Handle hand tracking loss
        for side, track in self.tracks.items():
            if side not in seen_hands:
                track.punch_candidate_since_ms = None
                if track.strike_reach is not None:
                    track.strike_reach.returned_since_ms = None
                if (t_ms - track.last_seen_ms) > self.lost_grace_ms:
                    if not track.is_reported_lost and track.last_seen_ms > 0:
                        track.is_reported_lost = True
                        self.lost_hands.append(side)
                    track.state = HandState.IDLE
                    track.history.clear()
                    track.depth_kalman.reset()

        return events
