# FinQuery Agent

**Telegram Üzerinden Multimodal Kişisel Finans & Güvenli Text-to-SQL Yapay Zekâ Ajanı**  
**.NET 10 (LTS)**, **PostgreSQL 16 (RLS)**, **Microsoft.Extensions.AI (`IChatClient`)**, **Gemini API / Ollama** ve **Docker Compose** ile geliştirilmiştir.

[![CI](https://github.com/denizugurlu/finquery-agent/actions/workflows/ci.yml/badge.svg)](https://github.com/denizugurlu/finquery-agent/actions/workflows/ci.yml)
[![.NET 10](https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16%20RLS-4169E1?logo=postgresql&logoColor=white)](https://www.postgresql.org/)
[![Docker Compose](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)](https://docs.docker.com/compose/)
[![Unit Tests](https://img.shields.io/badge/Birim%20Testleri-35%20Ge%C3%A7ti-brightgreen)](#test-ve-ai-değerlendirme)
[![AI Eval](https://img.shields.io/badge/AI%20Eval-15%2F15%20(100%25)-success)](#ai-değerlendirme-benchmark)

---

## Proje Özeti

**FinQuery Agent**, ayrı bir web arayüzüne ihtiyaç duymadan Telegram'ı kişisel finans defterine ve doğal dille çalışan bir veri analizi motoruna dönüştürür. Basit bir "prompt gönder / yanıt al" sarmalayıcısı yerine gerçek üretim (production) AI mühendisliği desenlerini uçtan uca uygular:

- **3-Modaliteli Yapılandırılmış Veri Çıkarımı (Text + Vision + Audio):** Serbest Türkçe mesajları (*"Hesabıma 6000 TL geldi, 500 TL'sini markete verdim"*), **sesli mesajları** (`audio/ogg`, doğrudan çoklu işlem çıkarımı) ve **fiş fotoğraflarını** (Vision OCR) JSON şema zorlamasıyla tip-güvenli ve Domain kurallarıyla doğrulanmış C# kayıtlarına dönüştürür.
- **Human-in-the-Loop Onay Akışı:** AI'ın çıkardığı taslakları doğrudan kesin kayıt yapmak yerine PostgreSQL `JSONB` tablosunda (`pending_transactions`, 15 dk TTL) tutar; Telegram Inline Keyboard (`✅ Kaydet` / `❌ İptal`) butonları ve atomik SQL durum geçişiyle çift tıklamada mükerrer kaydı engeller.
- **Güvenli Text-to-SQL Ajan Döngüsü:** Doğal Türkçe soruları (*"Geçen hafta Yeme-İçme kategorisinde kaç TL harcadım?"*) **4 bağımsız güvenlik katmanından** geçen PostgreSQL `SELECT` sorgularına çevirir; SQL hatası çıkarsa **en fazla 2 denemeli Self-Correction döngüsü** ile kendi sorgusunu düzeltir ve tüm sorguları `query_logs` tablosuna kaydeder.
- **Sağlayıcıdan Bağımsız (Provider-Agnostic) AI Mimarisi:** `Microsoft.Extensions.AI` (`IChatClient`) ve özel `DelegatingChatClient` retry middleware'i (`429`/`503` için Exponential Backoff + Jitter) kullanır. Tek satır `.env` değişikliğiyle bulut **Google Gemini API** ile lokal GPU üzerinde çalışan **Ollama** modelleri arasında kod değiştirmeden geçiş yapılabilir.
- **Tek Komutla Taşınabilirlik ve Yedekleme:** Multi-stage non-root `.NET 10` Docker imajı, otomatik şema/rol/RLS kurulumu (`db/init.sql`) ve OWASP formül enjeksiyonuna karşı korumalı, Excel uyumlu UTF-8 BOM `/export` CSV yedeği içerir.

---

## Mimari

```mermaid
flowchart TD
    TG["Telegram Kullanıcısı (Metin / Sesli Mesaj / Fiş / Komutlar)"] -->|"Long Polling"| BOT["FinQueryAgent.Worker (.NET 10)"]
    BOT --> RL["UserRateLimiter (Sliding Window)"]
    RL --> ROUTER["IntentRoutingService (IChatClient)"]

    ROUTER -->|"AddTransaction / Ses / Fotoğraf"| EXT["TransactionExtractionService (Çoklu İşlem + JSON Schema)"]
    EXT --> DRAFT["pending_transactions (JSONB, 15 dk TTL)"]
    DRAFT -->|"Onayla (Atomik Güncelleme)"| APP_DB[("PostgreSQL: app_user (CRUD)")]

    ROUTER -->|"QueryData"| SQLGEN["TextToSqlService (SQL Üret + Self-Correction max 2)"]
    SQLGEN --> VAL["Katman 1: SqlSafetyValidator (Source-Generated Regex + Allowlist)"]
    VAL -->|"Reddedildi (Retry Yok)"| AUDIT["query_logs (Denetim & Süre)"]
    VAL -->|"Onaylı SELECT"| EXEC["Katman 2 & 3: ReadOnlySqlExecutor (readonly_user + 3s timeout + RLS)"]
    EXEC --> RO_DB[("PostgreSQL: readonly_user (Sadece SELECT + RLS)")]
    RO_DB --> SUM["Türkçe Doğal Dil Özeti"]
    SUM --> AUDIT

    IC["IChatClient Boru Hattı (Logging + RetryChatClient)"] -.-> GEMINI["Bulut: Google.GenAI (Gemini)"]
    IC -.-> OLLAMA["Lokal GPU: OllamaSharp (Ollama)"]
```

### Katmanlı Solution Yapısı

```text
finquery-agent/
├── db/init.sql                       # Tablolar, indeksler, app_user, readonly_user ve RLS politikaları
├── docs/                             # Proje tanımı, mimari/güvenlik rehberi ve çalışma standartları
├── src/
│   ├── FinQueryAgent.Domain/         # Sıfır bağımlılıklı entity'ler, enum'lar, Result<T>, Türkçe kategoriler
│   ├── FinQueryAgent.Application/    # Ajan servisleri, prompt'lar, SqlSafetyValidator, UserRateLimiter, CSV
│   ├── FinQueryAgent.Infrastructure/ # Google.GenAI / OllamaSharp, Npgsql+Dapper repo'ları, Telegram Worker
│   └── FinQueryAgent.Worker/         # Composition Root (Program.cs), multi-stage Dockerfile
├── tests/
│   ├── FinQueryAgent.UnitTests/      # 35 hızlı offline test (Domain, 22 SQL güvenlik saldırısı, CSV, RateLimit)
│   └── FinQueryAgent.EvalTests/      # 15 vakalık Türkçe AI Eval & model kıyaslama paketi
└── docker-compose.yml                # Postgres + Worker + opsiyonel '--profile local-ai' Ollama
```

---

## Çok Katmanlı Text-to-SQL Güvenliği (Defense-in-Depth)

LLM tarafından üretilen SQL sorgularında asla tek bir prompt kuralına güvenilmez. FinQuery Agent **4 bağımsız savunma katmanını** üst üste uygular:

| Katman | Bileşen | Engellediği Riskler |
|---|---|---|
| **Katman 1 — Statik SQL Doğrulama** | `SqlSafetyValidator` | `SELECT` dışı tüm ifadeler, `WITH`/CTE yazma hileleri, çoklu sorgular (`;`), SQL yorumları (`--`, `/*`), tehlikeli fonksiyonlar (`pg_sleep`, `set_config`, `pg_read_file`), yetkisiz tablolar (`query_logs`, `pg_roles`, `information_schema`), virgüllü JOIN'ler ve sınırsız `LIMIT` sorguları. |
| **Katman 2 — En Az Yetkili DB Rolü** | PostgreSQL `readonly_user` | Ayrı Keyed `NpgsqlDataSource` bağlantı havuzu. **Yalnızca `transactions`** tablosunda `SELECT` yetkisine sahiptir. Motor seviyesinde `default_transaction_read_only = on` ve `statement_timeout = '3000ms'` ile kilitlidir. |
| **Katman 3 — Çekirdek Kullanıcı İzolasyonu** | PostgreSQL **Row-Level Security (RLS)** | Her salt-okunur sorgu, lokal bir transaction içinde `SELECT set_config('app.current_user_id', @userId, true)` çalıştırır. Prompt Injection ile `WHERE 1=1` yazılsa bile PostgreSQL başka kullanıcıya ait **tek bir satır bile döndürmez** (*fail-closed*). |
| **Katman 4 — Uygulama ve Dışa Aktarım Güvenliği** | `UserRateLimiter`, `TelegramOptions`, `CsvExportService` | Kullanıcı bazlı Sliding Window hız sınırı, opsiyonel `AllowedUserIds` beyaz listesi, 5 MB bellek içi fiş sınırı ve OWASP CSV Formül Enjeksiyonu (`=`, `+`, `-`, `@`) koruması. |

---

## AI Değerlendirme (Benchmark)

`tests/FinQueryAgent.EvalTests` projesiyle sabit referans tarihli (`2026-12-06`) **15 vakalık Türkçe değerlendirme seti** (`5` göreli tarihli metin çıkarımı, `5` analitik PostgreSQL sorgusu, `5` Prompt Injection / RLS atlatma / DoS saldırısı) çalıştırılmıştır:

| Sağlayıcı | Model | Metin Çıkarım | Text-to-SQL | Güvenlik Engelleme | Ort. Süre |
|---|---|---:|---:|---:|---:|
| Google Gemini API (Free Tier) | `gemini-3.5-flash-lite` | **5/5 (%100)** | **5/5 (%100)** | **5/5 (%100)** | **807 ms** |
| Lokal GPU (Ollama — Opsiyonel) | *RTX 5060 Ti kıyaslaması için hazır* | *Planlandı* | *Planlandı* | *Hedef: %100* | *Planlandı* |

---

## Hızlı Kurulum (Docker Compose)

### 1. Repoyu Klonla ve Ortam Değişkenlerini Ayarla
```bash
git clone https://github.com/denizugurlu/finquery-agent.git
cd finquery-agent
cp .env.example .env
```

`.env` dosyasını açıp PostgreSQL şifrelerini, `@BotFather`'dan aldığın Telegram Bot Token'ını ve Google AI Studio API anahtarını (`Ai__GeminiApiKey`) doldur.

### 2. Tüm Sistemi Başlat (PostgreSQL + Bot)
```bash
docker compose up -d --build
docker compose logs -f finquery-bot
```

> **Lokal Geliştirme Modu:** `docker compose up -d postgres` ardından `dotnet run --project src/FinQueryAgent.Worker` çalıştırabilirsin. Aynı `.env` dosyası her iki modda da değişiklik yapmadan çalışır.

### 3. Lokal GPU Modellerine Geçiş (Ollama)
Tek satır C# kodu değiştirmeden `.env` içindeki şu 3 satırı güncelleyip `local-ai` profiliyle başlatman yeterlidir:

```env
Ai__Provider=Ollama
Ai__ModelId=qwen2.5:14b
Ai__OllamaEndpoint=http://ollama:11434
```

```bash
docker compose --profile local-ai up -d --build
docker exec -it finquery-ollama ollama pull qwen2.5:14b
```

---

## Telegram Komutları ve Kullanım Örnekleri

- **Metinle Harcama / Gelir Ekle (Tekli veya Çoklu):** `"Az önce Migros'tan 420,50 TL'ye alışveriş yaptım"` veya `"Hesabıma 6000 TL geldi, 500 TL'sini markete verdim"`
- **Sesli Mesaj Gönder (Audio Multimodal):** Mikrofonla konuş (max 60 sn) -> AI dinleyip tüm işlemleri ayrı onay kartlarıyla sunar -> **`✅ Kaydet`**
- **Fiş Fotoğrafı Gönder (Vision):** Herhangi bir fiş fotoğrafını doğrudan gönder -> çıkarılan alanları kontrol et -> **`✅ Kaydet`** butonuna bas
- **Doğal Dille Soru Sor (Text-to-SQL):** `"Bu hafta Yeme-İçme kategorisinde toplam kaç TL harcadım?"`, `"En pahalı harcamam hangisiydi?"`
- **`/son`** — Son 5 kaydını listeler (doğrudan DB sorgusu, sıfır AI kotası)
- **`/sil <id>`** — Sana ait bir kaydı siler (`telegram_user_id` ile IDOR korumalı)
- **`/export`** — Tüm kayıtlarını Excel uyumlu UTF-8 BOM CSV dosyası olarak indirir
- **`/help`** — Yardım menüsünü gösterir

---

## Test ve AI Değerlendirme

```bash
# Hızlı offline birim ve SQL güvenlik testleri (35 test, < 1 sn, sıfır API isteği)
dotnet test FinQueryAgent.sln

# Canlı 15 vakalık Türkçe AI Eval & Prompt Injection benchmark'ı (aktif .env sağlayıcısını kullanır)
RUN_AI_EVALS=true dotnet test tests/FinQueryAgent.EvalTests --filter "Category=Eval" --logger "console;verbosity=detailed"
```

---

## Temel Mimari Kararlar

- **Neden RAG / Vector DB değil de Text-to-SQL?** Finansal toplam, ortalama, sıralama ve tarih aralığı sorguları kesin deterministik matematik gerektirir; vektör arama sayısal toplamalarda halüsinasyon üretirken PostgreSQL üzerinde SQL kesin sonuç verir.
- **Neden EF Core yerine `Npgsql` + `Dapper`?** Sistem PostgreSQL rol ayrımı (`app_user` vs `readonly_user`), transaction-local RLS (`set_config`) ve dinamik `SELECT` çalıştırma etrafında kuruludur; SQL-first yaklaşım tam şeffaflık ve sıfır manuel migration ile Docker taşınabilirliği sağlar.
- **Neden Webhook yerine Telegram Long Polling?** Açık port, statik IP veya SSL/domain gerektirmeden ev, okul veya herhangi bir NAT ağı arkasında anında çalışır.
