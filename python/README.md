# Pipeline Nhận Diện Cử Chỉ Tay Thời Gian Thực (`punchar`)

> **Học phần:** ED4140 — Đồ án VR/AR  
> **Đề tài:** Các kỹ thuật hỗ trợ mô hình AI đáp ứng thời gian thực trong xử lý chuỗi hình ảnh  
> **Phụ trách cử chỉ & bộ dữ liệu:** Duy

Hệ thống xử lý chuỗi hình ảnh từ webcam, nhận diện cử chỉ bàn tay (MediaPipe Gesture Recognizer), lọc rung lắc động học (One-Euro Filter), xác định các cú đánh thông qua State Machine và truyền dữ liệu qua UDP sang Unity (`127.0.0.1:5005`).

---

## 1. Cấu Trúc Thư Mục

```text
python/
├── punchar/                    # Gói mã nguồn chính của pipeline
│   ├── capture/                # Đọc webcam đa luồng (LatestFrameCapture, Camera)
│   ├── recognizer/             # Interface Recognizer và adapter MediaPipe
│   ├── decision/               # Logic quyết định cử chỉ (Duy phụ trách)
│   │   ├── state_machine.py    # Máy trạng thái từng tay (PUNCH, BLOCK, PALM)
│   │   ├── filter.py           # Bộ lọc One-Euro khử rung giật landmark
│   │   └── features.py         # Trích xuất đặc trưng hình dạng và động học
│   ├── transport/              # Đóng gói JSON và gửi UDP sang Unity
│   ├── metrics/                # Đo độ trễ từng khâu (timing, report)
│   └── main.py                 # Vòng lặp pipeline chính
├── config/
│   └── default.toml            # Toàn bộ tham số và ngưỡng (thời gian tính bằng ms)
├── data/                       # Dữ liệu mẫu và cấu hình cử chỉ
│   ├── pose_templates.npz      # Vector đặc trưng trung bình của từng thế tay
│   ├── pose_config.json        # Ngưỡng động học chi tiết của các thế
│   ├── gesture_dataset.npz     # Toàn bộ dữ liệu toạ độ landmark đã thu thập
│   └── dataset_images/         # Ảnh chụp mẫu (raw images lưu trữ trên Google Drive per gitflow.md)
├── tools/                      # Công cụ thu thập, kiểm thử và giả lập
│   ├── collect_and_label.py    # Thu thập mẫu và gán nhãn tự động
│   ├── punch_debug.py          # Kiểm thử nhận diện trực quan trên OpenCV + UDP
│   ├── mock_hand_sender.py     # Giả lập cử chỉ phát UDP sang Unity
│   ├── benchmark.py            # Đo hiệu năng trên video quay sẵn
│   └── eval_dataset.py         # Đánh giá độ chính xác trên tập ảnh
├── tests/                      # Kiểm thử tự động (pytest)
│   └── test_decision.py        # Unit test cho logic máy trạng thái
└── requirements.txt            # Danh sách thư viện phụ thuộc
```

---

## 2. Cài Đặt Môi Trường

Dự án yêu cầu **Python 3.12**. Khuyến nghị sử dụng `uv` để tự động tải đúng bản Python và cài đặt thư viện:

```powershell
# Chạy từ thư mục python/
cd python

# Tạo môi trường ảo với Python 3.12
uv venv --python 3.12 .venv

# Kích hoạt môi trường ảo (Windows PowerShell)
.\.venv\Scripts\activate

# Cài đặt các thư viện cần thiết
uv pip install -r requirements.txt
```

---

## 3. Hướng Dẫn Sử Dụng Các Công Cụ

### Công Cụ 1: Thu Thập Mẫu & Gán Nhãn Cử Chỉ Tự Động
Dùng để ghi lại dữ liệu cử chỉ của người chơi, xuất file template vector trung bình `.npz` và cấu hình ngưỡng `.json`.

```powershell
python tools/collect_and_label.py
```

