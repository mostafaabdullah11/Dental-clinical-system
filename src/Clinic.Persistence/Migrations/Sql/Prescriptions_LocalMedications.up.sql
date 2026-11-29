-- Owner decision 2026-11-01: the clinic's own medicines («إضافة علاج غير موجود»), reusable by every prescriber. Append-only: the
-- application may add and read them, never change or delete them. Category and form are the catalog's closed lists.
ALTER TABLE prescriptions.local_medications
    ADD CONSTRAINT ck_local_medications_category
        CHECK (category IN ('analgesic', 'antibiotic', 'mouthwash', 'topical', 'antifungal', 'postop', 'pediatric')),
    ADD CONSTRAINT ck_local_medications_form
        CHECK (form IN ('Tablet', 'Capsule', 'Syrup', 'Suspension', 'Mouthwash', 'Gel', 'Paste')),
    ADD CONSTRAINT ck_local_medications_text
        CHECK (btrim(name) <> '' AND btrim(strength) <> '' AND btrim(normalized_key) <> '');

GRANT SELECT, INSERT ON prescriptions.local_medications TO clinic_app;
GRANT SELECT ON prescriptions.local_medications TO clinic_backup;
