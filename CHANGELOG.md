## [2.0.8] - 2026-12-18

- Publish the English contribution guide and keep the Odin Inspector 4.1 gate explicit.

# Lịch sử thay đổi

Mọi thay đổi đáng kể của `com.riseon.ui` được ghi ở đây. Định dạng theo
[Keep a Changelog](https://keepachangelog.com/vi/1.1.0/), đánh số theo
[Semantic Versioning](https://semver.org/lang/vi/).

# Lịch sử thay đổi

## [Unreleased]

## [2.0.7] - 2026-12-18

- Release with the exclusive `ODIN_INSPECTOR_4_1` gate and current UPM validation.



## [2.0.4] - 2026-12-18

- Publish with the corrected Odin 4.1 release tooling and the exclusive `ODIN_INSPECTOR_4_1` gate.



## [2.0.3] - 2026-12-18

- Release the exclusive `ODIN_INSPECTOR_4_1` gate using the corrected UPM tooling.



- Require the licensed Odin Inspector 4.1 symbol `ODIN_INSPECTOR_4_1` exclusively.

## [2.0.2] - 2026-12-18

- Normalize the Odin Inspector 4.1 symbol gate across source and tests.

## [2.0.1] - 2026-12-18

### Fixes

- Định danh rõ kiểu `RiseOn.Transition.Transition` để tránh xung đột giữa namespace và kiểu khi consumer compile trên Unity 6.7.

## [2.0.0] - 2026-12-18

### Nâng cấp

- Nâng Unity tối thiểu lên 6000.7 và đổi dependency sang Core, Transition, Serialization hiện hành.
- Loại bỏ toàn bộ namespace và package ID cũ khỏi source, asmdef và prefab serialized references.

### Additions

- Trang Project Settings > RiseOn > UI có Issues, Root, Elements, Groups và Input; ô root prefab, tạo root variant và Issues của root; root được chỉnh trong Prefab Mode.
- Catalog màn hình theo kiểu panel và GUID prefab; cấu hình tài nguyên Addressables 2.10.4 được pack quản lý, thay đổi từ bên ngoài được báo lỗi kèm nút sửa và chặn build.
- Nhóm nạp trước nhiều-nhiều với elements, tên được sinh thành enum `UIGroup` bằng source generator; Apply/Revert giữ số nhóm bền và Preview renames và Refactor riêng hỗ trợ đổi tên trong script.
- `UISdk.LoadGroupAsync` trả `UIGroupHandle` có đếm, Dispose idempotent theo từng handle; mỗi instance giữ lượt tài nguyên riêng đến Dispose/Destroy để vẫn dùng được sau khi nhả nhóm.
- `UISdk` là mặt API tạo panel ẩn, đọc `Top`/`IsOpen`, đóng snapshot bằng `CloseAll` và chặn chạm/Back bằng handle `BlockInput` có đếm và sự kiện đổi trạng thái.
- Root nội bộ `UIRoot` tự dựng trước scene, reset static khi tắt Domain Reload, nạp settings từ Resources và kiểm `UIRoot` và bảy tham chiếu lớp của root prefab Overlay.
- `UISession` and `UISession<TResult>` allow multiple waiters for Shown and Hidden, completing results deterministically.
- Panel có `OnOpen`, `OnClose`, `OpenToken`; Close hủy token trước OnClose, Dispose dọn ngay và chịu được gọi lặp hoặc Destroy từ bên ngoài.
- Back từ InputAction, UISdk và panel dùng chung luật chặn input, nuốt khi đang chuyển hoặc đang chờ OnBackAsync; Page một mình không đóng.
- Giữ thuật toán page cover và nhả về rest khi ẩn xong; SetupEditor tự gán transition blocker.

### Fixes
- Đặt file Groups dưới `Assets/RiseOn/UI/Generated/`, dùng Core 8.0.0 và tooling có consumer/import gate.
- Preview renames hiển thị số reference mỗi file và tổng từ CodeRename 5.1.0; Refactor hỏi xác nhận trước khi ghi scripts, Cancel giữ nguyên dữ liệu.
- Nâng dependency Core lên 8.0.0 và Core UI lên 3.0.0; guard kiểm từng Plan hợp lệ, trang hiện lại Apply/Revert ngay sau Undo.
- Thao tác catalog và tài nguyên kiểm tra toàn bộ đối tượng trước khi sửa; định danh mơ hồ hủy cả thao tác. Move lần đầu gộp tạo group, schema, ownership và chuyển entry trong một Undo.
- Apply/Refactor và Move settings ghi file trực tiếp, không giữ receipt trên Undo stack; Revert khôi phục authoring từ snapshot. Apply lỗi phục hồi object, dirty state, bytes và xóa file/meta mới tạo. Callback cũ hủy khi trang đóng hoặc nguồn không còn khớp.
- Plan đọc dữ liệu thô thay getter Name/Guid và FindAssetEntry của Addressables có ghi serialized; Create Variant giữ reference qua Undo/Redo, và hàng Groups không giữ asset qua shared closure.
- Create từ chối Panel hoặc ancestor inactive, rollback khi hierarchy bị tắt trong lúc khởi tạo để không giữ tài nguyên của clone chưa từng active.
- Undo Repair giữ nguyên schema đã có trên đĩa khi nối lại reference, tạo group tránh ghi đè file cũ đã mất reference; Revert nhóm vẫn dùng được khi tên authoring không hợp lệ.
- Root mất hiện rõ Missing. Input giữ drawer qua các lượt vẽ, và số element dùng đúng số ít/số nhiều.
- Tài nguyên UI dùng một group PackTogether có GUID sở hữu bền; Add/Remove không chiếm entry của game và validator chỉ đọc chặn build khi group, schema hoặc entry lệch.
- Create giữ lượt nạp qua toàn bộ khởi tạo và rollback clone khi hủy hoặc root dừng; nhóm lỗi chỉ nhả lượt của caller đó.
- Add và prebuild từ chối prefab thiếu script, panel ở con/nhiều panel hoặc kiểu chỉ có trong Editor; Undo xóa element phục hồi cả catalog, entry và membership.
- Trang settings thiếu asset hiện nút Create; đổi metadata và refactor chỉ qua hành động riêng.
- Chuyển entry tài nguyên từ group game sang group UI lưu cả hai group; Undo/Redo cập nhật cả hai asset trên đĩa.
- Group tài nguyên mới chỉ được gắn một lần vào cấu hình Addressables để build content không tạo bundle trùng.
- Refactor từ chối preview cũ khi file hoặc cấu hình assembly thay đổi, kể cả chuyển caller bằng asmref.
- Back action mới có tên ngay khi tạo; action cũ thiếu tên hiện nút sửa riêng, mở trang settings không đổi action hay binding.
- Dispose chỉ lấy DismissResult khi chưa có kết quả, trước callback đóng; getter ném vẫn hoàn tất Result bằng lỗi, hủy token, gỡ cover/stack và hủy instance.
- Open từ callback đóng của chính panel ném InvalidOperationException; mở lại sau khi Close kết thúc vẫn được hỗ trợ.
- InputBlockedChanged phát tuần tự cho từng listener; rollback lease phát trạng thái bù và gộp lỗi listener sau khi thông báo hoàn tất.
- Khôi phục lease khi sự kiện chặn input ném lỗi, giữ trạng thái nhả nhất quán và cho phép mở lại panel sau khi OnOpen thất bại.
- CloseAll chỉ đóng đúng session đã chụp, tiếp tục dọn các panel còn lại khi callback đóng ném lỗi.
- Close luôn gọi OnClose sau khi yêu cầu hủy OpenToken; lỗi đồng thời được gộp thành AggregateException sau khi dọn session, stack và cover.
- Lỗi transition, OnHidden hoặc callback khi Dispose không còn bỏ dở việc ẩn, nhả cover hay hủy các panel còn lại của root.

### Thay đổi root

- `UIRoot` giữ sáu tham chiếu `Canvas` và một `RaycastBlocker` (`floatTextLow`, `hud`, `panel`, `toast`, `busyIndicator`, `raycastBlocker`, `floatTextHigh`), thay cho `UILayer` và `UILayerKind` đã bỏ. Mỗi lớp là Canvas con có `overrideSorting`, sorting order 100 đến 700 trong root của pack, và GraphicRaycaster trên `hud`, `panel`, `toast`, `busyIndicator`, `raycastBlocker`; root không còn GraphicRaycaster.
- Root thiếu `UIRoot` hoặc có field lớp sai được báo lỗi nêu tên field rồi thay bằng root của pack; không còn tự thêm `UIRoot` hay `RaycastBlocker`. Thứ tự lớp không được kiểm lúc chạy.
- Trang settings bỏ việc chỉnh root trong trang (cây, Inspector nhúng, nút Open Prefab dưới ô); root chỉnh trong Prefab Mode, bấm đôi ô để mở. Ô nhận mọi prefab có `UIRoot` ở object gốc, không còn lọc theo variant.
- Issues của root: chặn build khi thiếu `UIRoot`, field lớp trống hoặc ngoài root, `raycastBlocker` thiếu Canvas trên chính GameObject của nó, lớp inactive; chỉ cảnh báo khi lớp không vẽ đúng thứ tự thiết kế.

### Nâng cấp

- Bỏ danh sách prefab tham chiếu trực tiếp trong UISettings; đăng ký prefab trong Elements của trang settings và sửa các Issues trước khi build.
- Bỏ `UIManager`, `IUIManager`, prefab manager và `ObjectTypeMap`; dùng `UISdk.CreateAsync` với prefab đăng ký trong `Resources/RiseOnUISettings`.
- Rename `PanelSession<TResult>` to `UISession<TResult>` and dispose panel instances when they are no longer needed.

- Khởi đầu pack từ code SkibidiUI chuyển từ ProjectTemplate, với namespace `RiseOn.UI`.