**Các phím tắt điều khiển:**
- `1`: Chọn thế **Đấm thẳng** (`PUNCH_STRAIGHT`)
- `2`: Chọn thế **Xoè tay** (`OPEN_PALM`)
- `3`: Chọn thế **Đấm thủ / Đỡ** (`BLOCK`)
- `0`: Chọn thế **Thả lỏng** (`IDLE`)
- `SPACE`: **Bắt đầu đếm ngược 3 giây**, sau đó chương trình tự động thu thập liên tục cho đến khi đủ **50 mẫu hợp lệ** (nhấn `SPACE` lần nữa nếu muốn tạm dừng).
- `c`: Chụp nhanh khung hình hiện tại lưu vào `data/dataset_images/snapshots/`.
- `r`: Xóa mẫu thu tạm thời của thế đang chọn nếu làm sai động tác.
- `s`: **Lưu toàn bộ dữ liệu**. File sinh ra đặt tại `python/data/`:
  - `pose_templates.npz`: Vector trung bình hình dạng từng thế.
  - `pose_config.json`: Ngưỡng động học và vận tốc chuẩn.
  - `gesture_dataset.npz`: Toàn bộ mảng toạ độ landmark.
  - `dataset_images/`: Lưu ảnh full frame và crop từng bàn tay.
- `q`: Thoát công cụ.

---

### Công Cụ 2: Kiểm Thử Trực Quan & Truyền UDP Sang Unity (`punch_debug.py`)
Mở cửa sổ OpenCV hiển thị khung xương tay, nhãn phân biệt Trái/Phải, trạng thái máy trạng thái (IDLE, WINDUP, STRIKE, COOLDOWN), và gửi gói tin UDP trực tiếp tới Unity (`127.0.0.1:5005`).

```powershell
python tools/punch_debug.py
```

**Đặc điểm:**
- Hiển thị HUD trực tiếp: tốc độ xử lý (FPS), độ trễ (ms), độ tin cậy của MediaPipe, và nháy viền màu xanh lá khi phát hiện cú đấm hợp lệ.
- Tự động kết nối UDP socket `127.0.0.1:5005`.
- Nhấn `q` để dừng chương trình.

---

### Công Cụ 3: Giả Lập Cử Chỉ Tay Không Cần Webcam (`mock_hand_sender.py`)
Phục vụ việc kiểm thử bên Unity khi không có webcam hoặc máy không tiện mở camera:

```powershell
python tools/mock_hand_sender.py
```
- Tự động sinh toạ độ hai bàn tay di chuyển theo quỹ đạo mượt mà, gập ngón tay và định kỳ phát các cú đấm giả lập sang cổng UDP `5005`.

---

### Chạy Toàn Bộ Pipeline Chính (`main.py`)
Khi tích hợp hoàn chỉnh với hệ thống đo đạc thời gian và cầu nối Unity:

```powershell
python -m punchar.main
```
- Nhấn `Ctrl+C` để dừng chương trình. Hệ thống sẽ in ra bảng tổng kết thời gian (p50, p95, p99) ở từng khâu: `recognize`, `decision`, `send`, `since_capture`.

---

## 4. Nguyên Lý Nhận Diện & Bộ Cử Chỉ

MediaPipe chỉ nhận diện hình dạng bàn tay **tĩnh** (`Closed_Fist`, `Open_Palm`). Để biến thành cú đánh trong game, hệ thống kết hợp hình dạng tay với **chuyển động của landmark theo chuỗi thời gian**:

```
Webcam → LatestFrameCapture → MediaPipe Hands (21 Landmark)
                 ↓
       OneEuroFilter (Khử rung lắc)
                 ↓
  Trích xuất đặc trưng (hand_size, r_open, vận tốc v_scale)
                 ↓
   State Machine từng tay (IDLE → WINDUP → STRIKE → COOLDOWN)
                 ↓
       UDP Broadcast (127.0.0.1:5005)
```

### Bộ 3 Cử Chỉ Cốt Lõi:
1. **Đấm thẳng (`PUNCH_STRAIGHT`):**
   - Hình dạng: Tay nắm chặt (`Closed_Fist`, độ co ngón $r_{open} \le 1.28$).
   - Động học: Trong `punch_window_ms`, kích thước lòng bàn tay phải tăng ít nhất `punch_min_forward_growth` (12% mặc định) và đạt ngưỡng tăng kích thước, tốc độ, hoặc cả vận tốc tiến lẫn quãng đường. Cú tiến rõ từ `punch_immediate_growth` (35%) phát ngay. Mức thấp hơn cần giữ đủ điều kiện trong `punch_confirm_ms` (120 ms) để phân biệt với pha giơ tay chuẩn bị xoè.
