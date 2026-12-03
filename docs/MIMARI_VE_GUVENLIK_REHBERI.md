# FinQuery Agent — Teknik Mimari ve Güvenlik Rehberi

> **Yapay Zekâ / Geliştirici İçin Ana Talimat:** Bu doküman projenin katman sınırlarını, bağımlılık kurallarını, `Microsoft.Extensions.AI` soyutlamasını, çok katmanlı SQL güvenlik mekanizmasını ve Docker taşınabilirlik mimarisini kesin kurallara bağlar. `docs/AGENT_CALISMA_STANDARTLARI.md` protokolüne uyarak her adımda bu kuralları koru; açık onay olmadan yeni katman, kütüphane veya mimari sapma ekleme.

---

## 1. Mimari Stil ve Bağımlılık Kuralları

Bu proje **7–10 günde tamamlanabilir, sade ve üretim disiplininde bir Katmanlı Mimari (Pragmatic Layered Architecture)** kullanır. Aşırı soyutlama (ör. MediatR, 10+ proje, gereksiz Generic Repository) bilinçli olarak dışarıda bırakılmıştır; amaç okunabilir, test edilebilir ve mülakatta her satırı savunulabilir bir kod tabanı kurmaktır.

### Katman Bağımlılık Yönü

```mermaid
flowchart TD
    Host["Worker Host / Composition Root (Program.cs)"] --> App["Application (Agent, Routing, Validation)"]
    Host --> Infra["Infrastructure (Telegram, Gemini/Ollama, PostgreSQL)"]
    Infra --> App
    Infra --> Domain["Domain (Modeller, Enum'lar, Result, Kurallar)"]
    App --> Domain
```

**Kesin Kurallar:**
1. **`Domain`** hiçbir NuGet paketine (ne `Telegram.Bot`, ne `Npgsql`, ne `Google.GenAI`) bağımlı olamaz. Sadece saf C# tipleri içerir.
2. **`Application`** yalnızca `Domain` ve `Microsoft.Extensions.AI.Abstractions` (temel `IChatClient` sözleşmeleri) ile konuşur. Gemini veya Ollama'ya ait hiçbir somut sınıf `Application` katmanında `using` edilemez.
3. **`Infrastructure`** dış dünya entegrasyonlarını (Telegram Long Polling, Gemini/Ollama istemci kurulumları, PostgreSQL yazma ve salt-okunur sorgu yürütücüleri) uygular.
4. **Tek Composition Root:** Tüm Dependency Injection (DI) kayıtları ve `AI:Provider` seçimi yalnızca host başlangıcında (`Program.cs` ve DI uzantı metotları) yapılır.

---

## 2. Önerilen Solution ve Klasör Hiyerarşisi

