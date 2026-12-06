-- Migration 001: Sesli mesaj (VoiceNote) kaynağı için CHECK kısıtlarını güncelle
ALTER TABLE transactions
    DROP CONSTRAINT IF EXISTS transactions_source_type_check,
    ADD CONSTRAINT transactions_source_type_check
        CHECK (source_type IN ('Text', 'ReceiptImage', 'VoiceNote'));

ALTER TABLE pending_transactions
    DROP CONSTRAINT IF EXISTS pending_transactions_source_type_check,
    ADD CONSTRAINT pending_transactions_source_type_check
        CHECK (source_type IN ('Text', 'ReceiptImage', 'VoiceNote'));