2. **Đấm thủ / Đỡ đòn (`BLOCK`):**
   - Hình dạng và động học: Cả hai tay cùng nắm và giữ ổn định liên tục đủ `block_hold_ms` (120 ms mặc định). Thời gian giữ bắt đầu khi cả hai tay đều đạt điều kiện.
   - Kết quả: Phát một cặp `strike` cho `Left` và `Right` cùng timestamp. Mở hoặc thả lỏng rõ ít nhất một tay đủ `block_release_ms` (120 ms mặc định) trước khi thủ lại. Mất dấu tay trong lúc giữ không tự kích hoạt lại.
3. **Xoè tay / Đẩy chưởng (`OPEN_PALM`):**
   - Hình dạng: Lòng bàn tay mở rộng ($r_{open} \ge 1.48$ hoặc shape `Open_Palm` đủ tin cậy). Bằng chứng xoè ở frame hiện tại huỷ ứng viên đấm đang chờ xác nhận.
   - Động học: Đẩy bàn tay về phía trước camera ($scale\_gain \ge 0.12$).

Đấm thẳng và xoè tay phát `strike` ngay khi đạt ngưỡng đẩy tới. Hai cử chỉ dùng chung khoá phục hồi trên từng tay. Để nhận cú mới, tay đó cần thu về ít nhất `strike_return_fraction` (75% mặc định) của biên độ tiến từ vị trí chuẩn bị đến điểm vươn xa nhất, rồi ở trong vùng đã thu đủ `strike_return_hold_ms` (60 ms mặc định). Biên độ được tính trên tín hiệu đã xác nhận cú đánh, tức độ sâu ước lượng hoặc kích thước tay trên ảnh. Cooldown vẫn tính từ lúc phát cú trước. Đổi hình dạng tay, hết cooldown hoặc mất dấu tay chưa đủ để mở khoá.

Khi thử trong Unity, chạy `python -m punchar.main --debug-hud` và bật Debug HUD bằng `F1`. Mỗi tay có thanh `Return` với vạch ngưỡng và thanh `Hold` tính theo ms. Trạng thái lần lượt là `WAIT FOR RETURN`, `HOLD AT RETURN`, `COOLDOWN` nếu còn thời gian chờ, và `READY`. Lệnh mà công cụ ghi phiên `Sandbox_Duy` in ra đã có sẵn `--debug-hud`.

Thanh `PUNCH` và `PALM` đạt 100% khi đủ ngưỡng chuyển động. Cần có dạng tay hợp lệ và tay sẵn sàng thì cú đánh mới phát. `confirm … ms` cho biết cú đấm đang chờ duy trì bằng chứng nắm tay. `Last` giữ lại nguồn nhận dạng của cú vừa phát (`model`, `landmarks` hoặc `grace`) và chỉ số đã kích hoạt.

---

## 5. Hợp Đồng Bản Tin UDP (`127.0.0.1:5005`)

Dữ liệu trao đổi qua JSON không nén:

### 1. Bản tin `pose` (Gửi liên tục mỗi frame)
```json
{
  "type": "pose",
  "t": 1795072926644,
  "hands": [
    {
      "hand": "Right",
      "x": 0.7312,
      "y": 0.5979,
      "shape": "Closed_Fist",
      "lm": [0.7101, 0.4520, 0.0, 0.7350, 0.4811, -0.0123, "... 63 floats ..."]
    }
  ]
}
```
- `t`: Dấu thời gian chụp frame gốc (Unix epoch ms).
- `lm`: Mảng phẳng gồm 63 số thực (21 điểm landmark 3D $x, y, z$) dùng để Unity uốn gập 15 đốt xương tay.

### 2. Bản tin `strike` (Gửi một lần khi xác nhận cú đánh)
```json
{
  "type": "strike",
  "t": 1795072926711,
  "hand": "Left",
  "kind": "PUNCH_STRAIGHT",
  "x": 0.3120,
  "y": 0.5521
}
```
- `kind`: Một trong ba giá trị `PUNCH_STRAIGHT`, `BLOCK`, `OPEN_PALM`.