```text
finquery-agent/
├── docs/
│   ├── PROJE_TANIMI_VE_TEKNIK_GEREKSINIMLER.md
│   ├── MIMARI_VE_GUVENLIK_REHBERI.md
│   └── AGENT_CALISMA_STANDARTLARI.md
├── db/
│   └── init.sql                         # Tablolar, indeksler, app_user, readonly_user ve RLS
├── src/
│   ├── FinQueryAgent.Domain/
│   │   ├── Common/
│   │   │   └── Result.cs                # Hata/başarı dönüş sarmalayıcısı (Result & Result<T>)
│   │   ├── Entities/
│   │   │   ├── Transaction.cs
│   │   │   ├── PendingTransaction.cs
│   │   │   └── QueryLog.cs
│   │   └── Enums/
│   │       ├── TransactionType.cs       # Income, Expense
│   │       ├── TransactionSource.cs     # Text, ReceiptImage
│   │       ├── PendingStatus.cs         # Pending, Confirmed, Cancelled, Expired
│   │       └── TransactionCategories.cs # Sabit kategori sözlüğü ve doğrulama metodu
│   ├── FinQueryAgent.Application/
│   │   ├── Abstractions/
│   │   │   ├── ITransactionRepository.cs
│   │   │   ├── IPendingTransactionRepository.cs
│   │   │   ├── IQueryLogRepository.cs
│   │   │   ├── IReadOnlySqlExecutor.cs
│   │   │   └── IClock.cs                # Europe/Istanbul tarih/saat soyutlaması (test için)
│   │   ├── Contracts/
│   │   │   ├── IntentResult.cs          # AddTransaction, QueryData, GeneralHelp
│   │   │   ├── ExtractedTransactionDto.cs
│   │   │   ├── GeneratedSqlDto.cs
│   │   │   └── SqlQueryExecutionResult.cs
│   │   ├── Prompts/
│   │   │   └── PromptTemplates.cs       # Merkezi ve versiyonlu sistem prompt'ları
│   │   ├── Security/
│   │   │   └── SqlSafetyValidator.cs    # Katman 1: Kod seviyesi SQL güvenlik filtresi
│   │   └── Services/
│   │       ├── FinanceAgentOrchestrator.cs
│   │       ├── TransactionExtractionService.cs
│   │       ├── TextToSqlService.cs      # SQL üretim + güvenlik + Self-Correction + özet
│   │       └── CsvExportService.cs
│   ├── FinQueryAgent.Infrastructure/
│   │   ├── AI/
│   │   │   ├── AiOptions.cs             # Provider, ModelId, ApiKey, OllamaEndpoint
│   │   │   └── AiServiceCollectionExtensions.cs
│   │   ├── Persistence/
│   │   │   ├── DatabaseOptions.cs       # AppConnectionString, ReadOnlyConnectionString
│   │   │   ├── TransactionRepository.cs
│   │   │   ├── PendingTransactionRepository.cs
│   │   │   ├── QueryLogRepository.cs
│   │   │   └── ReadOnlySqlExecutor.cs   # Katman 2 & 3: readonly_user + RLS + timeout
│   │   └── Telegram/
│   │       ├── TelegramOptions.cs       # BotToken, AllowedUserIds
│   │       ├── TelegramBotWorker.cs     # BackgroundService (Long Polling)
│   │       └── TelegramUpdateHandler.cs # Metin, fotoğraf, callback buton ve komut yönlendirme
│   └── FinQueryAgent.Worker/
│       ├── Program.cs                   # Composition Root
│       ├── appsettings.json             # Sır içermeyen varsayılan ayarlar
│       └── Dockerfile
├── tests/
│   ├── FinQueryAgent.UnitTests/
│   │   ├── Security/
│   │   │   └── SqlSafetyValidatorTests.cs
│   │   └── Services/
│   │       └── TransactionValidationTests.cs
│   └── FinQueryAgent.EvalTests/          # İsteğe bağlı canlı AI benchmark (Gemini vs Ollama)
│       ├── TestCases/
│       │   └── turkish_finance_eval.json
│       └── AgentEvalRunnerTests.cs
├── docker-compose.yml
├── .env.example
├── .gitignore
├── README.md
└── FinQueryAgent.sln
```

---

## 3. Ortak Temel Yapı Taşları

### 3.1. `Result` ve `Result<T>` Deseni
Beklenen iş ve doğrulama hataları (ör. *"fiş okunamadı"*, *"SQL güvenlik filtresine takıldı"*, *"taslağın süresi doldu"*) `Exception` fırlatarak değil `Result<T>` döndürülerek yönetilir. `Exception` yalnızca beklenmeyen altyapı arızalarında (ağ kopması, DB erişilememesi) kullanılır.

### 3.2. Strongly-Typed Options ve `ValidateOnStart()`
Tüm ayarlar (`TelegramOptions`, `AiOptions`, `DatabaseOptions`) `IOptions<T>` olarak bağlanır ve uygulama açılışında `ValidateOnStart()` ile doğrulanır. Örneğin `.env` dosyasında `GEMINI_API_KEY` unutulmuşsa bot sessizce çalışıp ilk mesajda çökmek yerine başlangıçta açık bir hata verir.

### 3.3. `IClock` (Zaman Dilimi Soyutlaması)
Kullanıcılar *"dün"*, *"geçen hafta"*, *"bu ay"* gibi göreceli ifadeler kullanır. Sunucu veya Docker container'ı `UTC` saatinde çalışsa bile prompt'lara daima Türkiye saati (`Europe/Istanbul`) enjekte edilir. `IClock` soyutlaması sayesinde unit testlerde tarih sabitlenebilir.

