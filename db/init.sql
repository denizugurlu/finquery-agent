-- ============================================================================
-- FinQuery Agent — PostgreSQL İlk Kurulum, Rol Ayrımı ve RLS Betiği
-- PostgreSQL 16 (Docker /docker-entrypoint-initdb.d/init.sql)
-- ============================================================================

-- 1. Ortam değişkenlerini psql değişkenlerine al (şifreler kaynak koda gömülmez)
\getenv postgres_db POSTGRES_DB
\getenv app_user DB_APP_USER
\getenv app_password DB_APP_PASSWORD
\getenv readonly_user DB_READONLY_USER
\getenv readonly_password DB_READONLY_PASSWORD

-- 2. Kesinleşmiş gelir/gider kayıtları tablosu
CREATE TABLE IF NOT EXISTS transactions (
    id               BIGSERIAL PRIMARY KEY,
    telegram_user_id BIGINT         NOT NULL,
    type             VARCHAR(16)    NOT NULL CHECK (type IN ('Income', 'Expense')),
    amount           NUMERIC(12, 2) NOT NULL CHECK (amount > 0),
    currency         VARCHAR(3)     NOT NULL DEFAULT 'TRY' CHECK (currency IN ('TRY', 'USD', 'EUR')),
    category         VARCHAR(50)    NOT NULL,
    description      VARCHAR(255)   NOT NULL,
    transaction_date DATE           NOT NULL,
        source_type      VARCHAR(16)    NOT NULL CHECK (source_type IN ('Text', 'ReceiptImage', 'VoiceNote')),
    created_at       TIMESTAMPTZ    NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_transactions_user_date
    ON transactions (telegram_user_id, transaction_date DESC);

CREATE INDEX IF NOT EXISTS idx_transactions_user_category
    ON transactions (telegram_user_id, category);

-- 3. Human-in-the-Loop onay bekleyen geçici işlem taslakları
CREATE TABLE IF NOT EXISTS pending_transactions (
    id               UUID        PRIMARY KEY,
    telegram_user_id BIGINT      NOT NULL,
    chat_id          BIGINT      NOT NULL,
    payload_json     JSONB       NOT NULL,
        source_type      VARCHAR(16)    NOT NULL CHECK (source_type IN ('Text', 'ReceiptImage', 'VoiceNote')),
    status           VARCHAR(16) NOT NULL DEFAULT 'Pending'
                                 CHECK (status IN ('Pending', 'Confirmed', 'Cancelled', 'Expired')),
    created_at       TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    expires_at       TIMESTAMPTZ NOT NULL
);

CREATE INDEX IF NOT EXISTS idx_pending_user_status
    ON pending_transactions (telegram_user_id, status);

-- 4. AI & Text-to-SQL gözlemlenebilirlik ve güvenlik denetim kayıtları
CREATE TABLE IF NOT EXISTS query_logs (
    id               BIGSERIAL   PRIMARY KEY,
    telegram_user_id BIGINT      NOT NULL,
    user_question    TEXT        NOT NULL,
    generated_sql    TEXT        NULL,
    status           VARCHAR(24) NOT NULL
                                 CHECK (status IN ('Success', 'ValidationRejected', 'ExecutionFailed', 'RetryExhausted')),
    error_detail     TEXT        NULL,
    retry_count      INT         NOT NULL DEFAULT 0 CHECK (retry_count >= 0),
    execution_ms     INT         NOT NULL DEFAULT 0 CHECK (execution_ms >= 0),
    ai_provider      VARCHAR(32) NOT NULL,
    model_name       VARCHAR(64) NOT NULL,
    created_at       TIMESTAMPTZ NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_query_logs_user_created
    ON query_logs (telegram_user_id, created_at DESC);

-- 5. En Az Yetki (Least Privilege) Rolleri: app_user ve readonly_user
CREATE ROLE :"app_user" WITH LOGIN PASSWORD :'app_password';
CREATE ROLE :"readonly_user" WITH LOGIN PASSWORD :'readonly_password';

-- Varsayılan PUBLIC erişimini daralt
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

-- app_user: Uygulama CRUD işlemleri (DDL / DROP TABLE yetkisi YOK!)
GRANT CONNECT ON DATABASE :"postgres_db" TO :"app_user";
GRANT USAGE ON SCHEMA public TO :"app_user";
GRANT SELECT, INSERT, UPDATE, DELETE ON TABLE transactions, pending_transactions, query_logs TO :"app_user";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO :"app_user";

-- readonly_user: YALNIZCA Text-to-SQL için transactions tablosunda SELECT
GRANT CONNECT ON DATABASE :"postgres_db" TO :"readonly_user";
GRANT USAGE ON SCHEMA public TO :"readonly_user";
GRANT SELECT ON TABLE transactions TO :"readonly_user";

-- Katman 2 Motor Kilitleri: Yazmayı ve ağır/DoS sorgularını DB çekirdeğinde engelle
ALTER ROLE :"readonly_user" SET default_transaction_read_only = on;
ALTER ROLE :"readonly_user" SET statement_timeout = '3000ms';

-- 6. Katman 3: Row-Level Security (RLS) ile Çoklu Kullanıcı İzolasyonu
ALTER TABLE transactions ENABLE ROW LEVEL SECURITY;
ALTER TABLE transactions FORCE ROW LEVEL SECURITY;

-- Güvenilir backend bağlantısı (app_user) kendi parametreli sorgularıyla çalışır
CREATE POLICY transactions_app_user_all
    ON transactions
    FOR ALL
    TO :"app_user"
    USING (true)
    WITH CHECK (true);

-- AI sorguları (readonly_user) yalnızca oturumda tanımlanan telegram_user_id satırlarını görebilir
CREATE POLICY transactions_readonly_user_isolation
    ON transactions
    FOR SELECT
    TO :"readonly_user"
    USING (
        telegram_user_id = NULLIF(current_setting('app.current_user_id', true), '')::BIGINT
    );