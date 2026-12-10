# Secondhand Marketplace (Re:Market)

Website mua bán đồ đã qua sử dụng (C2C) hướng tới tiêu dùng tuần hoàn — Đồ án môn học **Lập trình Web**.

> **Giảng viên hướng dẫn:** Th.S Lưu Toàn Định  
> **Nền tảng:** ASP.NET Core MVC (.NET 10) · SQL Server · Entity Framework Core (Data-first) · Bootstrap 5 · Docker

---

## Mục lục

- [1. Tổng quan dự án](#1-tổng-quan-dự-án)
- [2. Công nghệ sử dụng](#2-công-nghệ-sử-dụng)
- [3. Tính năng chính](#3-tính-năng-chính)
- [4. Cấu trúc thư mục](#4-cấu-trúc-thư-mục)
- [5. Hướng dẫn cài đặt và chạy ứng dụng](#5-hướng-dẫn-cài-đặt-và-chạy-ứng-dụng)
  - [5.1. Yêu cầu hệ thống](#51-yêu-cầu-hệ-thống)
  - [5.2. Khởi tạo cơ sở dữ liệu (SQL Server)](#52-khởi-tạo-cơ-sở-dữ-liệu-sql-server)
  - [5.3. Cách 1: Chạy trực tiếp trên máy Local (.NET CLI / Visual Studio)](#53-cách-1-chạy-trực-tiếp-trên-máy-local-net-cli--visual-studio)
  - [5.4. Cách 2: Chạy bằng Docker Compose](#54-cách-2-chạy-bằng-docker-compose)
  - [5.5. Chạy kiểm thử (Unit Tests)](#55-chạy-kiểm-thử-unit-tests)
- [6. Tài khoản demo (Seed Local)](#6-tài-khoản-demo-seed-local)
- [7. Thành viên nhóm](#7-thành-viên-nhóm)
- [8. Tài liệu tham khảo & Ghi chú phát triển](#8-tài-liệu-tham-khảo--ghi-chú-phát-triển)

---

## 1. Tổng quan dự án

**Secondhand Marketplace (Re:Market)** là nền tảng thương mại điện tử C2C cho phép người dùng đăng bán, tìm kiếm, đấu giá và giao dịch các mặt hàng đã qua sử dụng một cách an toàn nhờ hệ thống kiểm duyệt và phân xử tập trung.

- **Mô hình phân quyền đơn giản:** Chỉ gồm 2 vai trò `USER` và `ADMIN`. Một tài khoản `USER` có thể vừa mua hàng, vừa mở tối đa **01 cửa hàng** (`CuaHang`) để bán hàng.
- **Song ngữ:** Hỗ trợ chuyển đổi giao diện Tiếng Việt (`vi`) và Tiếng Anh (`en`).
- **Kiến trúc:** ASP.NET Core MVC kết hợp tầng `Service` và SQL Server (Stored Procedures, Functions, Views, Triggers). Không sử dụng ASP.NET Identity; mật khẩu được băm bằng **BCrypt**.

---

## 2. Công nghệ sử dụng

| Thành phần | Công nghệ / Thư viện |
|---|---|
| **Backend** | ASP.NET Core MVC (`.NET 10`), C#, BackgroundService (`AuctionBackgroundService`) |
| **Database & ORM** | Microsoft SQL Server, Entity Framework Core 10 (`SqlServer` theo hướng Data-first) |
| **Frontend** | Razor Views (`.cshtml`), Bootstrap 5, Bootstrap Icons, jQuery, jQuery Validation, Chart.js |
| **Xác thực & Bảo mật** | Cookie Authentication (MVC), JWT Bearer HMAC-SHA256 (`/api/...`), `BCrypt.Net-Next`, OAuth (Google, Facebook) |
| **Tích hợp & Tiện ích** | Anthropic Messages API (AI Chatbox & kiểm duyệt), Gmail SMTP (OTP), VietQR / VNPay (sandbox), `QRCoder`, `SkiaSharp`, Swagger (`Swashbuckle.AspNetCore`) |
| **Cache & Lưu trữ (tùy chọn)** | Redis (`StackExchangeRedis` cho cache & Data Protection), S3-compatible Storage (`AWSSDK.S3`) |
| **Container & Test** | Docker, Docker Compose, xUnit + `Microsoft.EntityFrameworkCore.InMemory` |

---

## 3. Tính năng chính

### Khách vãng lai & Người mua (Buyer)
- **Tìm kiếm & Khám phá:** Tìm kiếm không dấu, lọc theo danh mục, khoảng giá, tình trạng sản phẩm, khu vực (tỉnh/phường), sắp xếp; xem chi tiết sản phẩm, bình luận/hỏi đáp, theo dõi shop, lưu danh sách yêu thích.
- **Giỏ hàng & Thanh toán:** Giỏ hàng tự động gom nhóm theo từng Shop; hỗ trợ áp dụng Voucher Shop và Voucher Sàn; thanh toán COD, chuyển khoản VietQR / VNPay (sandbox), hoặc **Gặp trực tiếp** xác thực bằng mã OTP.
- **Đấu giá trực tuyến:** Tham gia đặt giá, theo dõi lịch sử đấu giá; hệ thống tự động quét và chốt phiên hết giờ theo chu kỳ (`Auction:SweepSeconds`).
- **Hậu mãi & An toàn:** Theo dõi trạng thái đơn hàng, đánh giá sản phẩm, gửi báo cáo vi phạm hoặc tạo tranh chấp (kèm upload bằng chứng).
- **Trợ lý AI:** Chatbox AI tư vấn tìm kiếm và gợi ý sản phẩm.

### Người bán (Seller / Shop)
- **Quản lý cửa hàng:** Đăng ký mở shop, cập nhật thông tin cửa hàng, quản lý tài khoản ngân hàng nhận thanh toán.
- **Đăng bán & Khuyến mãi:** Đăng sản phẩm thường hoặc sản phẩm đấu giá; hỗ trợ AI gợi ý mô tả/giá; tạo và quản lý Voucher của Shop.
- **Xử lý đơn hàng:** Xác nhận đơn, cập nhật trạng thái giao hàng / mã vận đơn, xác nhận đã nhận tiền chuyển khoản hoặc chốt lịch hẹn gặp trực tiếp OTP.
- **Ví Shop & Đối soát:** Theo dõi doanh thu, đối soát hoa hồng sàn và gửi yêu cầu rút tiền.

### Quản trị viên (`ADMIN` — Area `/Admin`)
- **Dashboard & Giám sát:** Thống kê tổng quan doanh thu, đơn hàng, phiên đấu giá, giám sát giao dịch gặp trực tiếp.
- **Kiểm duyệt Hybrid 2 tầng:** Quét từ khóa cấm tự động kết hợp AI LLM phân tích ngữ cảnh/hình ảnh trước khi duyệt đăng sản phẩm.
- **Quản lý người dùng & Danh mục:** Khóa/mở khóa tài khoản `USER` hoặc cửa hàng (có lý do; không cho phép khóa `ADMIN`); xử lý khiếu nại mở khóa tài khoản; quản lý danh mục, tình trạng sản phẩm, banner, từ khóa cấm, Voucher sàn và cấu hình AI.
- **Phân xử & Tài chính:** Giải quyết tranh chấp (hoàn tiền / giải ngân), xử lý báo cáo vi phạm & báo cáo kỹ thuật, cấu hình mức hoa hồng và duyệt yêu cầu rút tiền của Shop.
- **Nhật ký & Thông báo:** Ghi nhận nhật ký thao tác hệ thống qua `dbo.sp_GhiNhatKy`, lọc theo người dùng, hành động, thời gian.

### REST API (`/api/...` & `/api/v1/...`)
- Hỗ trợ xác thực JWT (`/api/auth/login`) và các endpoint cho sản phẩm, danh mục, giỏ hàng, đơn hàng, đấu giá, khuyến mãi, cửa hàng, kiểm duyệt, AI Chatbox.
- Cung cấp endpoint kiểm tra sức khỏe hệ thống: `/health/live` và `/health/ready`.

---

## 4. Cấu trúc thư mục

```text
Secondhand-Marketplace/
├── Secondhand-Marketplace.sln        # File solution chính
├── Dockerfile                        # Multi-stage build (.NET 10 SDK -> ASP.NET Runtime)
├── docker-compose.yml                # Cấu hình chạy container web & volumes
├── .env.example                      # Mẫu biến môi trường cho Docker
├── database/                         # Script SQL Server (schema, SP, trigger, seed)
│   ├── 01_create_database.sql ... 14_product_quantity.sql
│   ├── migrations/                   # Script migration nâng cấp DB có dữ liệu
│   ├── run-db.bat                    # Khởi tạo database mới
│   └── reset-db.bat                  # Xóa và tạo lại database (chỉ dùng dev/test)
├── docs/                             # Sơ đồ phân tích (UseCase, BFD, DFD, ERD) & tài liệu kỹ thuật
├── src/
│   └── SecondHandMarketplace.Web/    # Project Web ASP.NET Core MVC chính
│       ├── Areas/
│       │   ├── Admin/                # Phân hệ quản trị (/Admin)
│       │   └── User/                 # Phân hệ người mua & người bán (/User)
│       ├── Controllers/              # MVC Controllers & REST API (/api, /api/v1)
│       ├── Models/                   # Entities (EF Core) & ViewModels
│       ├── Services/                 # Tầng xử lý nghiệp vụ & Background Services
│       ├── Views/                    # Razor Views công khai & Layout dùng chung
│       ├── wwwroot/                  # CSS, JS, hình ảnh, uploads local
│       ├── Common/ & Security/       # Helpers, BCrypt, JWT, phân quyền
│       └── Program.cs                # Cấu hình DI, Auth, Middleware, Routing
└── tests/
    └── SecondHandMarketplace.Tests/  # Unit tests (xUnit + EF Core InMemory)
```

---

## 5. Hướng dẫn cài đặt và chạy ứng dụng

### 5.1. Yêu cầu hệ thống

- **.NET 10 SDK** (nếu chạy trực tiếp trên máy)
- **SQL Server** (Developer hoặc Express) và công cụ dòng lệnh `sqlcmd` trong `PATH`
- **Visual Studio** hỗ trợ .NET 10 hoặc **VS Code + C# Dev Kit**
- **Docker Desktop** (nếu chạy qua Docker Compose)

### 5.2. Khởi tạo cơ sở dữ liệu (SQL Server)

Mở terminal tại thư mục `database/` và chạy:

```bat
run-db.bat
```

- Mặc định kết nối tới SQL Server `localhost` bằng Windows Authentication (`-E`).
- Nếu dùng **SQL Server Express**, đặt biến môi trường trước khi chạy:
  ```bat
  set SQL_SERVER=.\SQLEXPRESS
  run-db.bat
  ```
- Có thể cấu hình `SQL_AUTH` (ví dụ `set "SQL_AUTH=-U sa -P MatKhauCuaBan"`) hoặc `DB_MODE` (`dev` | `test` | `deploy`) theo hướng dẫn trong `database/run-db.bat`.
- `run-db.bat` chỉ tạo database mới và sẽ từ chối nếu database đã tồn tại. Khi cần làm mới hoàn toàn database dev/test, chạy `reset-db.bat` *(tuyệt đối không chạy `reset-db.bat` trên môi trường production)*.

### 5.3. Cách 1: Chạy trực tiếp trên máy Local (.NET CLI / Visual Studio)

1. **Tạo file cấu hình local** từ file mẫu (không commit file cấu hình riêng của máy):
   ```bat
   cd src\SecondHandMarketplace.Web
   copy appsettings.Example.json appsettings.Development.json
   ```
2. Mở `appsettings.Development.json`:
   - Sửa `ConnectionStrings:DefaultConnection` cho đúng instance SQL Server của bạn.
   - Đặt `Jwt:Key` là chuỗi bí mật ngẫu nhiên tối thiểu **32 byte**.
3. *(Tùy chọn)* **Cấu hình gửi OTP đặt lại mật khẩu qua Gmail SMTP** bằng User Secrets tại `src\SecondHandMarketplace.Web`:
   ```bat
   dotnet user-secrets set "Email:Smtp:Username" "dia_chi_gmail_cua_ban@gmail.com"
   dotnet user-secrets set "Email:Smtp:Password" "mat_khau_ung_dung_16_ky_tu"
   ```
   > Lưu ý: `Password` là **Mật khẩu ứng dụng Google** (App Password, cần bật Xác minh 2 bước tại [Google Account App Passwords](https://myaccount.google.com/apppasswords)), không phải mật khẩu đăng nhập Gmail. OTP có hiệu lực 10 phút, tối đa 5 lần nhập sai.
4. **Chạy ứng dụng:**
   ```bat
   dotnet restore
   dotnet run
   ```
   Hoặc mở `Secondhand-Marketplace.sln` bằng Visual Studio và chạy project `SecondHandMarketplace.Web`.

### 5.4. Cách 2: Chạy bằng Docker Compose

1. **Chuẩn bị SQL Server trên máy host:**
   - Bật **SQL Server Authentication (Mixed Mode)** trong SSMS.
   - Tạo tài khoản SQL Login có quyền `db_owner` trên database `SecondHandMarketplace`.
   - Bật giao thức **TCP/IP** (cổng `1433`) trong *SQL Server Configuration Manager*.
2. **Tạo file `.env` tại thư mục gốc** (cùng cấp `docker-compose.yml`):
   ```bat
   copy .env.example .env
   ```
   Cập nhật tối thiểu các biến kết nối DB và bảo mật trong `.env` (ví dụ local: `DB_SERVER=host.docker.internal`, `DB_TRUST_CERT=True`, `ALLOWED_HOSTS=localhost;127.0.0.1`, `SITE_PUBLIC_BASE_URL=http://localhost:8080`, cùng `DB_USER`, `DB_PASSWORD`, `JWT_KEY`).
3. **Build và khởi động container:**
   ```bat
   docker compose up -d --build
   ```
4. Truy cập ứng dụng tại `http://localhost:8080` (xem chi tiết khắc phục lỗi và VPN tại [docs/docker-local-guide.md](docs/docker-local-guide.md)).

### 5.5. Chạy kiểm thử (Unit Tests)

Tại thư mục gốc dự án, chạy:

```bat
dotnet test Secondhand-Marketplace.sln
```

---

## 6. Tài khoản demo (Seed Local)

Sau khi chạy `database/run-db.bat` ở chế độ `dev` / `test`:

| Vai trò | Email | Mật khẩu |
|---|---|---|
| **ADMIN** | `admin@secondhand.local` | `Admin@12345` |
| **USER (Seller)** | `an.seller@demo.local` | `Admin@12345` |
| **USER (Seller)** | `binh.seller@demo.local` | `Admin@12345` |
| **USER (Buyer)** | `chi.buyer@demo.local` | `Admin@12345` |
| **USER (Buyer)** | `dung.buyer@demo.local` | `Admin@12345` |

> **Lưu ý:** Đây chỉ là tài khoản dữ liệu mẫu phục vụ phát triển và kiểm thử. Không sử dụng mật khẩu mặc định này trên môi trường thật.

---

## 7. Thành viên nhóm

| STT | Họ và tên | MSSV | Vai trò / Phân hệ phụ trách |
|---|---|---|---|
| 1 | Đoàn Thị Ngọc Giàu | *(Bổ sung MSSV)* | *(Bổ sung phân công)* |
| 2 | Trần Thảo Nương | *(Bổ sung MSSV)* | *(Bổ sung phân công)* |
| 3 | Nguyễn Ngọc Ngà | *(Bổ sung MSSV)* | *(Bổ sung phân công)* |
| 4 | Phạm Ngọc Tú | *(Bổ sung MSSV)* | *(Bổ sung phân công)* |
| 5 | Trần Minh Tú | *(Bổ sung MSSV)* | *(Bổ sung phân công)* |

---

## 8. Tài liệu tham khảo & Ghi chú phát triển

- **Tài liệu nội bộ:**
  - [Hướng dẫn cấu trúc source code](docs/PROJECT-STRUCTURE-GUIDE.md)
  - [Hướng dẫn chạy Docker Local](docs/docker-local-guide.md)
  - [Hướng dẫn triển khai Production](docs/deployment-runbook.md)
  - [Tài liệu JWT API](docs/jwt-api.md)
- **Thanh toán & Vận chuyển:** Giai đoạn hiện tại hỗ trợ COD và chuyển khoản VietQR / VNPay (sandbox); shop xác nhận nhận tiền và trạng thái giao hàng thủ công.
- **Scaffold Entity (khi schema DB thay đổi):** Chạy trong `src\SecondHandMarketplace.Web` (cần cài `dotnet-ef` global):
  ```bat
  dotnet ef dbcontext scaffold "Name=ConnectionStrings:DefaultConnection" Microsoft.EntityFrameworkCore.SqlServer --context AppDbContext --context-dir Data --output-dir Models/Entities --namespace SecondHandMarketplace.Web.Models.Entities --context-namespace SecondHandMarketplace.Web.Data --no-onconfiguring --force
  ```
  *(Lưu ý kiểm tra lại cấu hình quan hệ/trigger trong `AppDbContext.cs` sau khi chạy `--force`.)*
- **Quy ước Git:** Mỗi thành viên làm việc trên nhánh riêng và tạo Pull Request; không commit `appsettings.Development.json`, `.env`, API key, mật khẩu, `bin/`, `obj/`, `.vs/` hoặc file upload local.