### 3. Bản tin `hand_lost` (Khi mất dấu tay quá `lost_grace_ms`)
```json
{
  "type": "hand_lost",
  "t": 1795072927010,
  "hand": "Right"
}
```

---

## 6. Chạy Kiểm Thử Tự Động (Unit Test)

Chạy bộ test kiểm tra logic chuyển trạng thái và tính đúng đắn của máy trạng thái:

```powershell
python -m pytest tests/ -v
```

## 7. Ghi lượt thử tay 3D trên Sandbox_Duy

| Lượt | Cử chỉ | Tay | Động tác |
|---|---|---|---|
| #01–05 / #06–10 | `PUNCH_STRAIGHT` | Trái / phải | Nắm tay, đẩy nhanh về phía webcam rồi thu về. |
| #11–15 | `BLOCK` | Hai tay đồng thời | Nắm và giữ ổn định cả hai tay đủ 120 ms, sau đó thả lỏng. |
| #16–20 / #21–25 | `OPEN_PALM` | Trái / phải | Xoè lòng bàn tay, đẩy về trước rồi thu về. |
| #26 | `BLOCK` giữ lâu | Hai tay đồng thời | Giữ cả hai nắm tay khoảng một giây để kiểm tra phát lặp. |
| #27 / #28 | Đối chứng `BLOCK` | Chỉ trái / chỉ phải | Giữ một nắm tay khoảng một giây. Kỳ vọng không có `strike`. |
| #29 | Không chủ ý đánh | Tự do | Di chuyển nhẹ hoặc xoè tay tại chỗ. Kỳ vọng không có `strike`. |

Một lần `BLOCK` hợp lệ trong bảng thử cần đúng hai gói `strike` loại `BLOCK`, một `Left` và một `Right` có cùng timestamp. Gói lẻ hoặc cặp phát thêm sẽ bị đánh dấu `review`. Bảng này ghi kỳ vọng nghiệm thu, còn hành vi thực tế phụ thuộc pipeline đang chạy.

1. Từ `python/`, mở PowerShell và chạy `.\.venv\Scripts\python.exe -m tools.record_sandbox_session --save-samples`. Bỏ `--save-samples` nếu chỉ cần bảng và log sự kiện. Có thể thêm `--repetitions 1` để thử nhanh đường ghi trước khi bắt đầu phiên đủ lượt.
2. Dừng lượt `punchar.main` cũ bằng Ctrl+C nếu đang chạy. Mở PowerShell thứ hai trong `python/` và chạy nguyên lệnh mà công cụ in ra, gồm cả `--config` trỏ tới `pipeline.toml` của phiên hiện tại. Nếu chọn nhầm camera, thêm `--camera 1` ở cuối. Hai cổng trong dòng `Sending to ...` của pipeline phải khớp dòng `Cong phien` của công cụ ghi. Bản config mặc định gửi thẳng vào Unity qua 5005/5006 nên Unity vẫn có thể hiện webcam dù công cụ ghi nhận 0 gói.
3. Mở `Assets/Scenes/Sandbox_Duy.unity` và bấm Play. Dùng `F1` xem HUD, `F2` xem landmark 2D, `F3` xem xương 3D, `F4` hiệu chuẩn khi giữ tay ở khoảng 50 cm. Kiểm trái/phải, xoay cổ tay, nắm–mở, gập từng ngón và đưa tay ra/vào khung. Khi tay 3D và webcam đã hiện, nhấn Enter ở terminal ghi. Nếu thấy `0 pose` hoặc `0 frame webcam`, kiểm tra lệnh pipeline ở bước 2 và nhấn Enter lại trong cùng phiên.
4. Sau khi nhận đủ hai luồng, công cụ tự chạy các lượt. Mỗi lượt hiện tay và cử chỉ rồi đếm **3 → 2 → 1**. Thả lỏng tay trong lúc đếm. Khi hiện `DANG GHI`, làm động tác một lần rồi thả lỏng. Công cụ ghi **3 giây mỗi lượt**, riêng lượt không chủ ý đánh ghi **8 giây**, sau đó tự chuyển lượt. Nhấn Ctrl+C nếu muốn dừng, các lượt đã ghi vẫn được lưu. Có thể điền ghi chú vào cột `note` sau khi công cụ kết thúc. Khi xong, dừng `punchar.main` bằng Ctrl+C.

