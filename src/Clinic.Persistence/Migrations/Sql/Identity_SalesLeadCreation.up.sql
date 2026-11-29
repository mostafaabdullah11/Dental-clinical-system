-- Owner decision 2026-11-27: Sales / Reception may create a new Lead directly from «عملائي المحتملون» (Crm.Leads.Create). The Lead is
-- always owned by the creating employee (a Sales caller cannot name another owner). The Moderator keeps its intake key
-- (Intake.Leads.Create) and the Manager keeps Crm.Leads.Create; DOCTOR and MODERATOR never get this key.
INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Crm.Leads.Create' FROM identity.roles r WHERE r.name = 'SALES_RECEPTION';
