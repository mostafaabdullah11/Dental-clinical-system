-- Owner decision 2026-11-13: the Daily Sheet is read by Sales / Reception and by the Manager. It carries patient contact data
-- (the phone), so it is never mapped to DOCTOR; the Moderator has intake keys only and does not get it either.
INSERT INTO identity.permissions (key) VALUES ('Reports.DailySheet.Read');

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Reports.DailySheet.Read' FROM identity.roles r WHERE r.name IN ('SALES_RECEPTION', 'MANAGER');