Kết quả nằm trong `results/sandbox-duy-...` ở gốc repo. `trials.csv` có sẵn mọi lượt, số sự kiện khớp, số sự kiện khác, số frame, trạng thái và ghi chú. `pass` nghĩa là đã nhận cả hai luồng và số `strike` đúng kỳ vọng, không có sự kiện dư. `no_data` nghĩa là có ít nhất một luồng không gửi frame trong lượt đó. `strikes.jsonl` ghi toàn bộ `strike`, kể cả giữa các lượt (`trial_id: null`). HUD Unity giữ cú gần nhất, còn Unity Console có log `[StrikeJudge]` của game để đối chiếu việc Unity đã nhận cú.

Khi bật lưu mẫu, `poses.jsonl` chứa landmark trong các lượt, còn `frames.csv` lập chỉ mục JPEG theo `trial_id`, `frame` và `t_ms`. JPEG lấy từ luồng AR đã lật gương, mặc định 640×360. Có thể ghép `pose` với JPEG bằng `frame` và timestamp. Một số frame có thể vắng ở kênh ảnh. Đây là mẫu chẩn đoán, còn nhãn theo lượt cần mốc động tác do người xem clip xác nhận trước khi dùng để chấm từng cú.

Gửi lại `trials.csv`, `strikes.jsonl` và ghi chú về rig. Với lỗi cần xem lại hình, gửi thêm `frames.csv` và các JPEG của đúng `trial_id` qua Drive theo quy ước nhóm.

## 8. Chấm baseline theo từng cú đánh

Chạy từ `python/`. Đặt `$session` thành thư mục của phiên webcam cần chấm.

```powershell
$session = '..\results\sandbox-duy-20261210-192039-707095'
.\.venv\Scripts\python.exe -m tools.eval_strikes --session $session --template ..\results\sprint4-labels.csv
.\.venv\Scripts\python.exe -m tools.eval_strikes --session $session --labels ..\results\sprint4-labels.csv
```

Giữa hai lệnh, xem JPEG theo `frames.csv` rồi điền `ref_ms = t_ms của frame gán nhãn − start_ms của lượt trong trials.csv`. `clip_id` là `trial_id`. Gán mốc pha đẩy cho đấm và xoè, và mốc đủ 120 ms giữ ổn định hai tay cho `BLOCK`. Kiểm lại tay/cử chỉ thực tế trong ảnh và thêm hoặc bỏ dòng nếu khác kịch bản. Một cú `BLOCK` dùng nhãn `Both`. Đoạn không chủ ý đánh dùng dòng `NO_STRIKE` với `start_ms`, `end_ms` tính từ đầu lượt. Có thể đưa chỉ các dòng `NO_STRIKE` vào file nhãn riêng để đo kích hoạt nhầm trước khi gán xong các cú.

Công cụ ghép một-một trong cùng lượt, mặc định **±150 ms**. Ưu tiên gói đúng tay và loại, sau đó ghép các gói còn lại theo thời điểm để phân biệt nhầm tay, nhầm loại và nhầm cả hai. Nhãn không có gói ghép là `missed`. Gói không có nhãn ghép là `extra`. Hai gói `BLOCK` trái/phải cùng timestamp tính là một cú. Gói rời được chấm theo tay của gói đó.

`summary.csv` có tổng và từng tay/cử chỉ. `details.csv` có thời gian nhãn, thời gian dự đoán và loại lỗi. `report.txt` ghi phiên, file nhãn, cửa sổ ghép và kích hoạt nhầm/phút. Chỉ các đoạn `NO_STRIKE` đóng góp vào mẫu số phút. Các đoạn trùng nhau được gộp và sự kiện trong đó cũng nằm trong cột `extra`. Log ngoài các lượt có nhãn được ghi vào số gói chưa chấm. Dùng `--output` nếu muốn chọn thư mục báo cáo mới.
