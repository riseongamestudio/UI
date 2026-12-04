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
| `com.unity.inputsystem` 1.19.0 | Tự cài theo `package.json`, từ Unity Registry | Đọc input trong UIManager |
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

Nội dung sẽ được bổ sung trong các giai đoạn sau.

## Hướng dẫn nhanh

Nội dung sẽ được bổ sung trong các giai đoạn sau.

## Thành phần

Nội dung sẽ được bổ sung trong các giai đoạn sau.

## Lịch sử thay đổi

Xem [CHANGELOG.md](CHANGELOG.md).

## Giấy phép

MIT, xem [LICENSE.md](LICENSE.md).
