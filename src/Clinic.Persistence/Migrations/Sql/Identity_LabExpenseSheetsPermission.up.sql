-- Owner decision 2026-11-21: «مصاريف المعمل» (Fixed / Removable Prosthetics) and «مصاريف الزراعة» (Implant parts) are read by Sales /
-- Reception (read-only, a narrow Owner-approved exception) and by the Manager. The sheets carry no contact data, no Doctor share or
-- percentage and no clinical note; DOCTOR and MODERATOR never get the key.
INSERT INTO identity.permissions (key) VALUES ('Reports.LabExpenses.Read');

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Reports.LabExpenses.Read' FROM identity.roles r WHERE r.name IN ('SALES_RECEPTION', 'MANAGER');