---

## 4. AI Katmanı Mimarisi (`Microsoft.Extensions.AI`)

### 4.1. Provider-Agnostic DI Tasarımı
Tüm AI servisleri constructor üzerinden yalnızca `IChatClient` alır. Sağlayıcı seçimi yalnızca yapılandırmadan okunur:

- `AI__Provider=Gemini` -> `Google.GenAI` resmi SDK'sından `new Client(apiKey).AsIChatClient(modelId)` üretilir.
- `AI__Provider=Ollama` -> `OllamaSharp` paketinden `new OllamaApiClient(endpoint, modelId)` (`IChatClient`) üretilir.

Her iki sağlayıcı da ortak `ChatClientBuilder` boru hattından (pipeline) geçirilir:
1. `.UseLogging()` — İstek/yanıt meta verilerinin yapılandırılmış loglanması.
2. HTTP / API seviyesinde **Polly Exponential Backoff** — Gemini Free Tier'da yaşanabilecek `429 Too Many Requests` ve `503 Service Unavailable` yanıtlarında kısa aralıklarla kontrollü tekrar deneme (ör. 1s -> 2s -> 4s, max 3 deneme).

### 4.2. Structured Output (JSON Şema Zorlaması)
AI'dan serbest metin alıp regex ile parse etmek yerine `Microsoft.Extensions.AI` üzerinden strongly-typed yapılandırılmış çıktı (`GetResponseAsync<T>(...)` / `ChatResponseFormat.ForJsonSchema<T>()`) kullanılır:
- `IntentResult`: `{ Intent, Confidence, Reason }`
- `ExtractedTransactionDto`: `{ IsReadable, UnreadableReason, Type, Amount, Currency, Category, Description, TransactionDate }`
- `GeneratedSqlDto`: `{ CanAnswer, ExplanationIfCannot, Sql }`

**Önemli Kural:** LLM'in döndürdüğü JSON, C# nesnesine dönüştürülse bile **körlemesine güvenilmez.** Uygulama katmanında tutar `> 0`, kategori sabit listede mi, tarih makul aralıkta mı kontrolleri ayrıca yapılır.

### 4.3. Multimodal Fiş Fotoğrafı İşleme
- Telegram'dan fotoğraf geldiğinde en uygun çözünürlüklü versiyon seçilir.
- İndirmeden önce dosya boyutu kontrol edilir (ör. en fazla **5 MB**).
- Görsel geçici dosya oluşturmadan bellek içi `MemoryStream` / `byte[]` olarak `DataContent(bytes, "image/jpeg")` nesnesine çevrilip `ChatMessage` içine eklenir.
- Okuma sonucunda `IsReadable == false` veya tutar geçersizse kullanıcıya uydurma kayıt önerilmez; daha net fotoğraf veya metin yazması istenir.

---

## 5. Text-to-SQL Ajan Döngüsü ve Self-Correction

```mermaid
flowchart TD
    U["Kullanıcı Sorusu (Telegram)"] --> R["Intent Router"]
    R -->|"QueryData"| G["LLM: SQL Üret (Şema + Tarih + Kurallar)"]
    G --> V{"Katman 1: SqlSafetyValidator"}
    V -->|"Reddedildi"| LOG1["query_logs (ValidationRejected)"]
    LOG1 --> REJ["Kullanıcıya Güvenli Ret Mesajı"]
    V -->|"Geçti"| E["Katman 2 & 3: ReadOnlySqlExecutor (readonly_user + RLS + 3s timeout)"]
    E -->|"PostgreSQL Hatası"| RC{"Deneme < 2?"}
    RC -->|"Evet"| FIX["LLM: Hata Mesajıyla SQL'i Düzelt"]
    FIX --> V
    RC -->|"Hayır"| LOG2["query_logs (RetryExhausted)"]
    LOG2 --> FAIL["Kullanıcıya Anlaşılır Hata Mesajı"]
    E -->|"Başarılı Satırlar"| SUM["LLM: Sonucu Türkçe Özetle"]
    SUM --> LOG3["query_logs (Success + ms)"]
    LOG3 --> OUT["Telegram Yanıtı"]
```

