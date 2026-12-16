"""Keep the player's hand labels stable across nearby MediaPipe observations."""

from dataclasses import replace
from itertools import permutations
from math import dist

from punchar.recognizer.base import HandResult


class HandednessStabilizer:
    def __init__(self, memory_ms: int = 250, match_radius: float = 0.18, duplicate_radius: float = 0.055):
        self.memory_ms = memory_ms
        self.match_radius = match_radius
        self.duplicate_radius = duplicate_radius
        self._prior: dict[str, tuple[int, HandResult]] = {}

    def reset(self) -> None:
        self._prior.clear()

    @staticmethod
    def _distance(first: HandResult, second: HandResult) -> float:
        return max(dist(first.landmarks[i][:2], second.landmarks[i][:2]) for i in (0, 9))

    @staticmethod
    def _larger_nested_observation(first: HandResult, second: HandResult) -> HandResult | None:
        def bounds(hand: HandResult) -> tuple[float, float, float, float]:
            x, y, _ = zip(*hand.landmarks)
            return min(x), min(y), max(x), max(y)

        def area(box: tuple[float, float, float, float]) -> float:
            x0, y0, x1, y1 = box
            return (x1 - x0) * (y1 - y0)

        small, big = bounds(first), bounds(second)
        larger = second
        if area(small) > area(big):
            small, big = big, small
            larger = first
        small_area = area(small)
        if small_area <= 0 or area(big) < 2 * small_area:
            return None
        overlap_width = max(0.0, min(small[2], big[2]) - max(small[0], big[0]))
        overlap_height = max(0.0, min(small[3], big[3]) - max(small[1], big[1]))
        return larger if overlap_width * overlap_height >= 0.75 * small_area else None

    def update(self, hands: list[HandResult], timestamp_ms: int) -> list[HandResult]:
        if not 1 <= len(hands) <= 2 or any(len(hand.landmarks) < 10 for hand in hands):
            return hands
        recent = {side: hand for side, (seen, hand) in self._prior.items()
                  if 0 <= timestamp_ms - seen <= self.memory_ms}

        def track_cost(hand: HandResult, side: str) -> float:
            previous = recent.get(side)
            return min(self.match_radius, self._distance(hand, previous)) if previous else self.match_radius

        def label_cost(hand: HandResult, side: str) -> float:
            return track_cost(hand, side) + (self.match_radius / 3 if side != hand.handedness else 0.0)

        if len(hands) == 2:
            first, second = hands
            wrist, palm = (dist(first.landmarks[i][:2], second.landmarks[i][:2]) for i in (0, 9))
            # A fist approaching the camera may be detected twice, once as a small
            # cluster inside the larger hand. The wrist still follows the active track.
            if len(recent) == 1 and wrist <= self.duplicate_radius:
                (side, previous), = recent.items()
                larger = self._larger_nested_observation(first, second)
                if larger is not None and dist(larger.landmarks[0][:2], previous.landmarks[0][:2]) <= self.match_radius:
                    hand = replace(larger, handedness=side)
                    self._prior[side] = timestamp_ms, hand
                    return [hand]

            overlap = max(wrist, palm) <= self.duplicate_radius
            # As a hand opens, two detections can share a wrist but place the knuckles differently.
            two_tracks = any(track_cost(first, a) < self.match_radius and track_cost(second, b) < self.match_radius
                             for a, b in (("Left", "Right"), ("Right", "Left")))
            split_detection = (first.handedness == second.handedness and not two_tracks
                               and min(wrist, palm) <= 0.75 * self.duplicate_radius
                               and max(wrist, palm) <= 2.5 * self.duplicate_radius)
            if overlap or split_detection:
                hands = [min(hands, key=lambda hand: (min(label_cost(hand, side) for side in ("Left", "Right")),
                                                      hand.shape == "None", -hand.score))]

        candidates = list(permutations(("Left", "Right"), len(hands)))
        if len(hands) == 2 and hands[0].landmarks[9][0] > hands[1].landmarks[9][0]:
            # An exact tie for two new hands with the same raw label follows their screen order.
            candidates.reverse()
        names = min(candidates, key=lambda sides: sum(label_cost(hand, side) for hand, side in zip(hands, sides)))
        stabilized = [hand if hand.handedness == side else replace(hand, handedness=side)
                      for hand, side in zip(hands, names)]
        for hand in stabilized:
            self._prior[hand.handedness] = (timestamp_ms, hand)
        return stabilized
