# Veteriner Kliniği Randevu ve Hasta Takip Sistemi

| | |
|---|---|
| **Öğrenci numarası** | g231210566 |
| **Adı soyadı** | MOHAMAD YASEEN ALALI |
| **Ders grubu** | 2.A |
| **GitHub** | https://github.com/mohammedyasinalali/Veteriner-sistem |

## Proje Hakkında

2026-2027 Güz dönemi Sakarya Üniversitesi Web Programlama dersi proje ödevidir.

Uygulama; bir veteriner kliniğinin hizmetlerini, çalışma saatlerini, hekimlerini, evcil hayvanların muayene ve aşı geçmişini ve hayvan sahiplerinin randevularını yönetir. Aynı iş kuralları ve yetkilendirme kontrolleri tek bir servis katmanında (`Services/`) toplanmıştır ve **MVC sayfaları**, **REST API** ve **MCP (Model Context Protocol) sunucusu** tarafından ortak kullanılır. Böylece bir hayvan sahibi yapay zekâ asistanına *"Pamuk'un bir sonraki aşısı ne zaman?"* veya *"Yarın saat 10:00 için muayene randevusu al"* dediğinde işlem doğrudan bu uygulamanın iş kuralları üzerinden gerçekleşir.

## Mimari

```mermaid
flowchart TD
    MVC["MVC Controllers & Views<br/>(Controllers/, Areas/Admin/)"] --> Svc["Services/ Katmanı<br/>(İş Kuralları, Yetki ve Raporlar)"]
    API["REST API (/api)<br/>(DTO + ProblemDetails)"] --> Svc
    MCP["MCP Sunucusu (/mcp)<br/>(Bearer Token + 4 Araç)"] --> Svc
    Svc --> DB["AppDbContext<br/>(EF Core 10 · SQL Server 2022)"]
```

- **Tek doğruluk kaynağı (`Services/`):** Çakışma kontrolü, sahiplik denetimi, durum geçişleri ve rapor sorguları yalnızca servis katmanında yer alır; MVC, REST API ve MCP arasında kural tekrarı yoktur.
- **Sahiplik gizliliği:** Başka bir kullanıcıya ait hayvan veya randevu istendiğinde, kaydın varlığı belli edilmeden `404 Not Found` döner.
- **Zaman yönetimi:** Tüm randevu ve mesai hesaplamaları klinik yerel saatine (`Europe/Istanbul`) göre yapılır; "şimdi" bilgisi `TimeProvider` üzerinden alınır (`FakeTimeProvider` ile deterministik testler).

## Veritabanı Tasarımı (ER Diyagramı)

```mermaid
erDiagram
    ApplicationUser ||--o| Veterinarian : "hekim profili"
    ApplicationUser ||--o{ Pet : "sahibi"
    ApplicationUser ||--o{ AccessToken : "MCP anahtarları"

    Clinic ||--o{ ClinicHours : "çalışma saatleri"

    Veterinarian ||--o{ VetAvailability : "haftalık mesai"
    Veterinarian }o--o{ Specialty : "uzmanlıklar"
    Veterinarian }o--o{ Service : "verdiği hizmetler"
    Veterinarian ||--o{ Appointment : "randevuları"
    Veterinarian ||--o{ VaccineRecord : "uyguladığı aşılar"

    Pet ||--o{ VaccineRecord : "aşı geçmişi"
    Pet ||--o{ Appointment : "randevuları"

    Service ||--o{ Appointment : "hizmet"

    ApplicationUser {
        string Id PK
        string FullName
        string Email
        string PasswordHash
    }
    Clinic {
        int Id PK
        string Name
        string Address
        string Phone
    }
    ClinicHours {
        int Id PK
        int ClinicId FK
        int Day
        bool IsClosed
        time Opens
        time Closes
    }
    Service {
        int Id PK
        string Name
        string Description
        int DurationMinutes
        decimal Price
        bool IsActive
    }
    Specialty {
        int Id PK
        string Name
    }
    Veterinarian {
        int Id PK
        string UserId FK
        string Title
        int Gender
        string AvatarKey
        string PhotoFileName
        bool IsActive
    }
    VetAvailability {
        int Id PK
        int VeterinarianId FK
        int Day
        time Starts
        time Ends
    }
    Pet {
        int Id PK
        string OwnerId FK
        string Name
        int Species
        string Breed
        date BirthDate
        decimal WeightKg
        string PhotoFileName
    }
    VaccineRecord {
        int Id PK
        int PetId FK
        int VeterinarianId FK
        string VaccineName
        date AdministeredOn
        date NextDueOn
    }
    Appointment {
        int Id PK
        int PetId FK
        int VeterinarianId FK
        int ServiceId FK
        datetime StartsAt
        datetime EndsAt
        int DurationMinutes
        decimal Price
        int Status
        string RejectionReason
        string ExaminationNote
        datetime CreatedAt
    }
    AccessToken {
        int Id PK
        string UserId FK
        string Name
        string TokenHash
        datetime CreatedAt
        datetime ExpiresAt
        datetime RevokedAt
        datetime LastUsedAt
        string SecurityStamp
    }
```

