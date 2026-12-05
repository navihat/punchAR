"""
simulate_hand_stream.py
-----------------------
Công cụ giả lập luồng dữ liệu UDP (Port 5005) gửi tới Unity:
Phát tuần tự chuỗi 5 pha kiểm thử cử chỉ và sự kiện:
  1. Xòe tay (OPEN_PALM) -> Phát sự kiện strike "OPEN_PALM" (tay Left)
  2. Nắm đấm (CLOSED_FIST) -> Co gập 15 đốt ngón tay mượt mà
  3. Đấm thẳng (PUNCH_STRAIGHT) -> Lao nắm đấm (Lunge) + Phát strike "PUNCH_STRAIGHT" (tay Right)
  4. Đấm thủ / Phòng thủ (BLOCK) -> Khép tay chắn ngực + Phát strike "BLOCK" (tay Left)
  5. Mất tay (HAND_LOST) -> Rời tay Left khỏi khung hình, phát gói tin "hand_lost"

Tuân thủ 100% hợp đồng dữ liệu UDP giữa Python và Unity (docs/team/PHAN_CONG.vi.md).

Cách chạy:
  python python/tools/simulate_hand_stream.py
"""

import json
import math
import socket
import sys
import time

HOST = "127.0.0.1"
PORT = 5005
FPS = 60
CYCLE_DURATION = 15.0  # Mỗi chu kỳ 15 giây (3s mỗi pha x 5 pha)

PHASES = [
    ("1. XÒE BÀN TAY (OPEN_PALM)", 0.0, 3.0),
    ("2. NẮM ĐẤM (CLOSED_FIST)", 3.0, 6.0),
    ("3. ĐẤM THẲNG (PUNCH_STRAIGHT)", 6.0, 9.0),
    ("4. ĐẤM THỦ / PHÒNG THỦ (BLOCK)", 9.0, 12.0),
    ("5. THỬ NGHIỆM MẤT TAY (HAND_LOST)", 12.0, 15.0),
]


def _rot_xyz(v, pitch_deg=0.0, yaw_deg=0.0, roll_deg=0.0):
    """Xoay vector 3D trong không gian tay (X=phải, Y=lên, Z=ra khỏi camera về phía người chơi)."""
    x, y, z = v
    if roll_deg:
        r = math.radians(roll_deg)
        c, s = math.cos(r), math.sin(r)
        x, y = x * c - y * s, x * s + y * c
    if pitch_deg:
        p = math.radians(pitch_deg)
        c, s = math.cos(p), math.sin(p)
        y, z = y * c - z * s, y * s + z * c
    if yaw_deg:
        yw = math.radians(yaw_deg)
        c, s = math.cos(yw), math.sin(yw)
        x, z = x * c + z * s, -x * s + z * c
    return [x, y, z]


def make_landmarks(cx, cy, cz, is_left, curl_ratio, pitch_deg=0.0, yaw_deg=0.0, roll_deg=0.0):
    """
    Sinh 21 điểm landmarks (MediaPipe) chuẩn hóa [0..1] trên khung hình 16:9:
    Hệ cục bộ bàn tay (cm quy đổi chuẩn hóa theo chiều cao):
      +Y: hướng ngón tay (lên), +X: sang phải màn hình, -Z: hướng về camera (đấm tới).
      Khi mặc định (pitch=yaw=roll=0): lòng bàn tay hướng về camera (-Z), mu hướng về người chơi (+Z).
    """
    aspect = 16.0 / 9.0
    # Tay trái trên bên trái màn hình -> ngón cái bên phải (+X), út bên trái (-X).
    # Tay phải trên bên phải màn hình -> ngón cái bên trái (-X), út bên phải (+X).
    thumb_sign = 1.0 if is_left else -1.0

    # Xây dựng các điểm 3D đẳng hướng quanh tâm bàn tay P9 (0, 0, 0)
    local_pts = []

    # 0. Cổ tay (cách P9 một đoạn palm_len theo -Y)
    palm_len = 0.10
    local_pts.append([0.0, -palm_len, 0.0])

    # 1..4. Ngón cái: khởi đầu chếch ~40 độ ra ngoài, khi curl thì khép ngang + cuộn vào lòng (-Z)
    t_cmc = [thumb_sign * 0.028, -0.072, -0.005]
    local_pts.append(t_cmc)
    a_t1 = math.radians(-40.0 + curl_ratio * 65.0)
    a_t2 = a_t1 + math.radians(curl_ratio * 45.0)
    a_t3 = a_t2 + math.radians(curl_ratio * 50.0)
    cur = list(t_cmc)
    for seg_len, ang in [(0.032, a_t1), (0.026, a_t2), (0.022, a_t3)]:
        inward = math.sin(ang)
        fwd = math.cos(ang)
        cur = [
            cur[0] - thumb_sign * seg_len * inward * 0.78,
            cur[1] + seg_len * fwd,
            cur[2] - seg_len * max(0.0, inward) * 0.62,
        ]
        local_pts.append(cur)

    # 4 ngón dài: Index (5..8), Middle (9..12), Ring (13..16), Pinky (17..20)
    # Tay trái: ngón trỏ phía phải (+thumb_sign), ngón út phía trái (-thumb_sign); tay phải ngược lại
    finger_specs = [
        (thumb_sign * 0.025, 0.0, [0.042, 0.026, 0.020]),       # Index
        (0.0, 0.0, [0.046, 0.028, 0.022]),                      # Middle (gốc tại đúng P9 = 0,0,0)
        (-thumb_sign * 0.024, -0.004, [0.042, 0.026, 0.020]),   # Ring
        (-thumb_sign * 0.048, -0.010, [0.034, 0.022, 0.018]),   # Pinky
    ]
    mcp_a = math.radians(curl_ratio * 80.0)
    pip_a = mcp_a + math.radians(curl_ratio * 95.0)
    dip_a = pip_a + math.radians(curl_ratio * 65.0)
    for fx, fy, segs in finger_specs:
        mcp = [fx, fy, 0.0]
        local_pts.append(mcp)
        cur = list(mcp)
        for seg_len, ang in zip(segs, [mcp_a, pip_a, dip_a]):
            # Gập từ +Y vào lòng bàn tay (-Z)
            cur = [cur[0], cur[1] + seg_len * math.cos(ang), cur[2] - seg_len * math.sin(ang)]
            local_pts.append(cur)

    # Áp góc xoay cổ tay và quy đổi về tọa độ chuẩn hóa 16:9
    flat = []
    for p in local_pts:
        rx, ry, rz = _rot_xyz(p, pitch_deg=pitch_deg, yaw_deg=yaw_deg, roll_deg=roll_deg)
        nx = cx + rx / aspect
        ny = cy + ry
        nz = cz + rz / aspect
        flat += [round(nx, 4), round(ny, 4), round(nz, 4)]
    return flat


