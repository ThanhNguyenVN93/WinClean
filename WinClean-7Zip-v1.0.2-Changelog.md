# WinClean 7-Zip (`ArchiveManager`) — Tổng hợp cải tiến & sửa lỗi (v1.0.2)

Tài liệu tổng hợp toàn bộ các tính năng mới, cải tiến giao diện/hiệu năng, sửa lỗi và quy trình phát hành đã thực hiện cho **WinClean 7-Zip** (`src/WinClean.Tool.ArchiveManager`).

---

## 1. Đọc, Xem & Sửa tệp trực tiếp trong Archive
- **Mở tệp trực tiếp (`Enter` / Double-click)**: Trích xuất tạm tệp được chọn và mở bằng ứng dụng mặc định của Windows; nếu là Archive lồng (`.zip`, `.7z`, `.rar`, `.tar`, `.iso`...), mở tiếp ngay trong WinClean 7-Zip kèm nút **`⬅ Archive trước`** (`Backspace`) để quay lại Archive cha. Tự dọn thư mục tạm khi đóng ứng dụng.
- **Trình xem nhanh tích hợp (`F3` / `FileViewerForm.cs`)**:
  - Hỗ trợ **Text / Code / Log** (đổi bảng mã `UTF-8`, `UTF-16 LE`, `ANSI`, bật/tắt `Xuống dòng`, tìm kiếm `Ctrl+F`).
  - Tự động **pretty-print** tệp `.json` và `.xml`/`.config`.
  - Hỗ trợ xem **`Bảng CSV`** cho `.csv` / `.tsv`.
  - Hỗ trợ xem **Ảnh** (`.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`, `.ico`) và chế độ **Hex** cho tệp nhị phân.
  - Tự động tính và hiển thị **SHA256** của tệp đang xem, kèm nút **Mở bằng App mặc định** và **Lưu ra ngoài...**.
- **Sửa tệp & Tự động cập nhật (`F4` / `✎ Sửa (F4)`)**: Mở tệp bằng trình soạn thảo mặc định, theo dõi thay đổi qua `FileSystemWatcher` và hỏi cập nhật ngược lại đúng đường dẫn trong Archive (`7z u`).

## 2. Duyệt Archive chuẩn 7-Zip & Thao tác nhanh
- **Duyệt thư mục theo cấp + Breadcrumb**: Hiển thị thư mục (`📁`) trước tệp, có dòng `📁 ..` để lên cấp cha, và thanh **Breadcrumb** (`📦 archive.zip › src › Core`) bấm nhảy nhanh tới từng cấp thư mục.
- **Icon thật theo loại tệp & Sắp xếp cột (`ShellIconHelper.cs`)**: Lấy icon Windows theo phần mở rộng (`SHGetFileInfo`) và hỗ trợ bấm tiêu đề cột để sắp xếp.
- **Kéo-thả 2 chiều**:
  - Kéo tệp/thư mục từ bảng trong app thả ra Desktop/Explorer để giải nén nhanh mục chọn.
  - Kéo tệp/thư mục từ ngoài thả vào tab `Giải nén & Test` để thêm thẳng vào đúng thư mục con đang mở trong Archive.
- **Tạo thư mục mới (`F7`)**, **Đổi tên (`F2` / `7z rn`)**, **Thuộc tính (`Alt+Enter`)**, **Menu chuột phải** đầy đủ và ô **Lọc nhanh** trong Archive.

## 3. Bảo mật, Mật khẩu & Giải nén thông minh
- **Hộp thoại nhập mật khẩu tự động**: Tự bật khi mở Archive mã hóa tên tệp (như `.7z -mhe`) hoặc khi đọc tệp được mã hóa bên trong.
- **Quản lý mật khẩu hay dùng (`PasswordStore.cs` — DPAPI)**: Nút `🔑` lưu danh sách mật khẩu quen thuộc (mã hóa theo tài khoản Windows bằng `CryptProtectData`) và tự động thử trước khi hỏi người dùng.
- **Quét Virus bằng Windows Defender (`DefenderScanner.cs`)**:
  - Chuột phải chọn **`🛡 Quét Virus (Windows Defender)`** (`MpCmdRun.exe`).
  - Tự động quét và hiện cảnh báo bảo mật trước khi chạy các tệp thực thi/script (`.exe`, `.bat`, `.cmd`, `.ps1`, `.vbs`, `.js`, `.msi`, `.scr`, `.reg`...).
