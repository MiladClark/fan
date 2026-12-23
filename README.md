# FanCore

اپلیکیشن دسکتاپ ویندوزی فوق‌العاده سبک، ساده، دقیق و ایمن برای **مانیتورینگ لحظه‌ای** و **کنترل سرعت فن‌ها** با طراحی **سفید فلت لاینر (Vector / SVG-Style)**.

## ویژگی‌ها
- **داشبورد تک‌صفحه‌ای (All-in-One):** نمایش هم‌زمان **GPU** (دما، HotSpot، فرکانس هسته، فرکانس VRAM، ولتاژ `mV`، توان، مصرف VRAM)، **CPU**، **RAM** (مصرفی/کل + فرکانس + نمودار لحظه‌ای) و **مادربرد / VRM / Chipset / NVMe**.
- **گرافیک برداری سبک (SVG-Style):** گیج‌های دایره‌ای خطی `RPM / %`، آیکون‌های برداری، و دیاگرام سه‌فنه کارت گرافیک با تشخیص خودکار فن‌های غیرفعال (`N/A`).
- **ویرایشگر تعاملی Curve (`10–100°C × 10–100%`):**
  - کشیدن نقاط با موس، کلیک چپ برای افزودن نقطه، کلیک راست برای حذف
  - نقطه آبی زنده برای نمایش موقعیت فعلی فن روی منحنی
  - دکمه‌های `DEFAULT` و `COPY` (کپی منحنی روی فن‌های هم‌گروه)
- **سه‌حالته برای هر فن:** `AUTO` | `MAN` | `CURVE` به همراه انتخاب منبع دمای هدف (`Auto` / `Gpu` / `Cpu` / `MaxCpuGpu` / `Motherboard`).
- **تنظیمات هوشمند و اتوماتیک:**
  - پریست‌های آماده: `ZERO` (خاموش در دمای پایین برای GPU و کیس)، `SILENT`، `BALANCED`، `TURBO`
  - **Auto-Curve Generator:** ساخت خودکار منحنی نرم فقط با تعیین دمای Idle/Max و سرعت Min/Max
  - **Hysteresis** و **Ramp / Response Time** برای جلوگیری از نوسان عصبی دور فن
- **ایمنی (Fail-Safe):**
  - قفل ایمنی `100%` در صورت رسیدن GPU یا CPU به دمای بحرانی
  - حداقل سرعت ایمن برای فن CPU
  - بازگشت خودکار تمام فن‌ها به کنترل سخت‌افزاری `AUTO` هنگام بستن اپ یا خطای غیرمنتظره
- **پروفایل‌ها (`1 / 2 / 3`):** ذخیره و بارگذاری سریع در `%APPDATA%\FanCore\settings.json`.
- **System Tray:** بستن پنجره اپ را به کنار ساعت ویندوز می‌فرستد، دمای زنده را روی آیکون نمایش می‌دهد و منوی سریع تغییر پروفایل دارد.

## استک فنی
- `C#` + `.NET 8` + `WPF` (و `NotifyIcon` بومی ویندوز)
- `LibreHardwareMonitorLib 0.9.6`

> **نکته مهم ویندوزی:** برای کنترل مستقیم فن‌های مادربرد و خواندن سنسورهای CPU با `LibreHardwareMonitorLib 0.9.6`، اپ با سطح **Administrator** اجرا می‌شود و روی سیستم ویندوزی نیاز به درایور جدید و امن **PawnIO** (جایگزین WinRing0) دارید. اگر سنسور یا دسترسی سخت‌افزاری در دسترس نباشد، اپ به‌صورت خودکار وارد **Demo Mode** می‌شود و این موضوع را بالای صفحه واضح نشان می‌دهد.

## ساختار پروژه
- `src/FanCore.Core` — منطق مستقل منحنی، ایمنی، Hysteresis، تنظیمات JSON و تست شبیه‌سازی
- `src/FanCore.App` — رابط کاربری WPF سفید فلت لاینر و سرویس سخت‌افزار و System Tray
- `tests/FanCore.Tests` — تست‌های واحد xUnit

## بیلد و اجرا روی ویندوز
```powershell
dotnet test tests/FanCore.Tests/FanCore.Tests.csproj
dotnet publish src/FanCore.App/FanCore.App.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish/win-x64
```
همچنین فایل `.github/workflows/build-windows.yml` قرار داده شده تا با هر Push روی GitHub، تست‌ها اجرا شوند و فایل اجرایی ویندوزی آماده دانلود (`FanCore-win-x64`) در تب **Actions** ساخته شود.
