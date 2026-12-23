# Đọc Sách

Ứng dụng đọc sách EPUB cá nhân cho Windows. Chạy ngoại tuyến, không cần cài đặt, mọi dữ liệu nằm trong một thư mục.

## Máy cần có

- Windows 10 hoặc 11, bản 64-bit.
- .NET 10: **Desktop Runtime** để chạy, **SDK** để tự build. SDK đã gồm Desktop Runtime.
- Microsoft Edge WebView2 Runtime. Windows 11 thường có sẵn.

Kiểm tra .NET trong PowerShell:

```powershell
dotnet --list-sdks
dotnet --list-runtimes
```

Cần thấy một dòng `10.0.x` trong danh sách SDK và một dòng `Microsoft.WindowsDesktop.App 10.0.x`. Nếu chưa có:

```powershell
winget install Microsoft.DotNet.SDK.10
```

## Build bản portable

Mở PowerShell trong thư mục chứa `DocSach.slnx`:

```powershell
dotnet test
dotnet publish src/DocSach.App -c Release -o publish/DocSach
```

Lần đầu, `dotnet` tải các thư viện từ nuget.org. Kết quả nằm trong `publish\DocSach`. Chép cả thư mục này đến nơi bạn muốn dùng, ví dụ `D:\DocSach`, rồi chạy `DocSach.exe`.

Không đặt ứng dụng trong `Program Files`, vì ứng dụng cần ghi dữ liệu cạnh tệp exe.

## Sử dụng

- **Nhập sách:** nhấn "Nhập sách…" ở cuối cửa sổ (hoặc ở giữa khi thư viện còn trống), hay Ctrl+O, rồi chọn một hay nhiều tệp EPUB. Ứng dụng chép sách vào thư viện riêng, tệp gốc không bị thay đổi.
- **Mở sách:** nhấp đúp hoặc Enter. Nhấp chuột phải để sửa thông tin hoặc xóa.
- **Tô màu, ghi chú:** bôi đen chữ rồi chọn màu hoặc "Ghi chú". Nhấp vào đoạn đã tô để đổi màu, sửa hoặc xóa.
- **Tìm kiếm:** gõ không dấu sẽ tìm cả chữ có dấu, gõ có dấu thì tìm đúng dấu.

| Phím tắt | Thư viện | Khi đọc |
|---|---|---|
| Ctrl+F | Tìm trong thư viện | Tìm trong sách |
| Ctrl+O | Nhập sách | |
| Enter / F2 / Delete | Mở / sửa / xóa sách | |
| ← → , PgUp PgDn | | Chuyển trang |
| Ctrl+PgUp, Ctrl+PgDn | | Chuyển chương |
| Ctrl+T | | Mục lục |
| Ctrl+B | | Dấu trang và ghi chú |
| Ctrl+D | | Thêm hoặc bỏ dấu trang |
| Ctrl+ +, Ctrl+ −, Ctrl+0 | | Cỡ chữ |
| Ctrl+W | | Về thư viện |

## Dữ liệu

Tất cả nằm trong thư mục `data` cạnh `DocSach.exe`:

- `library.db`: danh sách sách, vị trí đọc, dấu trang, đoạn tô màu, ghi chú, cài đặt.
- `books`: mỗi cuốn một thư mục mang tên sách, chứa bản sao và ảnh bìa. Đổi tên sách trong ứng dụng thì thư mục đổi theo.
- `webview2`: bộ nhớ đệm của trình đọc.
- `error.log`: chỉ có khi ứng dụng gặp lỗi.

**Sao lưu hoặc chuyển máy:** đóng ứng dụng rồi chép cả thư mục `DocSach`.

**Cập nhật:** đóng ứng dụng, chép các tệp mới đè lên thư mục cũ và giữ nguyên `data`.

**Lưu ý:** xóa thư mục `DocSach` là xóa cả sách và ghi chú trong `data`.

## Giới hạn

- Chỉ đọc sách EPUB.
- Sách có khóa DRM không mở được.
- EPUB bố cục cố định (truyện tranh, sách ảnh) chưa hỗ trợ tô màu và đổi cỡ chữ.
- Tô màu và ghi chú lưu trong ứng dụng, không ghi vào tệp sách.

## Cấu trúc mã nguồn

- `src/DocSach.Core`: nhập sách, SQLite, dữ liệu đọc. Không phụ thuộc giao diện.
- `src/DocSach.App`: cửa sổ WPF. Thư mục `Reader` là trang đọc chạy trong WebView2.
- `src/DocSach.App/Reader/vendor`: foliate-js (commit `78914ae`). Mã không sửa đổi, chỉ lược bớt tệp không dùng, có kèm giấy phép.
- `tests/DocSach.Core.Tests`: kiểm thử tự động.
