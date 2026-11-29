-- Owner decision 2026-11-03: Sales / Reception no longer has manual follow-ups («متابعاتي»: UI, route, list and creation removed). Its
-- key is revoked from the role; the Manager keeps it for the historical follow-ups. Follow-ups, leads and their history are untouched.
DELETE FROM identity.role_permissions rp
USING identity.roles r
WHERE r.id = rp.role_id AND r.name = 'SALES_RECEPTION' AND rp.permission_key = 'Crm.FollowUps.Manage';
