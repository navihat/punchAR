# Tay 3D bám vị trí webcam và găng công nghệ

## 1. Kiểm tra khoảng cách trong Sandbox_Duy

Mở `Assets/Scenes/Sandbox_Duy.unity` và nhấn Play. Không cần dựng lại scene. Từ thư mục `python/`, chạy một trong hai lệnh sau.

| Lệnh | Cách kiểm tra |
| --- | --- |
| `.\.venv\Scripts\python.exe tools\simulate_hand_stream.py` | Đầu chu kỳ, hai gốc ngón giữa ở 25% và 75% chiều rộng màn hình. Quan sát tiếp lúc nắm, đấm, thủ, mất tay và bắt lại. |
| `.\.venv\Scripts\python.exe -m punchar.main` | Đưa hai tay lại gần, dang rộng, nâng một tay, rồi đấm từng bên. Giữ yên sau mỗi động tác để so vị trí. |

Nhấn **F3** để bật khung xương 3D. Ô vuông đánh dấu vị trí gốc ngón giữa (landmark 9) nhận từ UDP. Khi giữ yên, chấm trắng ở gốc ngón giữa phải nằm giữa ô. Khi vung nhanh, ô và chấm có thể lệch tạm thời do lọc và dự đoán chuyển động. Nhấn F3 lần nữa để ẩn. **F1** bật/tắt bảng số liệu, **F2** bật/tắt xương trong cửa sổ webcam.

Trong Main, hình webcam nằm ở góc dưới phải. Tọa độ trong **toàn ảnh webcam** được quy ra **toàn màn hình game**. Nếu muốn kiểm tra chồng hình, trong Play Mode đặt `WebcamBackground → Layout → FullScreen` và tắt xương 2D góc phải bằng F2. Dừng Play để trả về thiết lập cũ. Vật thể 3D trong scene vẫn có thể che nền.

## 2. Thử găng, giữ rig gốc

Hai material đã gắn sẵn texture. Sau khi Unity import xong, mở Sandbox_Duy để thử trực tiếp. Phần ống găng sau điểm xoay cổ tay dài 3,8 cm, bằng 40% chiều dài gốc. Cả hai FBX đã được cập nhật. Khi xuất lại từ model nguồn, `CUFF_LENGTH_RATIO` trong `python/tools/export_flawless_hands.py` giữ tỉ lệ này.

1. Chỉ khi cần đặt lại vật liệu, thoát Play và chọn **punchAR → Hands → Apply Tech Gloves**. Lệnh đổi hai material dùng chung ở mọi scene tham chiếu hai FBX. Dùng **Ctrl+Z** ngay sau khi áp dụng để hoàn tác.
2. Xem thử dưới ánh sáng trong Sandbox_Duy. Nếu dải sáng lấn các ngón khi bật Bloom, giảm cường độ Emission trên từng material. Giữ nền tối để vẫn thấy khối bay và màu làn.
3. Thử xoè, nắm, gập từng ngón, chạm ngón cái với bốn ngón còn lại, xoay cổ tay và thủ hai tay. Nhấn F3 để kiểm tra khớp. Khi thủ, kiểm tra phần ống găng có che mục tiêu ở giữa màn hình hay không.

| Bên | Material trong `Assets/_Project/Hands/Materials/` | Base Map | Emission Map |
| --- | --- | --- | --- |
| Trái, xanh | `Material.004 1.mat` | `TechGloveLeft.png` | `TechGloveEmission.png` |
| Phải, đỏ | `Material.004.mat` | `TechGloveRight.png` | `TechGloveEmission.png` |

Hai tay dùng URP/Lit, Base Color trắng, Metallic 0,16 và Smoothness 0,48. Vùng sáng nằm trên cổ tay, mu tay và đốt ngón. Giữ nguyên `Material.004 2.mat`.

## 3. Đối chiếu kỹ thuật

Ở tỉ lệ 16:9, FOV dọc 60°, camera nghiêng 8° và Z = 2, vùng cố định rộng 1,8 chỉ chiếm khoảng 44% màn hình ở giữa ảnh. Bật **Use Fixed Play Area** trong Play Mode để so sánh với cách cũ. Mặc định tắt. Nếu không có camera gắn thẻ MainCamera, tay dùng lại vùng cố định.

| X trái / phải từ webcam | Khoảng cách cũ ước tính ở Y = 0,5 | Khoảng cách mong đợi sau khi ổn định |
| --- | --- | --- |
| 0,20 / 0,80 | 26,4% | 60% |
| 0,45 / 0,55 | 4,4% | 10% |
| 0,02 / 0,98 | 42,2% | 96% |

Thử lại ở 4:3 và 16:9. Khi chỉ thay đổi độ sâu, khoảng cách trên ảnh của hai điểm 9 phải giữ nguyên. Tay có thể ra ngoài mép hoặc chồng nhau nếu ảnh thật cũng như vậy. Không ép khoảng cách tối thiểu vì động tác thủ cần đưa hai tay sát nhau.

Python đã đổi chiều Y trong `udp_sender.py`. Unity làm mượt tọa độ chuẩn hóa, chiếu bằng `Camera.ViewportToWorldPoint` sau khi camera rung và bù khoảng cách từ cổ tay tới điểm 9. Phạm vi sửa chỉ gồm hiển thị. Chấm điểm vẫn theo sự kiện, làn và vùng Z của mục tiêu.

Trước khi chốt cho demo, so sánh thời gian CPU/GPU mỗi khung hình và GC trong Unity Profiler với cùng cảnh và cùng chuỗi động tác. Nếu tối ưu pipeline nhận diện, chạy `tools/benchmark.py` trên cùng video trước và sau, ghi p50/p95/p99. Benchmark Python không đo chi phí vẽ găng trong Unity.
