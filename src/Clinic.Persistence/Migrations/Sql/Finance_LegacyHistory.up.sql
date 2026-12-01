-- Owner decision O45 (2026-12-01): the cleaned history of the clinic's old daily sheet.
-- * legacy_history_entries: the rows as written (read-only history; never charges, payments, commission or Doctor share);
-- * legacy_opening_balances + one LegacyBalance charge per patient: the verified opening balance, collectable like any charge;
-- * legacy_import_batches: one Manager import call (idempotency key, counts, source workbook hash).
-- Insert-only like the ledger: clinic_app gets SELECT, INSERT only, and a guard trigger refuses UPDATE / DELETE for everyone.

CREATE FUNCTION finance.tg_legacy_history_immutable() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'legacy history is insert-only (%)', TG_TABLE_NAME USING ERRCODE = '23514';
END
$$;
CREATE TRIGGER trg_legacy_import_batches_immutable BEFORE UPDATE OR DELETE ON finance.legacy_import_batches
    FOR EACH ROW EXECUTE FUNCTION finance.tg_legacy_history_immutable();
CREATE TRIGGER trg_legacy_history_entries_immutable BEFORE UPDATE OR DELETE ON finance.legacy_history_entries
    FOR EACH ROW EXECUTE FUNCTION finance.tg_legacy_history_immutable();
CREATE TRIGGER trg_legacy_opening_balances_immutable BEFORE UPDATE OR DELETE ON finance.legacy_opening_balances
    FOR EACH ROW EXECUTE FUNCTION finance.tg_legacy_history_immutable();

-- An opening balance points at a LegacyBalance charge of the same patient with the same amount.
CREATE FUNCTION finance.tg_legacy_opening_balances_charge() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM finance.patient_charges c
                   WHERE c.id = NEW.charge_id AND c.patient_id = NEW.patient_id AND c.charge_kind = 'LegacyBalance'
                     AND c.original_price = NEW.amount) THEN
        RAISE EXCEPTION 'legacy.opening_balance_charge_mismatch' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END
$$;
CREATE TRIGGER trg_legacy_opening_balances_charge BEFORE INSERT ON finance.legacy_opening_balances
    FOR EACH ROW EXECUTE FUNCTION finance.tg_legacy_opening_balances_charge();

-- A LegacyBalance charge exists only together with its opening-balance record (checked at commit).
CREATE FUNCTION finance.tg_patient_charges_legacy_record() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.charge_kind = 'LegacyBalance'
       AND NOT EXISTS (SELECT 1 FROM finance.legacy_opening_balances b WHERE b.charge_id = NEW.id) THEN
        RAISE EXCEPTION 'legacy.balance_without_record' USING ERRCODE = '23514';
    END IF;
    RETURN NULL;
END
$$;
CREATE CONSTRAINT TRIGGER trg_patient_charges_legacy_record AFTER INSERT ON finance.patient_charges
    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION finance.tg_patient_charges_legacy_record();

GRANT SELECT, INSERT ON finance.legacy_import_batches, finance.legacy_history_entries, finance.legacy_opening_balances TO clinic_app;
GRANT SELECT ON finance.legacy_import_batches, finance.legacy_history_entries, finance.legacy_opening_balances TO clinic_backup;