def main():
    sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    print("=" * 80)
    print(f"[SimulateHandStream] Đang phát gói tin UDP tới {HOST}:{PORT} ở tần số {FPS} FPS")
    print("Chuỗi 5 pha: [1. Xòe tay] -> [2. Nắm đấm] -> [3. Đấm thẳng] -> [4. Đấm thủ] -> [5. Mất tay]")
    print("Mở scene 'Sandbox_Duy.unity' trong Unity Editor và nhấn PLAY để kiểm chứng.")
    print("Nhấn Ctrl+C để dừng.")
    print("=" * 80)

    t0 = time.time()
    frame_id = 0
    current_phase_name = ""
    last_strike_sent_time = 0.0
    hand_lost_sent_in_phase = False

    try:
        while True:
            now = time.time()
            elapsed = now - t0
            t_in_cycle = elapsed % CYCLE_DURATION
            t_ms = int(now * 1000)
            frame_id += 1

            # Xác định pha hiện tại
            phase_idx = int(t_in_cycle / 3.0)
            phase_idx = min(phase_idx, 4)
            phase_name, p_start, p_end = PHASES[phase_idx]
            progress_in_phase = (t_in_cycle - p_start) / (p_end - p_start)

            if phase_name != current_phase_name:
                current_phase_name = phase_name
                hand_lost_sent_in_phase = False
                print(f"\n>>> CHUYỂN PHA: {current_phase_name}")

            strike_event = None
            hand_lost_event = None
            include_left = True
            include_right = True

            lpitch = lyaw = lroll = 0.0
            rpitch = ryaw = rroll = 0.0

            if phase_idx == 0:
                # 1. XÒE BÀN TAY (OPEN_PALM) + xoay nhẹ cổ tay kiểm chứng 3 trục
                curl_ratio = 0.0
                shape = "Open_Palm"
                hand_size = 0.14
                lx, ly, lz = 0.25, 0.50, 0.0
                rx, ry, rz = 0.75, 0.50, 0.0
                lroll = 35.0 * math.sin(progress_in_phase * math.pi * 2.0)
                ryaw = 35.0 * math.sin(progress_in_phase * math.pi * 2.0)

                if progress_in_phase > 0.4 and (now - last_strike_sent_time) > 1.2:
                    strike_event = {
                        "type": "strike",
                        "t": t_ms,
                        "hand": "Left",
                        "kind": "OPEN_PALM",
                        "x": 0.25,
                        "y": 0.50
                    }
                    last_strike_sent_time = now

            elif phase_idx == 1:
                # 2. NẮM ĐẤM (CLOSED_FIST): curl co dần từ 0 lên 1.0
                curl_ratio = min(1.0, progress_in_phase * 2.0)
                shape = "Closed_Fist" if curl_ratio > 0.6 else "Open_Palm"
                hand_size = 0.12
                lx, ly, lz = 0.25, 0.50, 0.0
                rx, ry, rz = 0.75, 0.50, 0.0

            elif phase_idx == 2:
                # 3. ĐẤM THẲNG (PUNCH_STRAIGHT): Nắm đấm tay phải chúi thẳng về phía trước (-Z)
                curl_ratio = 1.0
                shape = "Closed_Fist"
                lunge_cycle = math.sin(progress_in_phase * math.pi * 3.0)
                lunge_intensity = max(0.0, lunge_cycle)

                hand_size = 0.12 + 0.08 * lunge_intensity
                lx, ly, lz = 0.25, 0.50, 0.0
                rx = 0.75 - 0.05 * lunge_intensity
                ry = 0.50 + 0.02 * lunge_intensity
                rz = -0.15 * lunge_intensity  # Lao về phía trước (-Z MediaPipe = +Z Unity)
                rpitch = -70.0 * lunge_intensity

                if lunge_intensity > 0.85 and (now - last_strike_sent_time) > 0.6:
                    strike_event = {
                        "type": "strike",
                        "t": t_ms,
                        "hand": "Right",
                        "kind": "PUNCH_STRAIGHT",
                        "x": round(rx, 4),
                        "y": round(ry, 4)
                    }
                    last_strike_sent_time = now

            elif phase_idx == 3:
                # 4. ĐẤM THỦ / PHÒNG THỦ (BLOCK): 2 tay đưa vào tư thế thủ, xoay ngửa lòng/nghiêng cổ tay
                curl_ratio = 1.0
                shape = "Closed_Fist"
                hand_size = 0.13
                lx, ly, lz = 0.35, 0.52, -0.05
                rx, ry, rz = 0.65, 0.52, -0.05
                lyaw = 35.0
                ryaw = -35.0

                if progress_in_phase > 0.3 and (now - last_strike_sent_time) > 1.0:
                    strike_event = {
                        "type": "strike",
                        "t": t_ms,
                        "hand": "Left",
                        "kind": "BLOCK",
                        "x": 0.35,
                        "y": 0.52
                    }
                    last_strike_sent_time = now

            else:
                # 5. THỬ NGHIỆM MẤT TAY (HAND_LOST): Tay Left rời khung hình
                curl_ratio = 0.5
                shape = "Open_Palm"
                hand_size = 0.12
                include_left = False  # Mất tay trái
                rx, ry, rz = 0.75, 0.50, 0.0

                if not hand_lost_sent_in_phase:
                    hand_lost_event = {
                        "type": "hand_lost",
                        "t": t_ms,
                        "hand": "Left"
                    }
                    hand_lost_sent_in_phase = True

            # Tạo mảng hands
            hands = []
            if include_left:
                left_lm = make_landmarks(lx, ly, lz, is_left=True, curl_ratio=curl_ratio,
                                         pitch_deg=lpitch, yaw_deg=lyaw, roll_deg=lroll)
                hands.append({
                    "hand": "Left",
                    "x": round(lx, 4),
                    "y": round(ly, 4),
                    "size": round(hand_size, 4),
                    "shape": shape,
                    "score": 0.98,
                    "lm": left_lm
                })

            if include_right:
                right_lm = make_landmarks(rx, ry, rz, is_left=False, curl_ratio=curl_ratio,
                                          pitch_deg=rpitch, yaw_deg=ryaw, roll_deg=rroll)
                hands.append({
                    "hand": "Right",
                    "x": round(rx, 4),
                    "y": round(ry, 4),
                    "size": round(hand_size, 4),
                    "shape": shape,
                    "score": 0.98,
                    "lm": right_lm
                })

            pose_msg = {
                "type": "pose",
                "t": t_ms,
                "frame": frame_id,
                "hands": hands
            }

            # Gửi gói Pose
            pose_bytes = json.dumps(pose_msg, separators=(",", ":")).encode("utf-8")
            sock.sendto(pose_bytes, (HOST, PORT))

            # Gửi gói Hand Lost nếu có
            if hand_lost_event:
                lost_bytes = json.dumps(hand_lost_event, separators=(",", ":")).encode("utf-8")
                sock.sendto(lost_bytes, (HOST, PORT))
                print(f"  [HAND_LOST GỬI ĐI] Tay {hand_lost_event['hand']} bị mất dấu")

            # Gửi gói Strike nếu có
            if strike_event:
                strike_bytes = json.dumps(strike_event, separators=(",", ":")).encode("utf-8")
                sock.sendto(strike_bytes, (HOST, PORT))
                print(f"  [STRIKE GỬI ĐI] {strike_event['kind']} bởi tay {strike_event['hand']} tại ({strike_event['x']}, {strike_event['y']})")

            time.sleep(1.0 / FPS)

    except KeyboardInterrupt:
        print("\n[SimulateHandStream] Đã dừng giả lập.")
    finally:
        sock.close()


if __name__ == "__main__":
    main()