## Roller ve Yetkilendirme

| Rol | Yetkileri |
|---|---|
| **Admin** | Yönetim paneli (`/Admin`): hizmetler, hekimler, uzmanlıklar, klinik çalışma saatleri, tüm randevu ve hayvanlar, hizmet bazlı gelir raporları |
| **Veteriner** | Hekim paneli (`/VetPanel`): kendi randevularını görme, onaylama veya gerekçeyle reddetme, muayene notu yazarak tamamlama, randevulu hastasına aşı kaydı ekleme |
| **Uye** | Kayıt olma, kendi hayvanlarını (fotoğraf dahil) ve aşı kayıtlarını yönetme, uygun saatlerden randevu alma/iptal etme, kişisel MCP anahtarı üretme |

- Genel kayıt sayfası her zaman `Uye` rolüyle hesap oluşturur; `Veteriner` hesaplarını yalnızca `Admin` oluşturur.
- Varsayılan yönetici hesabı uygulama açılışında (`DbSeeder`) otomatik oluşturulur: `g231210566@sakarya.edu.tr` / `sau`.

## Randevu İş Kuralları

1. Yeni randevu `Pending` (Onay bekliyor) durumunda oluşur. `EndsAt = StartsAt + DurationMinutes` olarak hesaplanır; hizmetin o anki süresi ve ücreti randevu kaydına kopyalanır.
2. Randevu oluşturabilmek için hekim aktif olmalı, seçilen hizmeti vermeli, randevu aralığı hem klinik çalışma saatleri hem hekimin o günkü mesaisi içinde kalmalı ve başlangıç zamanı gelecekte olmalıdır.
3. Aynı hekimin `Pending` veya `Approved` durumundaki başka bir randevusuyla çakışma (`a.StartsAt < b.EndsAt && b.StartsAt < a.EndsAt`) engellenir. Eşzamanlı isteklerde yarış durumunu önlemek için kayıt `Serializable` izolasyon düzeyinde transaction içinde yapılır.
4. Uygun başlangıç saatleri **15 dakikalık** adımlarla hesaplanır.
5. **Durum geçişleri:** `Pending → Approved / Rejected`, `Approved → Completed` (hekim tarafından, muayene notuyla), `Pending / Approved → Cancelled` (hayvan sahibi tarafından).

## Teknolojiler

- ASP.NET Core MVC (.NET 10), C#
- SQL Server 2022 (Docker), Entity Framework Core 10 (Code First, Migration), LINQ
- ASP.NET Core Identity
- `ModelContextProtocol.AspNetCore`
- Bootstrap 5, jQuery, jQuery Unobtrusive Validation
- xUnit (`SqlServerFixture`, `WebFixture`, `FakeTimeProvider`)

## Kurulum ve Çalıştırma

Gereksinimler: **.NET 10 SDK** ve **Docker**.

