# Veteriner Kliniği Randevu ve Hasta Takip Sistemi

| | |
|---|---|
| **Öğrenci numarası** | g231210566 |
| **Adı soyadı** | MOHAMAD YASEEN ALALI |
| **Ders grubu** | 2.A |
| **GitHub** | https://github.com/mohammedyasinalali/Veteriner-sistem |

## Proje hakkında

2026-2027 Güz dönemi Web Programlama dersi proje ödevidir.

Uygulama; bir veteriner kliniğinin hizmetlerini, hekimlerini, evcil hayvanların muayene ve aşı geçmişini ve
hayvan sahiplerinin randevularını yönetir. Aynı iş kuralları MVC sayfaları, REST API ve bir MCP (Model Context
Protocol) sunucusu üzerinden sunulacaktır. Böylece hayvan sahibi bir yapay zekâ asistanına "Pamuk'un bir sonraki
aşısı ne zaman?" diye sorduğunda cevap doğrudan bu uygulamadan alınabilecektir.

## Teknolojiler

- ASP.NET Core MVC (.NET 10), C#
- SQL Server 2022, Entity Framework Core 10 (Code First, Migration), LINQ
- ASP.NET Core Identity
- ModelContextProtocol.AspNetCore
- Bootstrap 5, jQuery

## Kurulum

Gereksinimler: .NET 10 SDK ve Docker.

1. `.env.example` dosyasını `.env` olarak kopyalayın ve güçlü bir `MSSQL_SA_PASSWORD` yazın.
2. SQL Server'ı başlatın: `docker compose up -d`
3. Bağlantı dizesini user-secrets'a ekleyin (`<PAROLA>` yerine `.env` dosyasındaki değer):

   ```bash
   dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,14333;Database=VetKlinik;User Id=sa;Password=<PAROLA>;TrustServerCertificate=True" --project src/VetKlinik.Web
   ```

4. Testler: `dotnet test`
5. Uygulama: `dotnet run --project src/VetKlinik.Web`

Parolalar depoda tutulmaz; `.env` dosyası `.gitignore` içindedir.

## REST API

Uç noktalar `/api` altındadır ve MVC sayfalarıyla aynı servisleri (aynı iş kurallarını) kullanır.
Kimlik doğrulama, sitedeki oturum çerezidir; giriş yapılmamışsa `401`, yetki yoksa `403` döner.
Yanıtlar DTO'dur (e-posta, parola özeti gibi alanlar hiçbir zaman dönmez). Saatler klinik yerel saatidir
(Europe/Istanbul), tarihler `yyyy-MM-dd` biçimindedir.

| Metot | Yol | Kim | Açıklama |
|---|---|---|---|
| GET | `/api/veterinarians` | giriş yapmış herkes | Aktif hekimler, uzmanlıkları ve verdikleri hizmetler |
| GET | `/api/veterinarians/available?serviceId=1&date=2026-12-07` | giriş yapmış herkes | Hekim başına uygun başlangıç saatleri |
| GET | `/api/pets/{id}/vaccines` | sahibi, randevulu hekim, Admin | Aşı geçmişi ve yaklaşan dozlar |
| GET | `/api/reports/services?from=2026-11-01&to=2026-11-30` | Admin | Hizmet başına randevu sayısı ve gelir (LINQ `GroupBy`) |
| GET | `/api/appointments`, `/api/appointments/{id}` | görebilen | Randevular |
| POST | `/api/appointments` | hayvanın sahibi | Randevu oluşturur: `201` + `Location`, kural hatası `400` |

Örnek istek:

```http
POST /api/appointments
Content-Type: application/json

{ "petId": 1, "serviceId": 1, "veterinarianId": 1, "startsAt": "2026-12-07T10:00:00" }
```

Hatalar her zaman `application/problem+json` biçimindedir ve Türkçe nedeni içerir:

```json
{ "title": "Randevu oluşturulamadı.", "status": 400, "errors": ["Hekimin bu saati dolu. Lütfen başka bir saat seçin."] }
```

Başkasına ait hayvan veya randevu istendiğinde, varlığı belli edilmeden `404` döner.
