# RiseOn.UI

Package `com.riseon.ui`, namespace `RiseOn.UI`. Nội dung giới thiệu sẽ được bổ sung trong các giai đoạn sau.

## Mục lục

- [Yêu cầu](#yêu-cầu)
- [Cài đặt](#cài-đặt)
- [Tổng quan](#tổng-quan)
- [Hướng dẫn nhanh](#hướng-dẫn-nhanh)
- [Thành phần](#thành-phần)
- [Lịch sử thay đổi](#lịch-sử-thay-đổi)
- [Giấy phép](#giấy-phép)

## Yêu cầu

| Phụ thuộc | Cách có | Dùng cho |
|---|---|---|
| Unity 6000.3 | | Bản đang dùng để phát triển |
| `com.cysharp.unitask` 2.5.11 | Tự cài theo `package.json`, từ OpenUPM | Tác vụ bất đồng bộ |
| `com.annulusgames.lit-motion` 2.0.2 | Tự cài theo `package.json`, từ OpenUPM | Điều khiển animation bằng LitMotion |
| `com.riseon.transitions` 1.0.0 | Tự cài theo `package.json`, từ registry RiseOn | Transition của phần tử UI |
| `com.riseon.utils` 4.0.2 | Tự cài theo `package.json`, từ registry RiseOn | Tiện ích dùng chung |
| `com.riseon.utils.ui` 1.1.0 | Tự cài theo `package.json`, từ registry RiseOn | Tiện ích UI |
| `com.riseon.serializables` 2.0.2 | Tự cài theo `package.json`, từ registry RiseOn | Dữ liệu map có thể serialize |
| `com.unity.ugui` 2.0.0 | Tự cài theo `package.json`, đi kèm Unity Editor | Thành phần uGUI và prefab UI |
| `com.unity.inputsystem` 1.19.0 | Tự cài theo `package.json`, từ Unity Registry | Đọc input Back |
| TextMesh Pro Essential Resources (`Window > TextMeshPro > Import TMP Essential Resources`) | Cài tay trong project | Prefab Page/Popup của pack dùng font LiberationSans SDF |
| [Odin Inspector](https://odininspector.com) | Cài tay từ Asset Store | Thuộc tính Inspector của pack |

“Tự cài” là Package Manager tự lấy theo version từ Unity Registry và các registry khai trong manifest, cả khi cài pack bằng git URL.
Các package RiseOn lấy từ registry `https://upm.riseongamestudio.com` với scope `com.riseon`;
UniTask và LitMotion lấy từ OpenUPM (`https://package.openupm.com`) với scope `com.cysharp` và `com.annulusgames`.

Odin không có trên UPM nên phải cài vào project trước. Thiếu Odin thì project báo một lỗi từ `RiseOn.UI.Requirements`.

## Cài đặt

Project phải import TMP Essential Resources qua `Window > TextMeshPro > Import TMP Essential Resources` trước khi dùng các prefab của pack.

**Registry RiseOn** (khuyên dùng): thêm registry RiseOn với scope `com.riseon` và OpenUPM với scope
`com.cysharp`, `com.annulusgames` vào `Packages/manifest.json`, rồi thêm package:

<!-- riseon:self-install -->
```json
{
  "scopedRegistries": [
    {
      "name": "RiseOn",
      "url": "https://upm.riseongamestudio.com",
      "scopes": ["com.riseon"]
    },
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": ["com.cysharp", "com.annulusgames"]
    }
  ],
  "dependencies": {
    "com.riseon.ui": "1.0.0"
  }
}
```
<!-- /riseon:self-install -->

**Git URL**: phụ thuộc vẫn lấy theo version từ registry, nên manifest cần đủ hai registry như ví dụ trên;
các gói `com.riseon` (`com.riseon.utils`, `com.riseon.utils.ui`, `com.riseon.serializables`, `com.riseon.transitions`)
lấy từ registry RiseOn, hoặc cài bằng git URL trước theo thứ tự này. *Package Manager → + → Add package from git URL*:

```
https://github.com/riseongamestudio/UI.git
```

**Thư mục local**: `"com.riseon.ui": "file:D:/path/to/UI"`.

## Tổng quan

`UISdk` là điểm truy cập tạo panel và điều hướng. Root Overlay tự được tạo trước scene đầu tiên,
được giữ qua các scene và chứa bảy `UILayer`. Phase 2 dùng Stack và Blocker; các lớp còn lại đang rỗng.
Người tạo instance chịu trách nhiệm gọi `Dispose()` khi không còn dùng.

Đăng ký mỗi kiểu panel bằng một prefab trong `elements` của asset `UISettings` tại
`Resources/RiseOnUISettings.asset`. Không có asset thì dùng cấu hình rỗng và root mặc định của pack.
Có thể chỉ định root prefab riêng, với đúng một lớp cho mỗi `UILayerKind`; root sai lớp sẽ được thay bằng root mặc định.
Chỉ hỗ trợ Canvas Screen Space - Overlay. Scene tích hợp tự cung cấp EventSystem.
Trang cấu hình sẽ được bổ sung ở giai đoạn sau.

## Hướng dẫn nhanh

Tạo prefab của lớp kế thừa `Popup<TResult>` hoặc `Page<TResult>`, chạy nút `SetupEditor`
để gán transition blocker, rồi đăng ký prefab trong settings. Ví dụ với một `ChoicePopup : Popup<int>` đã đăng ký:

```csharp
var popup = await UISdk.CreateAsync<ChoicePopup>(ct);
try {
    var session = popup.Open();
    await session.Shown;
    // The popup's buttons call Close(value) or Close().
    var result = await session.Result;
    await session.Hidden;
} finally {
    popup.Dispose();
}
```

`Result` hoàn tất ngay khi đóng; `Shown` và `Hidden` trả false khi bị ngắt. Mỗi lần mở lại tạo session mới.
`OnOpen`, `OnClose` và `OpenToken` phục vụ công việc theo vòng mở; Close hủy token trước OnClose.
`UISdk.Top`, `IsOpen<TPanel>()` và `CloseAll(until, instant)` truy vấn/đóng stack; `until` không bị đóng.
`using var block = UISdk.BlockInput();` chặn chạm và Back đến khi mọi handle đã nhả.
`UISdk.BackAsync()` phân phát Back; Page một mình giữ nguyên. `InstantTransitions` chỉ dành cho test.
Hướng dẫn đầy đủ sẽ được bổ sung ở Phase 7.

## Thành phần

| Thành phần | Vai trò |
|---|---|
| [UISdk, InputBlock](Runtime/UISdk.cs) | Tạo panel, điều hướng, truy vấn stack và chặn input |
| [UIRoot](Runtime/UIRoot.cs) | Root nội bộ, khởi tạo và quản lý stack |
| [UISettings](Runtime/UISettings.cs) | Asset đăng ký prefab và Back action |
| [UILayer](Runtime/Layers/UILayer.cs), [UILayerKind](Runtime/Layers/UILayerKind.cs) | Đánh dấu bảy lớp, giữ thứ tự vẽ do prefab đặt |
| [Root prefab](Runtime/Resources/RiseOnUIRoot.prefab) | Canvas Overlay mặc định, không chứa EventSystem |
| [UIElement](Runtime/Elements/UIElement.cs) | Transition và blocker trong lúc chuyển |
| [Panel](Runtime/Elements/Panels/Panel.cs), [UISession](Runtime/Elements/Panels/UISession.cs) | Vòng đời, token và kết quả |
| [Page](Runtime/Elements/Panels/Page/Page.cs), [Popup](Runtime/Elements/Panels/Popup/Popup.cs) | Trang che panel bên dưới và popup |

## Lịch sử thay đổi

Xem [CHANGELOG.md](CHANGELOG.md).

## Giấy phép

MIT, xem [LICENSE.md](LICENSE.md).
