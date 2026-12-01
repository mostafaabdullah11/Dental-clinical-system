-- Owner decision O45 (2026-12-01): the Manager imports the cleaned history of the old daily sheet (read-only history rows and verified
-- opening balances as LegacyBalance charges). MANAGER only — it writes patient finance data; never DOCTOR, SALES_RECEPTION or MODERATOR.
INSERT INTO identity.permissions (key) VALUES ('Finance.LegacyHistory.Import');
INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Finance.LegacyHistory.Import' FROM identity.roles r WHERE r.name = 'MANAGER';
