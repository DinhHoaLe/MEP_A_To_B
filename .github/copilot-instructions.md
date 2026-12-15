# Copilot Instructions

## Project Guidelines
- Flow né clash chính xác: bắt đầu bằng hướng/elbow 45°, hạ duct từng bước và sau mỗi bước kiểm tra toàn bộ duct đã hết clash chưa. Nếu hết clash thì dừng hạ; tại cao độ đó nếu đủ điều kiện thì chuyển sang elbow 90°, nếu chưa đủ thì giữ phương án 45°. Nếu vẫn còn clash thì tiếp tục hạ; hết giới hạn mà vẫn clash thì báo không tìm được tuyến.
- Người dùng muốn thuật toán né clash theo thứ tự: bắt đầu bằng tuyến/elbow 45° để hạ duct; tiếp tục hạ đến khi đạt cao độ và khoảng chạy đủ để tạo elbow 90°; khi đủ điều kiện thì chuyển sang dùng elbow 90°; nếu không thể tạo được cả 45° lẫn 90° thì báo không tìm được tuyến.