-- Owner decision 2026-11-01: a prescription item records the structured catalog product it came from (NULL = the explicit custom
-- fallback). The item stays editable while the Visit is open (and through the audited correction), so the column joins the
-- column-restricted UPDATE grant of the other item fields.
GRANT UPDATE (catalog_code) ON prescriptions.prescription_items TO clinic_app;