1. `.env.example` dosyasını `.env` olarak kopyalayın ve güçlü bir `MSSQL_SA_PASSWORD` yazın.
2. SQL Server konteynerini başlatın:
   ```bash
   docker compose up -d
   ```
3. Bağlantı dizesini `user-secrets` içine ekleyin (`<PAROLA>` yerine `.env` dosyasındaki değer):
   ```bash
   dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,14333;Database=VetKlinik;User Id=sa;Password=<PAROLA>;TrustServerCertificate=True" --project src/VetKlinik.Web
   ```
4. Testleri çalıştırın:
   ```bash
   dotnet test
   ```
5. Uygulamayı başlatın (bekleyen migration'lar ve seed verisi açılışta otomatik uygulanır):
   ```bash
   dotnet run --project src/VetKlinik.Web
   ```

Parolalar depoda tutulmaz; `.env` dosyası `.gitignore` içindedir.

## REST API

Uç noktalar `/api` altındadır ve MVC sayfalarıyla aynı servisleri kullanır. Kimlik doğrulama sitedeki oturum çerezidir; giriş yapılmamışsa `401`, yetki yoksa `403` döner. Yanıtlar DTO'dur (e-posta, parola özeti gibi hassas alanlar hiçbir zaman dönmez). Saatler klinik yerel saatidir (`Europe/Istanbul`), tarihler `yyyy-MM-dd` biçimindedir.

| Metot | Yol | Kim | Açıklama |
|---|---|---|---|
| `GET` | `/api/veterinarians` | Giriş yapmış herkes | Aktif hekimler, uzmanlıkları ve verdikleri hizmetler |
| `GET` | `/api/veterinarians/available?serviceId=1&date=2026-12-07` | Giriş yapmış herkes | Hekim başına uygun başlangıç saatleri |
| `GET` | `/api/pets/{id}/vaccines` | Sahibi, randevulu hekim, Admin | Aşı geçmişi ve yaklaşan/gecikmiş dozlar |
| `GET` | `/api/reports/services?from=2026-11-01&to=2026-11-30` | Admin | Hizmet başına randevu sayısı ve gelir (LINQ `GroupBy`) |
| `GET` | `/api/appointments`, `/api/appointments/{id}` | Görebilen | Randevular |
| `POST` | `/api/appointments` | Hayvanın sahibi (`Uye`) | Randevu oluşturur: `201 Created` + `Location`, kural hatası `400` |

### Örnek İstek ve Yanıtlar

Randevu oluşturma:

```http
POST /api/appointments
Content-Type: application/json

{
  "petId": 1,
  "serviceId": 1,
  "veterinarianId": 1,
  "startsAt": "2026-12-07T10:00:00"
}
```

Hizmet raporu yanıtı (`GET /api/reports/services?from=2026-11-01&to=2026-11-30`):

```json
{
  "from": "2026-11-01",
  "to": "2026-11-30",
  "totalAppointments": 4,
  "totalRevenue": 3950.0,
  "rows": [
    {
      "serviceId": 2,
      "serviceName": "Kısırlaştırma",
      "appointmentCount": 1,
      "completedCount": 1,
      "revenue": 3000.0
    },
    {
      "serviceId": 1,
      "serviceName": "Muayene",
      "appointmentCount": 3,
      "completedCount": 2,
      "revenue": 950.0
    }
  ]
}
```

Kural hataları her zaman `application/problem+json` biçimindedir ve Türkçe nedeni içerir:

```json
{
  "title": "Randevu oluşturulamadı.",
  "status": 400,
  "errors": ["Hekimin bu saati dolu. Lütfen başka bir saat seçin."]
}
```

## MCP (Model Context Protocol) Sunucusu

Uygulama, `ModelContextProtocol.AspNetCore` paketiyle `/mcp` adresinde Streamable HTTP (stateless) bir MCP sunucusu barındırır.

### Güvenlik
- Kimlik doğrulama yalnızca `Authorization: Bearer <anahtar>` başlığıyla yapılır (site oturum çerezi `/mcp` uç noktasında geçerli değildir).
- Kullanıcı, sitedeki **MCP Anahtarlarım** (`/AccessTokens`) sayfasından kişisel erişim anahtarı oluşturabilir. Ham anahtar yalnızca oluşturulduğu anda bir kez gösterilir; veritabanında yalnızca **SHA-256** özeti (`AccessToken.TokenHash`), son kullanma tarihi ve iptal durumu saklanır.
- Kullanıcının parolası değiştiğinde Identity `SecurityStamp` güncellendiği için eski anahtarlar otomatik olarak geçersiz olur.
- Tarayıcı kaynaklı DNS rebinding saldırılarına karşı `McpOriginGuard` farklı kökenli (`Origin`) istekleri reddeder.

### Sunulan Araçlar

| Araç | Tür | Parametreler | Açıklama |
|---|---|---|---|
| `hizmetleri_listele` | Okuma | — | Aktif hizmetleri (`id`, ad, süre, ücret) listeler |
| `uygun_saatler` | Okuma | `hizmetId`, `tarih` (`yyyy-MM-dd`), `hekimId?` | Seçilen hizmet ve gün için hekim bazlı boş başlangıç saatlerini döner |
| `asi_takvimi` | Okuma | `hayvanAdi` | Kullanıcının erişebildiği hayvanın aşı geçmişini ve yaklaşan/gecikmiş dozlarını döner |
| `randevu_olustur` | Yazma | `hayvanAdi`, `hizmetId`, `hekimId`, `baslangic` (`yyyy-MM-ddTHH:mm`) | Yalnızca üyenin kendi hayvanı için randevu talebi oluşturur; iş kurallarını uygular |

### Örnek MCP İsteği (`uygun_saatler`)

```json
{
  "jsonrpc": "2.0",
  "id": 1,
  "method": "tools/call",
  "params": {
    "name": "uygun_saatler",
    "arguments": {
      "hizmetId": 1,
      "tarih": "2026-12-07"
    }
  }
}
```

### MCP İstemcisi (MCP Inspector) Ekran Görüntüleri

**Hizmetleri listeleme (`hizmetleri_listele`):**

![MCP Inspector - hizmetleri_listele](docs/screenshots/mcp-inspector.png)

**Aşı takvimi sorgulama (`asi_takvimi`):**

![MCP Inspector - asi_takvimi](docs/screenshots/mcp-asi-takvimi.png)

**Randevu oluşturma (`randevu_olustur` — yazma aracı):**

![MCP Inspector - randevu_olustur](docs/screenshots/mcp-randevu-olustur.png)

## Ekran Görüntüleri

### Ana Sayfa
![Ana Sayfa](docs/screenshots/ana-sayfa.jpg)

### Hizmetlerimiz
![Hizmetlerimiz](docs/screenshots/hizmetlerimiz.jpg)

### Ekibimizle Tanışın (Hekimlerimiz)
![Hekimlerimiz](docs/screenshots/hekimlerimiz.jpg)

### Evcil Hayvanlarım
![Hayvanlarım](docs/screenshots/hayvanlarim.png)

### Randevular
![Randevular](docs/screenshots/randevular.png)

### Yönetim Paneli ve Hizmet Gelir Raporu
![Yönetim Paneli](docs/screenshots/yonetim-paneli.png)

### MCP Anahtarlarım
![MCP Anahtarlarım](docs/screenshots/mcp-anahtarlarim.png)

## Testler

`tests/VetKlinik.Tests` projesi, gerçek SQL Server konteyneri üzerinde (`SqlServerFixture` ve `WebFixture`) çalışan **213** adet xUnit birim ve entegrasyon testi içerir:

- **Servis testleri:** Randevu çakışma kuralları, durum geçişleri, sahiplik kontrolleri, aşı takvimi, LINQ `GroupBy` raporları, MCP erişim anahtarı yaşam döngüsü.
- **Web, API ve MCP testleri:** MVC sayfaları, yetkilendirme (401/403/404), Türkçe doğrulama mesajları, REST API DTO sözleşmeleri ve `/mcp` araç çağrıları.

```bash
dotnet test
```