- **Giải nén thông minh (`⚡ Thông minh` & `--extract-smart`)**:
  - Tự kiểm tra cấu trúc gốc của Archive: nếu chỉ có 1 thư mục gốc → giải nén thẳng; nếu nhiều tệp rời rạc → tự tạo thư mục con cùng tên Archive.
  - Đã tích hợp thêm vào menu chuột phải Windows Explorer (`ShellIntegration.cs`).
  - Bổ sung tùy chọn **`Mở thư mục sau giải nén`** và **`Xóa Archive sau giải nén`**.
- **Cứu dữ liệu Archive hỏng (`🚑 Cứu dữ liệu`)**: Khi giải nén tổng gặp lỗi CRC/hỏng giữa chừng, tự động chuyển sang trích xuất từng tệp một để cứu tối đa các tệp còn nguyên.

## 4. Công cụ Pro, Nén & Tối ưu
- **Tạo tệp tự giải nén `.exe` (SFX)**: Nhúng `7z.sfx` (từ 7-Zip 26.04 x64 & x86) vào `Engine\`, thêm checkbox **`Tự giải nén (.exe SFX)`** ở Tab Nén (`-sfx7z.sfx`).
- **Hồ sơ nén nhanh & Bộ lọc loại trừ Dev**:
  - Dropdown preset: *Siêu nén (7z Ultra + Solid)*, *Tương thích tối đa (ZIP)*, *Chia 25MB gửi Mail/Zalo*, *Backup nhanh (Fastest)*.
  - Checkbox **`Loại trừ Dev`** (`node_modules`, `.git`, `bin`, `obj`, `.vs`, `__pycache__`) và ô **`Loại trừ thêm`** (`*.log;*.tmp`...).
- **Thống kê dung lượng (`📊 Thống kê` / `ArchiveStatsForm.cs`)**: Phân tích theo loại tệp, theo thư mục gốc, và Top 50 tệp nặng nhất.
- **Tab `So sánh & Tách/Ghép`**:
  - **So sánh 2 Archive (Diff)**: Liệt kê tệp mới thêm, đã xóa, đã sửa (khác Size/CRC).
  - **Tách / Ghép tệp lớn**: Tách nhị phân `.001`, `.002`... và ghép lại từ `.001`.
  - **Xử lý hàng loạt**: Giải nén hàng loạt nhiều Archive vào thư mục riêng và đổi hàng loạt `.zip`/`.rar`/`.tar`... sang `.7z`.
- **Chạy nền (`BelowNormal` CPU), Hẹn giờ tắt máy & Tự lưu cấu hình (`ArchivePrefs.cs`)**:
  - Tự động lưu và khôi phục các thiết lập người dùng vào `%LocalAppData%\WinClean\7z-prefs.json` (có fallback về mặc định nếu thiếu/lỗi file).

## 5. Sửa lỗi giao diện & Hiệu năng
- **Sửa lỗi nhòe/chồng chữ khi kéo cột bảng**: Bật `DoubleBuffered = true` cho `DataGridView` và thay `SelectionBackColor` bán trong suốt bằng màu đục `Color.FromArgb(30, 52, 88)`.
- **Sửa hiển thị `&` thành gạch chân (`_Test`, `_Benchmark`)**: Đặt `UseMnemonic = false` cho nút tab và nút bấm.
- **Sửa tràn/cắt checkbox và cột `Mã hóa`**: Bật `WrapContents = true` cho thanh nút thao tác và đặt `MinimumWidth = 64` cho cột `Mã hóa`.
- **Tối ưu tốc độ khởi động**: Publish với `PublishReadyToRun=true` và `EnableCompressionInSingleFile=true`.

## 6. Triển khai & GitHub Flow
- **Bản đã cập nhật trên máy**:
  - `D:\code\Cleanup_Tools\WinCleanPortable\Tools\ArchiveManager.exe`
  - `C:\Users\kiemt\AppData\Local\Programs\WinClean 7-Zip\ArchiveManager.exe` (kèm menu chuột phải Explorer `--extract-smart`)
  - `C:\Users\kiemt\OneDrive\Desktop\New folder\Apps\ArchiveManager.exe` & `Apps\Tools\ArchiveManager.exe`
- **GitHub (`ThanhNguyenVN93/WinClean-7Zip`)**:
  - Bump version lên `1.0.2`, merge PR #1 (`feat/v1.0.2-reader-pro-sfx` → `main`) và đẩy tag `v1.0.2` kích hoạt workflow `Build and Release WinClean 7-Zip`.
