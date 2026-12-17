"""Tee of the frames the pipeline processes, for offline benchmarking (`main.py --record`).

Writes a MJPG .avi (cheap to encode) plus `<name>.ts.txt` with one capture timestamp (ms) per frame,
so tools/benchmark.py replays the real frame timing instead of assuming a fixed FPS.
Frames are already mirrored (camera.py), so benchmark them with --no-mirror.
Writing runs on its own thread; if it falls behind, frames are dropped and counted.
"""
import queue
import threading
from pathlib import Path

import cv2


class Recorder:
    def __init__(self, path, fps, size, max_queue=120):
        self.path = Path(path).with_suffix(".avi")
        self.ts_path = self.path.with_suffix(".ts.txt")
        self.path.parent.mkdir(parents=True, exist_ok=True)
        self._writer = cv2.VideoWriter(str(self.path), cv2.VideoWriter_fourcc(*"MJPG"), fps, size)
        if not self._writer.isOpened():
            raise RuntimeError(f"Cannot open {self.path} for writing")
        self._ts = []
        self._q = queue.Queue(maxsize=max_queue)
        self.written = 0
        self.dropped = 0
        self._thread = threading.Thread(target=self._loop, daemon=True)
        self._thread.start()

    def submit(self, image, timestamp_ms: int):
        try:
            self._q.put_nowait((image, timestamp_ms))
        except queue.Full:
            self.dropped += 1

    def _loop(self):
        while True:
            item = self._q.get()
            if item is None:
                return
            image, ts = item
            self._writer.write(image)
            self._ts.append(ts)
            self.written += 1

    def close(self):
        self._q.put(None)
        self._thread.join()
        self._writer.release()
        self.ts_path.write_text("\n".join(map(str, self._ts)) + "\n")
        print(f"Recorded {self.written} frames ({self.dropped} dropped) -> {self.path}")