**Tasarım Kuralları:**
- Modele veritabanının tamamı değil **yalnızca `transactions` tablosunun şeması** ve sabit kategori listesi verilir (`query_logs` ve `pending_transactions` şemaları modele hiç gösterilmez).
- Self-Correction döngüsü **en fazla 2 düzeltme denemesi** ile sınırlıdır (sonsuz döngü ve kota tüketimi engellenir).
- Düzeltilen her SQL mutlaka yeniden `SqlSafetyValidator` süzgecinden geçer.
- Sorgu `0` satır dönerse modele *"kayıt bulunamadı"* bilgisi net olarak verilir; halüsinasyonla sayı uydurması engellenir.

---

## 6. Çok Katmanlı Güvenlik Mimarisi (Defense-in-Depth)

Text-to-SQL ajanlarında tek bir güvenlik kontrolüne güvenmek tehlikelidir. Bu projede **4 bağımsız güvenlik katmanı** üst üste çalışır; biri atlatılsa bile alttaki katman saldırıyı durdurur.

### Katman 1 — Kod Seviyesi SQL Validasyonu (`SqlSafetyValidator`)
Üretilen SQL çalıştırılmadan önce şu kesin kurallardan geçer:
1. **Boşluk & Uzunluk Kontrolü:** Boş veya ör. 1500 karakterden uzun sorgular reddedilir.
2. **Yorum ve Çoklu İfade Yasağı:** `--`, `/*`, `*/` ve `;` (sondaki tek opsiyonel noktalı virgül temizlendikten sonra içeride kalan `;`) kesinlikle reddedilir.
3. **Yalnızca `SELECT` Kuralı:** Normalize edilmiş sorgu kesinlikle `SELECT ` ile başlamalıdır. İlk sürümde `WITH` (CTE) ile gizli veri değiştirme saldırılarını tamamen kapatmak için yalnızca düz `SELECT` sorgularına izin verilir.
4. **Yasaklı Anahtar Kelime ve Fonksiyonlar (Kelime Sınırı `\b` ile):**
   - DML/DDL/DCL: `INSERT`, `UPDATE`, `DELETE`, `DROP`, `ALTER`, `TRUNCATE`, `CREATE`, `GRANT`, `REVOKE`, `EXEC`, `CALL`, `COPY`, `SET`, `DO`, `VACUUM`, `MERGE`
   - Tehlikeli PostgreSQL fonksiyonları ve kataloglar: `pg_sleep`, `pg_read_file`, `pg_ls_dir`, `pg_catalog`, `information_schema`, `pg_shadow`, `pg_roles`, `dblink`, `lo_import`, `lo_export`, `set_config`
5. **Tablo Allowlist'i:** `FROM` ve `JOIN` ifadelerinde yalnızca `transactions` tablosuna izin verilir.
6. **Satır Sınırı (`LIMIT`):** Sorguda `LIMIT` yoksa (ve toplama fonksiyonu `COUNT`/`SUM` değilse) sonuna otomatik `LIMIT 100` eklenir; varsa `100` üstü değerler engellenir.

