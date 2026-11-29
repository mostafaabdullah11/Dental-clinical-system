-- Live «الملف مفتوح عند الطبيب» presence (Owner decision 2026-11-14). The open page re-uses one row per Doctor and patient, so
-- the application may update only the presence columns and never deletes (no DELETE grant on any table, AC-STAFF-011): a closed or
-- stale row simply stops counting. The Worker gets nothing; the backup role reads it like every other table.
GRANT SELECT, INSERT ON clinical.doctor_workspace_presence TO clinic_app;
GRANT UPDATE (visit_id, opened_at, last_seen_at, closed_at) ON clinical.doctor_workspace_presence TO clinic_app;
GRANT SELECT ON clinical.doctor_workspace_presence TO clinic_backup;
