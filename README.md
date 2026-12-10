# cosmeticsAPI (PharmacyAPI)

الـ Backend بتاع متجر **Avera** لمستحضرات التجميل والعناية بالبشرة: موقع العميل (منتجات، عروض، طلبات من غير تسجيل) ولوحة الأدمن (المنتجات، الطلبات، المخزن، الحسابات، والتحليلات).

> شرح تفصيلي للمعادلات (ABC/XYZ، التوقع، نقطة إعادة الطلب، الكاش) موجود في [`PROJECT_OVERVIEW_AR.txt`](PROJECT_OVERVIEW_AR.txt).

---

## المحتويات

1. [التقنيات](#التقنيات)
2. [التشغيل على جهازك](#التشغيل-على-جهازك)
3. [الإعدادات](#الإعدادات-appsettingsjson)
4. [الداتابيز والـ Migrations](#الداتابيز-والـ-migrations)
5. [الدخول والصلاحيات](#الدخول-والصلاحيات)
6. [الـ Endpoints](#الـ-endpoints)
7. [قواعد البيزنس المهمة](#قواعد-البيزنس-المهمة)
8. [التستات](#التستات)
9. [النشر (Docker)](#النشر-docker)
10. [تقسيم الملفات](#تقسيم-الملفات)

---

## التقنيات

| | |
|---|---|
| Framework | ASP.NET Core Web API على **.NET 10** |
| الداتابيز | SQL Server + Entity Framework Core 10 |
| الدخول | ASP.NET Identity + JWT (access token + refresh token) |
| السرعة | `IMemoryCache` للكتالوج، Brotli/Gzip compression |
| الحماية | Rate limiting على الـ endpoints العامة، إخفاء سعر التكلفة عن الزوار |
| المراقبة | Prometheus على `/metrics` |
| التوثيق | Swagger على `/swagger` |
| الرسايل | Hostinger Mail API (إيميل)، مزود SMS خارجي (OTP ورسايل) |

---

## التشغيل على جهازك

المتطلبات: .NET SDK 10 و SQL Server.

```bash
dotnet run
```

- البرنامج **بيطبق الـ migrations لوحده** أول ما يشتغل، مش محتاج `update-database`.
- Swagger: `https://localhost:<port>/swagger`

عشان تشتغل على داتابيز محلية بدل اللي في `appsettings.json`:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=localhost;Database=AveraLocal;Trusted_Connection=True;TrustServerCertificate=True;"
dotnet run
```

> ⚠️ `appsettings.json` بيشاور على داتابيز `Avera-Dev` على السيرفر. أي تشغيل بيه بيعدل الداتابيز دي (migrations، وأي طلبات بتعملها). ولو `Orders:AdminNotificationEmail` متظبط، كل طلب جديد بيبعت إيميل حقيقي.

---

## الإعدادات (`appsettings.json`)

| القسم | المفتاح | الوظيفة |
|---|---|---|
| `ConnectionStrings` | `DefaultConnection` | الداتابيز |
| `JWTSettings` | `securityKey`, `validIssuer`, `validAudience`, `expires`, `RefreshTokenValidityInDays` | التوكن (مدة الـ access token بالدقايق) |
| `Orders` | `AdminNotificationEmail` | الإيميل اللي بيوصله إشعار كل طلب جديد |
| `Orders` | `TimeZone` | توقيت حساب الشهور في الداشبورد والتقارير (`Africa/Cairo`) |
| `Finance` | `CollectedStatuses` | حالات الطلب اللي بتتحسب إيراد (الافتراضي `["Confirmed", "Processing", "Shipped", "Delivered"]`) |
| `FileStorage` | `UploadPath` | مكان حفظ الصور (الافتراضي `/var/www/uploads/E_Commerce`) |
| `HostingerMail` | `ApiToken`, `MailboxResourceId`, `SenderEmail`, `SenderName` | الإيميل |
| `SmsIntegration` | `Link`, `senderId`, `senderName` | مزود الـ SMS |
| `InventoryAnalytics` | `LookbackDays`, `LeadTimeDays`, `ReviewPeriodDays`, `ServiceLevelA/B/C`, `SlowMovingDays`, `CacheMinutes` … | التحليل والتوقع (الشرح في `PROJECT_OVERVIEW_AR.txt`) |

أي مفتاح ينفع يتغير من environment variable، والـ `:` بتبقى `__`. مثال: `Finance__CollectedStatuses__0=Delivered`.

> 🔐 الملف ده فيه أسرار (باسورد الداتابيز، مفتاح الـ JWT، توكن الإيميل) ومتسجل على git. الأفضل تنقلهم لـ environment variables أو user-secrets على السيرفر، وتغير الأسرار اللي اتكشفت.

---

## الداتابيز والـ Migrations

- البرنامج بيطبق أي migration ناقصة **أوتوماتيك** وقت التشغيل (`Program.cs`).
- إضافة migration جديدة بعد تعديل موديل:

```bash
dotnet ef migrations add <Name>
```

- فيه تست (`PlatformTests`) بيفشل لو حد عدّل موديل ونسي يعمل migration.

---

## الدخول والصلاحيات

1. `POST api/users/login` مع `{ "email": "...", "password": "..." }` بيرجع `token` و `refreshToken`.
2. ابعت التوكن في كل طلب أدمن: `Authorization: Bearer <token>`.
3. لما التوكن يخلص: `POST api/users/refresh` مع `{ "accessToken", "refreshToken" }`. الـ refresh token بيتغير كل مرة ومينفعش يتستخدم مرتين.

أي endpoint من غير `[AllowAnonymous]` محتاج توكن.

**سعر التكلفة (`actualPrice`)** بيتشال من أي رد بيوصل لزائر من غير توكن، سواء رد منتجات أو رد إنشاء طلب.

---

## الـ Endpoints

🌐 = عام (من غير توكن)، 🔒 = أدمن

### الكتالوج
| | Endpoint | الوظيفة |
|---|---|---|
| 🌐 | `GET api/products?page&categoryId&subCategoryId&brandId&offers` | المنتجات (50 في الصفحة) |
| 🌐 | `GET api/products/{id}` · `new` · `discounted` · `best-sellers?count` | منتج، الجديد، العروض، الأكثر مبيعاً |
| 🌐 | `GET api/products/by-name?name=` · `bySubID/{subId}/{productId}` | بحث، منتجات مشابهة |
| 🌐 | `POST api/products/cart` `{ productIds: [] }` | بيانات منتجات السلة |
| 🔒 | `GET api/products/admin` · `check-name?name=` | كل المنتجات بالتكلفة، هل الاسم موجود |
| 🔒 | `POST` / `PUT api/products/{id}` (multipart) · `DELETE` · `PUT {id}/remove-discount` | إدارة المنتجات |
| 🌐/🔒 | `api/categories` (+ `menu`) · `api/subcategory` · `api/brands` · `api/slider` | الأقسام والبراندات والسلايدر |
| 🔒 | `POST/DELETE api/subcategory/{id}/products/{productId}` · `PUT api/subcategory/{id}/products` | ربط المنتجات بالأقسام الفرعية |
| 🔒 | `GET api/brands/{id}/discount/check?percentage=` · `PUT api/brands/{id}/discount` · `DELETE api/brands/{id}/discount` | خصم على براند كامل |

### الطلبات والعملاء
| | Endpoint | الوظيفة |
|---|---|---|
| 🌐 | `POST api/orders` | طلب جديد من غير تسجيل (فيه rate limit: 10 في الدقيقة لكل IP) |
| 🌐 | `GET api/clients/by-phone/{phone}` | بيانات العميل لملء الفورم تلقائياً |
| 🔒 | `GET api/orders?page&pageSize&orderId&status` · `GET api/orders/{id}` · `GET api/orders/client/{clientId}` | الطلبات |
| 🔒 | `PUT api/orders/{id}/status` (body: `"Shipped"`) · `PUT {id}/cancel` · `PUT {id}/complete` | تغيير الحالة (`complete` = تأكيد + SMS للعميل) |
| 🔒 | `GET api/orders/dashboard/current-month` · `last-month` · `total` | الداشبورد: الطلبات، المبيعات، الربح، المصاريف، صافي الربح |

### المخزن
| | Endpoint | الوظيفة |
|---|---|---|
| 🔒 | `POST api/stock/transactions` | استلام بضاعة `{ supplierName, notes, paidFromCash, items: [{ productId, quantity, unitCost }] }` |
| 🔒 | `GET api/stock/transactions` · `{id}` · `PUT {id}/paid-from-cash` | سجل الاستلامات |
| 🔒 | `GET api/stock/remaining?productId=` | الرصيد: مستلم / مباع / متبقي |

### الحسابات
| | Endpoint | الوظيفة |
|---|---|---|
| 🔒 | `api/expenses` (CRUD) · `summary?from&to` · `categories` | المصاريف |
| 🔒 | `GET api/finance/summary` | الكاش اللي في الإيد، الفلوس اللي لسه هتتحصّل، قيمة المخزن، إجمالي الأصول |
| 🔒 | `GET api/finance/inventory-value` | قيمة المخزن لكل منتج |
| 🔒 | `GET api/finance/monthly?year&month` · `monthly/compare` · `monthly/history?months=12` | الأرباح والخسائر بالشهر، ومقارنة بالشهر اللي قبله |
| 🔒 | `api/finance/cash-movements` (POST/GET/DELETE) | رصيد أول المدة، إيداع، سحب، تسوية |

### التحليلات
| | Endpoint | الوظيفة |
|---|---|---|
| 🔒 | `GET api/inventoryanalytics/classification?basis=Revenue\|Profit\|Quantity&class=AX` | تصنيف ABC/XYZ |
| 🔒 | `GET api/inventoryanalytics/matrix` · `forecast/{productId}?horizon=4` · `reorder` · `slow-moving?idleDays=45` | المصفوفة، التوقع، اقتراحات الشراء، المنتجات المركونة |

### المستخدمين و SMS والزيارات
| | Endpoint | الوظيفة |
|---|---|---|
| 🌐 | `POST api/users/login` · `refresh` | الدخول |
| 🔒 | `GET api/users` · `GET api/users/{id}` · `POST addUser` · `PUT editUser` · `POST api/users` (إيقاف) | المستخدمين |
| 🔒 | `GET api/roles` · `DELETE api/roles/{id}` | الأدوار (مينفعش تمسح دور عليه مستخدمين) |
| 🌐 | `POST api/sms/send-otp` · `verify-otp` | كود التحقق: 6 أرقام، صالح 5 دقايق، 5 محاولات، ولازم تستنى دقيقة قبل ما تطلب كود تاني |
| 🔒 | `POST api/sms/send-message` · `GET api/sms/cost` | رسايل وتكلفة الـ SMS |
| 🌐/🔒 | `POST api/websitevisits` · `GET api/websitevisits/monthly` | الزيارات (كل زائر بيتحسب مرة واحدة في اليوم) |

---

## قواعد البيزنس المهمة

### الرصيد
- **مفيش رقم رصيد بيتعدل باليد.** الرصيد بيتحسب دايماً كده: **المستلم − المباع**، والمباع هو كل الطلبات اللي مش ملغية.
- إلغاء طلب بيرجّع كميته للمخزن. **ولو رجّعت طلب ملغي**، النظام بيتأكد إن الرصيد يكفي الأول، ولو مش كفاية بيرفض.
- المنتج بيبان **متوفر / غير متوفر حسب الرصيد الحقيقي**:
  - المنتج الجديد بيبقى **غير متوفر** لحد ما تسجل له استلام بضاعة.
  - أي تعديل على المنتج بيرجّع الحالة حسب الرصيد.
- `StockQuantity` على المنتج **مش الرصيد**. ده أقصى كمية يطلبها العميل من المنتج في الأوردر الواحد (0 = مفيش حد).
- لو طلبين حاولوا ياخدوا آخر قطع في نفس اللحظة، صفوف المنتجات بتتقفل، وعمر ما المنتج هيتباع بأكتر من الرصيد (فيه تست بيثبت ده).

### حالة التوفر (`Availability`)
حقل واحد على المنتج (في الإضافة والتعديل) وليه 3 حالات:

| القيمة | المعنى |
|---|---|
| `ByStock` (0) — الافتراضي | متوفر حسب الرصيد الحقيقي (الاستلامات والطلبات) |
| `AlwaysAvailable` (1) | متوفر دايماً وبيتباع حتى لو رصيده صفر، والرصيد ممكن ينزل بالسالب |
| `Unavailable` (2) | غير متوفر دايماً حتى لو فيه رصيد، ومينفعش يتطلب |

الحد الأقصى للأوردر الواحد شغال في كل الحالات. في التعديل، لو مبعتش `Availability` الحالة بتفضل زي ما هي.

### الأسعار
- السعر بيتحسب من الداتابيز، مش من الفرونت. ولو الإجمالي مختلف عن اللي العميل شايفه، الطلب بيترفض برسالة "حدث تغير في الاسعار".
- سعر البيع بعد الخصم مينفعش يقل عن سعر الشراء (`ActualPrice`).
- **خصم البراند:** بيتطبق على كل منتجات البراند مرة واحدة، أو مبيتطبقش خالص. لو أي منتج هيتباع بخسارة، العملية بتترفض، والرد فيه المنتجات دي وأقصى خصم ينفع على البراند. ولما تشيل خصم البراند، كل منتج بيرجع لخصمه القديم.

### الحسابات
```
الكاش اللي في الإيد = رصيد أول المدة + الإيداعات − السحوبات ± التسويات
                    + الطلبات اللي اتحصّلت (Finance:CollectedStatuses)
                    − البضاعة اللي اتشرت كاش (PaidFromCash = true)
                    − المصاريف

قيمة المخزن   = الرصيد المتبقي × سعر الشراء (ActualPrice)
صافي الربح    = المبيعات − تكلفة البضاعة المباعة − المصاريف
```
- رصيد أول المدة أو بضاعة اتدفع تمنها قبل كده: سجّلها بـ `paidFromCash: false`.
- الشهور بتتحسب بتوقيت القاهرة، والتواريخ بتتخزن UTC.

---

## التستات

في `tests/PharmacyAPI.Tests` فيه **114 تست** بيشغلوا البرنامج الحقيقي على **SQL Server حقيقي**:

- كل تشغيلة بتعمل داتابيز جديدة اسمها `PharmacyApiTests_<guid>`، بتطبق عليها كل الـ migrations، وبتمسحها في الآخر.
- **مفيش أي حاجة بتطلع برا الجهاز:** الإيميل والـ SMS بيتستبدلوا بنسخ وهمية بتسجل الرسايل بس.
- بيغطوا:
  - كل الـ endpoints
  - الصلاحيات وإخفاء سعر التكلفة
  - الأسعار والخصومات
  - الرصيد، وكذا طلب في نفس اللحظة على آخر القطع
  - الـ rate limit
  - الـ OTP
  - الكاش والتقارير الشهرية (بأرقام بالظبط)
  - خصم البراند
  - ABC/XYZ والتوقع والمنتجات المركونة
  - معادلات التوقع
  - التوقيت الصيفي

```bash
dotnet test
```

لو الـ SQL Server مش على `localhost` بـ Windows Authentication:

```powershell
$env:TEST_SQL_CONNECTION = "Server=myserver;User Id=sa;Password=...;TrustServerCertificate=True;"
dotnet test
```

(من غير اسم داتابيز؛ التستات بتعمل داتابيز خاصة بيها.)

---

## النشر (Docker)

```bash
docker build -t cosmetics-api .
docker run -p 8080:8080 \
  -e ConnectionStrings__DefaultConnection="..." \
  -v /var/www/uploads:/var/www/uploads \
  cosmetics-api
```

- الصور بتتحفظ في `/var/www/uploads/E_Commerce/<folder>`، وبتتعرض على `/uploads/E_Commerce/...`.
- مشروع التستات مش داخل في الـ build بتاع الـ API.

---

## تقسيم الملفات

```
Controllers/            نقط الدخول (الـ endpoints)
Services/               الـ business logic
Services/Interfaces/    الـ interfaces
Services/Forecasting/   معادلات التحليل والتوقع (DemandMath) وإعداداتها
Models/                 جداول الداتابيز
Models/RequestsModels/  الـ DTOs
Models/Authentication/  اليوزرز والـ JWT
Data/                   الـ DbContext و OrderStatus
Filters/                إخفاء التكلفة، معالجة الأخطاء، الـ rate limit
Migrations/             تاريخ تغييرات الداتابيز
tests/PharmacyAPI.Tests التستات (Unit + Api)
```
