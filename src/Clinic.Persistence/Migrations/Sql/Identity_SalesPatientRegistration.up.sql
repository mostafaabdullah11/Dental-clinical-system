-- Owner correction 2026-11-05: Sales / Reception DOES register new patients (Walk-In / direct, as before the Moderator decision of
-- 2026-11-03); the Moderator keeps its own intake as well. Only patient registration is restored: creating brand-new Leads stays with
-- the Manager and the Moderator. A Sales registration still has no Original Sales Employee and earns no commission.
INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Patients.Register' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';
