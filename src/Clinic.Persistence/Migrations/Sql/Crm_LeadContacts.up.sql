-- Lead contact workflow (Owner decision 2026-11-13). Least privilege as for the rest of crm (SECURITY_DESIGN.md §15):
-- the contact history is insert-only for the application (no UPDATE, no DELETE grant: a recorded contact is never rewritten),
-- and the Lead's newest outcome / time are the only new updatable columns. The Worker gets nothing: it never reads contact data.
GRANT SELECT, INSERT ON crm.lead_contact_attempts TO clinic_app;
GRANT UPDATE (last_contact_outcome, last_contact_at) ON crm.leads TO clinic_app;
GRANT SELECT ON crm.lead_contact_attempts TO clinic_backup;