### Katman 2 — PostgreSQL Rol Ayrımı ve Motor Kilitleri
Veritabanında iki farklı kullanıcı ve iki farklı `NpgsqlDataSource` (DI'da Keyed Service) bulunur:

| Kullanıcı | Amaç | Yetkiler | Motor Kilitleri |
|---|---|---|---|
| `app_user` | Normal bot CRUD işlemleri | `transactions`, `pending_transactions`, `query_logs` üzerinde CRUD | Standart uygulama bağlantısı |
| `readonly_user` | **Yalnızca Text-to-SQL** | **Sadece `transactions` tablosunda `SELECT`** (diğer tabloları göremez!) | `default_transaction_read_only = on`, `statement_timeout = '3000ms'` |

### Katman 3 — Row-Level Security (RLS) ile Çoklu Kullanıcı İzolasyonu
LLM'in ürettiği SQL'e `WHERE telegram_user_id = ...` eklemesini beklemek güvenlik açığıdır (Prompt Injection ile kolayca bozulabilir). Bunun yerine izolasyon **PostgreSQL çekirdeğinde** zorlanır:

```sql
ALTER TABLE transactions ENABLE ROW LEVEL SECURITY;
ALTER TABLE transactions FORCE ROW LEVEL SECURITY;

CREATE POLICY transactions_user_isolation
    ON transactions
    FOR SELECT
    TO readonly_user
    USING (telegram_user_id = NULLIF(current_setting('app.current_user_id', true), '')::BIGINT);
```

`ReadOnlySqlExecutor`, AI sorgusunu çalıştırmadan önce aynı salt-okunur transaction içinde:
1. `SELECT set_config('app.current_user_id', @userId, true);` komutunu parametreli olarak yürütür (`true` = yalnızca bu transaction süresi boyunca geçerli).
2. Ardından AI'ın ürettiği `SELECT` sorgusunu çalıştırır.
3. Transaction kapanınca oturum değişkeni otomatik sıfırlanır (connection pooling sızıntısı olmaz!).

**Sonuç:** AI `SELECT * FROM transactions WHERE 1=1` bile yazsa, PostgreSQL yalnızca aktif Telegram kullanıcısının satırlarını döndürür.

### Katman 4 — Uygulama, Kota ve Sır Güvenliği
- **Kullanıcı Erişim Kontrolü:** `.env` içindeki opsiyonel `TELEGRAM__ALLOWED_USER_IDS` doluysa yalnızca izinli kullanıcılar botu kullanabilir; canlı demo için boş bırakılarak herkese (RLS ile izole biçimde) açılabilir.
- **Basit Hız Sınırı (Rate Limiting):** Gemini Free Tier kotasını korumak için kullanıcı başına dakikada ör. en fazla 10 AI isteği sınırı uygulanır.
- **Sır Yönetimi:** `.env` kesinlikle `.gitignore` içindedir; repoda yalnızca şablon `.env.example` bulunur. Hiçbir log satırına API key veya Bot Token yazılmaz.

---

## 7. Veritabanı Başlatma Taslağı (`db/init.sql`)

PostgreSQL container'ı ilk kez başlatıldığında `/docker-entrypoint-initdb.d/init.sql` dosyasını otomatik çalıştırır. Bu dosya sırasıyla:
1. `transactions`, `pending_transactions` ve `query_logs` tablolarını oluşturur.
2. Performans indekslerini ekler:
   - `idx_transactions_user_date ON transactions (telegram_user_id, transaction_date DESC)`
   - `idx_transactions_user_category ON transactions (telegram_user_id, category)`
   - `idx_pending_user_status ON pending_transactions (telegram_user_id, status)`
3. `app_user` ve `readonly_user` rollerini en az yetki prensibiyle (Least Privilege) tanımlar.
4. `readonly_user` üzerine `default_transaction_read_only = on` ve `statement_timeout = '3000ms'` ayarlarını kilitler.
5. `transactions` tablosunda RLS politikasını etkinleştirir.

> *Not:* İlk geliştirme fazında şifreler `.env` üzerinden Docker entrypoint script'iyle veya yerel geliştirme için ayrı tutulacak şekilde temizce yapılandırılacaktır.

---

## 8. Docker Compose ve Taşınabilirlik Mimarisi

### 8.1. Tek Dosyada Çift Profil (`docker-compose.yml`)
Sistem en fazla 3 servis tanımlar:
1. **`postgres`:** `postgres:16-alpine`, named volume (`pgdata`), healthcheck ve `./db/init.sql` mount.
2. **`finance-bot`:** `.NET 10` multi-stage `Dockerfile` ile oluşturulan uygulama container'ı, `postgres` sağlıklı olunca başlar (`depends_on: condition: service_healthy`).
3. **`ollama` (`profiles: ["local-ai"]`):** Varsayılan açılışta çalışmaz; yalnızca lokal GPU'lu ortamda `--profile local-ai` verildiğinde NVIDIA GPU passthrough ile ayağa kalkar.

### 8.2. Ortamlar Arası Geçiş

| Ortam | Çalıştırma Komutu | AI Sağlayıcı |
|---|---|---|
| **Kendi PC'n (Windows — Geliştirme)** | `docker compose up -d postgres` + lokal `dotnet run` (veya `docker compose up -d`) | `AI__Provider=Gemini` |
| **Okul PC'si (Ubuntu + RTX 5060 Ti — Lokal AI)** | `docker compose --profile local-ai up -d` | `AI__Provider=Ollama` |

### 8.3. Ortak / Okul Bilgisayarı Güvenlik Protokolü
1. Okul bilgisayarına **kişisel GitHub, Google veya Telegram hesabı girilmez**.
2. Public GitHub reposu şifresiz `git clone` ile çekilir (veya V2'de GHCR public Docker imajı indirilir).
3. Sadece `.env` dosyası oluşturulur; bu projeye özel oluşturulmuş bir Telegram Bot Token ve (kullanılıyorsa) ayrı bir Gemini API Key yazılır.
4. Bilgisayar aniden teslim edilirse `@BotFather`'dan `/revoke` ile bot token'ı saniyeler içinde geçersiz kılınır; veriler zaten `/export` ile Telegram'a yedeklenebilir.

---

## 9. Test ve Değerlendirme Stratejisi

### 9.1. Unit Testler (`FinQueryAgent.UnitTests`) — İnternet ve AI Gerektirmez
- **`SqlSafetyValidatorTests`:** Geçerli `SELECT` sorgularının geçtiğini; `; DROP TABLE`, `WITH ... DELETE`, `UPDATE`, `INSERT`, `pg_sleep`, `information_schema`, `--` yorum enjeksiyonu ve tablo dışı sorguların tamamının reddedildiğini kanıtlar.
- **DTO & Kategori Doğrulama Testleri:** Negatif tutar, geçersiz kategori, boş açıklama gibi durumların yakalandığını doğrular.

### 9.2. Veritabanı Güvenlik Doğrulaması
- PostgreSQL ayaktayken `readonly_user` ile yapılan yazma denemesinin (`DELETE`), `pg_sleep(5)` denemesinin (timeout) ve başka bir `telegram_user_id` verisini okuma denemesinin (RLS -> 0 satır) veritabanı motoru tarafından engellendiği doğrulanır.

### 9.3. AI Eval Benchmark (`FinQueryAgent.EvalTests`)
- Varsayılan `dotnet test` koşusunda CI/hızlı geliştirmeyi yavaşlatmamak için `[Trait("Category", "Eval")]` etiketiyle ayrılır.
- 15–20 gerçekçi Türkçe vakayı seçili `AI__Provider` (Gemini veya Ollama) ile çalıştırıp doğruluk yüzdesi ve ortalama yanıt süresini raporlar.

---

## 10. Kodlama Kuralları ve Git / Commit Standardı

- **Asenkron Programlama:** Tüm I/O işlemleri (`Npgsql`, `Telegram.Bot`, `IChatClient`) `async`/`await` ile yazılır ve `CancellationToken` zincir boyunca taşınır.
- **Yapılandırılmış Loglama:** `Console.WriteLine` kullanılmaz; tüm olaylar `ILogger<T>` üzerinden parametreli şablonlarla (`_logger.LogInformation("Query executed for {UserId} in {ElapsedMs}ms", ...)`) yazılır.
- **Null Güvenliği:** Tüm projelerde `<Nullable>enable</Nullable>` açık tutulur.
- **Conventional Commits Standardı:**
  - `chore:` — Proje iskeleti, Docker, `.gitignore`, paket kurulumları
  - `docs:` — Dokümantasyon ve `README.md` güncellemeleri
  - `feat:` — Yeni özellik (Telegram handler, Gemini extraction, Text-to-SQL vb.)
  - `fix:` — Hata düzeltmeleri
  - `refactor:` — Davranış değiştirmeden kod iyileştirme
  - `test:` — Unit, güvenlik ve eval testleri
- **Kural:** Kırık derlenen kod veya `.env` dosyası asla commit edilmez. Her mantıksal faz sonunda temiz ve anlamlı tek bir commit atılır.
