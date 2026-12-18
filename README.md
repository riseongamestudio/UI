# RiseOn.UI

RiseOn.UI (`com.riseon.ui`, namespace `RiseOn.UI`) là pack quản lý giao diện uGUI cho Unity. API `UISdk` tạo và điều hướng Page/Popup, quản lý vòng đời panel, kết quả, transition, Back và chặn input; các nhóm `UIGroup` hỗ trợ nạp trước prefab qua Addressables. Trang **Project Settings > RiseOn > UI** cấu hình root prefab, catalog panel, nhóm và Back action, đồng thời kiểm lỗi trước khi build.

## Contents
- [Yêu cầu](#requirements)
- [Cài đặt](#installation)
- [Tổng quan](#overview)
- [Hướng dẫn nhanh](#quick-start)
- [Thành phần](#components)
- [Lịch sử thay đổi](#change-log)
- [Giấy phép](#license)

## Requirements
| Phụ thuộc | Cách có | Dùng cho |
|---|---|---|
| Unity 6000.7 | | Bản đang dùng để phát triển |
| `com.cysharp.unitask` 2.5.11 | Tự cài theo `package.json`, từ OpenUPM | Tác vụ bất đồng bộ |
| `com.annulusgames.lit-motion` 2.0.2 | Tự cài theo `package.json`, từ OpenUPM | Điều khiển animation bằng LitMotion |
| `com.riseon.transition` 2.0.1 | Tự cài theo `package.json`, từ registry RiseOn | Transition của phần tử UI |
| `com.riseon.core` 8.0.0 | Tự cài theo `package.json`, từ registry RiseOn | Tiện ích dùng chung |
| `com.riseon.core.ui` 3.0.0 | Tự cài theo `package.json`, từ registry RiseOn | Tiện ích UI |
| `com.riseon.serialization` 5.0.0 | Tự cài theo `package.json`, từ registry RiseOn | Dữ liệu map có thể serialize |
| `com.unity.ugui` 2.0.0 | Tự cài theo `package.json`, đi kèm Unity Editor | Thành phần uGUI và prefab UI |
| `com.unity.inputsystem` 1.19.0 | Tự cài theo `package.json`, từ Unity Registry | Đọc input Back |
| `com.unity.addressables` 2.10.4 | Tự cài theo `package.json`, từ Unity Registry | Nạp prefab và giữ tài nguyên theo instance/nhóm |
| TextMesh Pro Essential Resources (`Window > TextMeshPro > Import TMP Essential Resources`) | Cài tay trong project | Prefab Page/Popup của pack dùng font LiberationSans SDF |
| [Odin Inspector](https://odininspector.com) | Cài tay từ Asset Store | Thuộc tính Inspector của pack |

“Tự cài” là Package Manager tự lấy theo version từ Unity Registry và các registry khai trong manifest, cả khi cài pack bằng git URL.
Các package RiseOn lấy từ registry `https://upm.riseongamestudio.com` với scope `com.riseon`;
UniTask và LitMotion lấy từ OpenUPM (`https://package.openupm.com`) với scope `com.cysharp` và `com.annulusgames`.

Odin không có trên UPM nên phải cài vào project trước. Thiếu Odin thì project báo một lỗi từ `RiseOn.UI.Requirements`.

## Installation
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
    "com.riseon.ui": "2.0.9"
  }
}
```
<!-- /riseon:self-install -->

**Git URL**: phụ thuộc vẫn lấy theo version từ registry, nên manifest cần đủ hai registry như ví dụ trên;
các gói `com.riseon` (`com.riseon.core`, `com.riseon.core.ui`, `com.riseon.serialization`, `com.riseon.transition`)
lấy từ registry RiseOn, hoặc cài bằng git URL trước theo thứ tự này. *Package Manager → + → Add package from git URL*:

```
https://github.com/riseongamestudio/UI.git
```

**Thư mục local**: `"com.riseon.ui": "file:D:/path/to/UI"`.

## Overview
`UISdk` là điểm truy cập tạo panel và điều hướng. Root Overlay tự được tạo trước scene đầu tiên,
được giữ qua các scene và chứa bảy lớp, mỗi lớp là một Canvas con do `UIRoot` giữ tham chiếu. Page/Popup dùng lớp `panel`, còn lớp `raycastBlocker` chặn raycast (UIRoot xử lý chặn Back).
Người tạo instance chịu trách nhiệm gọi `Dispose()` khi không còn dùng.

Mở **Project Settings > RiseOn > UI** (hoặc menu **RiseOn/UI**). Trang gồm Issues, Root,
Elements, Groups và Input. Asset `RiseOnUISettings` được tạo trong `Assets/RiseOn/UI/Resources/`.
Elements đăng ký mỗi kiểu panel bằng một prefab nằm ngoài Resources; trang tự quản cấu hình nạp tài nguyên.
Issues hiển thị cấu hình thiếu hoặc lệch do sửa bên ngoài, có nút sửa; lỗi chặn build cho đến khi được xử lý.

### Root

Root là một prefab thường, có component `UIRoot` ở object gốc, Canvas Screen Space - Overlay và `CanvasScaler`. Trang settings chỉ có ô Prefab (để trống là root mặc định của pack),
nút **Create Variant** và các Issues của root. Click ô để chọn, bấm đôi để mở Prefab Mode; mọi chỉnh sửa root làm trong Prefab Mode như prefab khác.
Ô nhận mọi prefab có `UIRoot` ở object gốc, variant hay không. Nên bắt đầu bằng **Create Variant**: variant nhận thay đổi của root pack, gồm cả lớp mới ở bản sau, còn bản sao độc lập thì không (bản sao thiếu lớp mới sẽ bị báo lỗi). Để ô trống thì game dùng thẳng root của pack. Scene tích hợp tự cung cấp EventSystem.

`UIRoot` giữ sáu tham chiếu `Canvas` và một `RaycastBlocker`, theo thứ tự vẽ thiết kế từ dưới lên; `raycastBlocker` giữ component `RaycastBlocker`, Canvas nằm trên cùng GameObject:

| Lớp (field của `UIRoot`) | Sorting order | GraphicRaycaster |
|---|---|---|
| `floatTextLow` | 100 | không |
| `hud` | 200 | có |
| `panel` | 300 | có |
| `toast` | 400 | có |
| `busyIndicator` | 500 | có |
| `raycastBlocker` | 600 | có |
| `floatTextHigh` | 700 | không |

Mỗi Canvas lớp bật `overrideSorting`, dùng Sorting Layer Default. Khoảng cách 100 cho phép game đặt Canvas của mình giữa hai lớp: một Canvas Screen Space - Overlay có
`overrideSorting` và sorting order 350 vẽ trên `panel`, dưới `toast`, và nhận raycast theo cùng thứ tự đó. Root không có `GraphicRaycaster` riêng vì GraphicRaycaster chỉ thấy Graphic của Canvas chứa nó.
Mỗi lớp cũng giới hạn việc dựng lại Canvas trong chính nó: đổi một Graphic trong `toast` chỉ dựng lại batch của Canvas `toast`. Đo trên 7 lớp, mỗi lớp 400 Graphic: công việc dựng hình học và sắp xếp (`Canvas.GeometryJob`, `Canvas.SortJob`) thấp hơn khoảng 7 đến 19 lần so với khi cả bảy lớp dùng chung một Canvas.

Issues của root, tính trên prefab asset:

- **Chặn build:** prefab root mất; root không có `UIRoot`; một field lớp để trống hay trỏ ra ngoài root; `raycastBlocker` thiếu Canvas trên chính GameObject của nó; một lớp hoặc object cha của nó đang inactive; Canvas gốc không phải Overlay.
- **Chỉ cảnh báo:** các lớp không vẽ theo đúng thứ tự thiết kế (so (Sorting Layer, sorting order), phải tăng chặt theo thứ tự field; hai lớp bằng nhau hoặc thiếu `overrideSorting` tính là lệch). Hậu quả ví dụ: lớp chặn raycast nằm dưới panel thì không chặn được input lúc chuyển trang. Cảnh báo không chặn build, và lúc chạy prefab của game được dùng nguyên trạng.

Lúc chạy, nếu prefab root của game thiếu `UIRoot` hoặc có field lớp sai, `UIRoot` ghi lỗi nêu tên field rồi dùng root của pack. Build check đã chặn các lỗi này trước khi ra player.

Groups là các tập nạp trước, một element có thể thuộc nhiều nhóm. Đặt tên nhóm hợp lệ trong C# rồi
**Apply** ghi `Assets/RiseOn/UI/Generated/Groups.RiseOnUIGenerator.additionalfile` để sinh `UIGroup` vào assembly runtime; **Revert** lấy lại nhóm đã áp trên máy này.
Khi đổi tên, **Preview renames** liệt kê script bị ảnh hưởng; **Refactor** sửa script, rồi **Apply** cập nhật catalog.
Apply, Revert, Refactor và Move it không hoàn tác bytes file bằng Ctrl+Z. Native Undo vẫn hoàn tác dữ liệu serialized của UISettings (catalog, groups, root prefab và input); Undo dữ liệu UISettings sau Apply sẽ hiện lại trạng thái pending với Apply/Revert. Revert khôi phục authoring từ snapshot đã Apply; script đã Refactor cần hoàn tác bằng công cụ quản lý mã nguồn.
Input chỉnh Back bằng drawer InputAction của Input System. Action cũ thiếu tên cần bấm **Name Back action** trong Issues trước khi sửa binding.
Mọi lớp UI và ancestor phải active; Create từ chối Panel hoặc ancestor inactive và rollback nếu hierarchy bị tắt trong lúc khởi tạo.

## Quick start
Create a prefab derived from `Popup<TResult>` or `Page<TResult>`, then run `SetupEditor`
Assign the transition blocker and register the prefab from Elements.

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
`UISdk.Top`, `IsOpen<TPanel>()` and `CloseAll(until, instant)` query and close the panel stack.
`using var block = UISdk.BlockInput();` chặn chạm và Back đến khi mọi handle đã nhả.
`UISdk.BackAsync()` phân phát Back; Page một mình giữ nguyên. `InstantTransitions` chỉ dành cho test.
Nạp trước một nhóm đã Apply, ví dụ nhóm `Gameplay`:

```csharp
using var group = await UISdk.LoadGroupAsync(UIGroup.Gameplay, ct);
var popup = await UISdk.CreateAsync<ChoicePopup>(ct);
try {
    // Open and use the popup while this use case is active.
} finally {
    popup.Dispose();
}
```

Mỗi handle nhóm giữ một lượt nạp riêng; Dispose bản sao của cùng handle chỉ nhả một lần.
Mỗi instance cũng giữ lượt nạp riêng tới Dispose/Destroy, nên nhả nhóm không làm mất tài nguyên của
panel đang sống. CreateAsync tự nạp prefab nếu chưa nạp nhóm. Kiểu chưa đăng ký báo lỗi kèm tên kiểu
và đường trang settings.
Một group Addressables của pack dùng **PackTogether**; UIGroup chỉ là tập nạp trước, có thể giao nhau.
Nhả nhóm không hứa giải phóng RAM ngay: Unity giải phóng tài nguyên theo bundle, và các instance
hoặc lượt nạp khác vẫn có thể giữ bundle. PackTogether tránh nhân bản các dependency ngầm dùng chung
giữa panel. Chỉ chia thêm bundle khi có số đo.
Xung đột entry/group của game được báo ở đầu trang; Add/Remove không chiếm hoặc xóa entry ngoài pack.
Đổi tên nhóm theo Preview renames → Refactor (chỉ script đã xem) → Apply (catalog).
Revert chỉ phục hồi authoring, không hoàn tác script.
Plan không sửa dữ liệu serialized, dirty state, Undo, yêu cầu lưu hay file ngoài Library.
Cache SDK trong bộ nhớ và artifacts của Preview tại `Library/RiseOn/CodeRename` được phép: `build.rsp`, `Rename.dll`, `Rename.runtimeconfig.json`, `Microsoft.CodeAnalysis.dll`, `Microsoft.CodeAnalysis.CSharp.dll`, `request.json` và `response.json`. Preview hiển thị số reference mỗi file và tổng; scripts chỉ được ghi khi xác nhận **Refactor** trong hộp thoại (Cancel không ghi).
Ngoại lệ ngoài phạm vi pack: getter Settings của Addressables có thể migration cấu hình legacy một lần;
truy cập lại là idempotent. SDK 2.9.1 tính serialized `m_currentHash` khi FindAssetEntry cache lạnh,
nên pack resolve entry/folder bằng dữ liệu thô trong Plan. Apply lỗi sẽ phục hồi object, dirty state và bytes/file/meta đã chụp;
file mới tạo bị xóa cả khi native Undo chỉ để lại vỏ trên đĩa.
Trên runner desktop ẩn, Color/Gradient/Curve picker có thể tự đóng trước 450 ms;
smoke mở popup và guard lưu không chứng minh tương tác native kéo dài khi popup đã đóng.

## Components
| Thành phần | Vai trò |
|---|---|
| [UISdk, InputBlock](Runtime/UISdk.cs) | Tạo panel, điều hướng, truy vấn stack và chặn input |
| [UIRoot](Runtime/UIRoot.cs) | Root nội bộ, khởi tạo và quản lý stack |
| [UISettings](Runtime/UISettings.cs) | Asset catalog GUID/kiểu, nhóm và Back action |
| [Trang settings](Editor/UISettingsProvider.cs) | Cấu hình, kiểm tài nguyên và chặn build khi có lỗi |
| [UIGroupHandle](Runtime/Groups/UIGroupHandle.cs) | Handle giữ lượt nạp trước của nhóm |
| [Generator](Generator~/RiseOnUIGenerator.cs) | Sinh UIGroup từ tên nhóm đã Apply |
| [Root prefab](Runtime/Resources/RiseOnUIRoot.prefab) | Canvas Overlay mặc định với bảy Canvas lớp (sorting 100 đến 700), không chứa EventSystem |
| [UIElement](Runtime/Elements/UIElement.cs) | Transition và blocker trong lúc chuyển |
| [Panel](Runtime/Elements/Panels/Panel.cs), [UISession](Runtime/Elements/Panels/UISession.cs) | Vòng đời, token và kết quả |
| [Page](Runtime/Elements/Panels/Page/Page.cs), [Popup](Runtime/Elements/Panels/Popup/Popup.cs) | Trang che panel bên dưới và popup |

## Change log
Xem [CHANGELOG.md](CHANGELOG.md).

## License
MIT, xem [LICENSE.md](LICENSE.md).


Thay đổi qua trang setting lưu khi hết thao tác; Undo/Redo khi trang mở được DeferredSave ghi xuống đĩa. Đóng trang sẽ kết thúc nhập text và lưu settings/cấu hình tài nguyên hiện tại; sau khi đóng, Undo/Redo theo Unity (lưu khi Save Project).
