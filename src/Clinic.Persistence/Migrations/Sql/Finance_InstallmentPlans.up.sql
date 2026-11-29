-- Owner decision 2026-10-31: installment months of a Fixed / Removable Prosthetics case, entered by the Doctor before the case's
-- first charge. The plan itself is derived from the ledger on read; only the months are stored, insert-only (R1).
CREATE FUNCTION finance.tg_installment_plan_revisions_guard() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM clinical.treatment_cases c JOIN clinical.procedure_types t ON t.id = c.procedure_type_id
                   WHERE c.id = NEW.treatment_case_id AND t.code IN ('FixedProsthetics', 'RemovableProsthetics')) THEN
        RAISE EXCEPTION 'installment months exist only for Fixed / Removable Prosthetics cases' USING ERRCODE = '23514';
    END IF;
    IF EXISTS (SELECT 1 FROM finance.patient_charges ch WHERE ch.treatment_case_id = NEW.treatment_case_id) THEN
        RAISE EXCEPTION 'installment months are locked once the case has a charge' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END
$$;
CREATE TRIGGER trg_installment_plan_revisions_guard BEFORE INSERT ON finance.installment_plan_revisions
    FOR EACH ROW EXECUTE FUNCTION finance.tg_installment_plan_revisions_guard();

GRANT SELECT, INSERT ON finance.installment_plan_revisions TO clinic_app;
GRANT SELECT ON finance.installment_plan_revisions TO clinic_backup;
