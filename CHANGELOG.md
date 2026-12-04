# Lịch sử thay đổi

Mọi thay đổi đáng kể của `com.riseon.ui` được ghi ở đây. Định dạng theo
[Keep a Changelog](https://keepachangelog.com/vi/1.1.0/), đánh số theo
[Semantic Versioning](https://semver.org/lang/vi/).

## [Unreleased]

### Thêm

- `UISdk` là mặt API tạo panel ẩn, đọc `Top`/`IsOpen`, đóng snapshot bằng `CloseAll` và chặn chạm/Back bằng handle `BlockInput` có đếm và sự kiện đổi trạng thái.
- Root nội bộ `UIRoot` tự dựng trước scene, reset static khi tắt Domain Reload, nạp settings từ Resources và kiểm bảy `UILayer` của root prefab Overlay.
- `UISession` và `UISession<TResult>` cho phép nhiều người chờ Shown/Hidden; Result hoàn tất ngay khi Close, các mốc bị ngắt luôn hoàn tất với false.
- Panel có `OnOpen`, `OnClose`, `OpenToken`; Close hủy token trước OnClose, Dispose dọn ngay và chịu được gọi lặp hoặc Destroy từ bên ngoài.
- Back từ InputAction, UISdk và panel dùng chung luật chặn input, nuốt khi đang chuyển hoặc đang chờ OnBackAsync; Page một mình không đóng.
- Giữ thuật toán page cover và nhả về rest khi ẩn xong; SetupEditor tự gán transition blocker.

### Sửa

- Dispose chỉ lấy DismissResult khi chưa có kết quả, trước callback đóng; getter ném vẫn hoàn tất Result bằng lỗi, hủy token, gỡ cover/stack và hủy instance.
- Open từ callback đóng của chính panel ném InvalidOperationException; mở lại sau khi Close kết thúc vẫn được hỗ trợ.
- InputBlockedChanged phát tuần tự cho từng listener; rollback lease phát trạng thái bù và gộp lỗi listener sau khi thông báo hoàn tất.
- Khôi phục lease khi sự kiện chặn input ném lỗi, giữ trạng thái nhả nhất quán và cho phép mở lại panel sau khi OnOpen thất bại.
- CloseAll chỉ đóng đúng session đã chụp, tiếp tục dọn các panel còn lại khi callback đóng ném lỗi.
- Close luôn gọi OnClose sau khi yêu cầu hủy OpenToken; lỗi đồng thời được gộp thành AggregateException sau khi dọn session, stack và cover.
- Lỗi transition, OnHidden hoặc callback khi Dispose không còn bỏ dở việc ẩn, nhả cover hay hủy các panel còn lại của root.

### Nâng cấp

- Bỏ `UIManager`, `IUIManager`, prefab manager và `ObjectTypeMap`; dùng `UISdk.CreateAsync` với prefab đăng ký trong `Resources/RiseOnUISettings`.
- Đổi `PanelSession<TResult>` thành `UISession<TResult>`; người tạo panel gọi Dispose khi không còn cần instance, session chỉ để theo dõi.

- Khởi đầu pack từ code SkibidiUI chuyển từ ProjectTemplate, với namespace `RiseOn.UI`.
