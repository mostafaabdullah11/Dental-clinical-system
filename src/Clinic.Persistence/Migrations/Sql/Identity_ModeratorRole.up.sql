-- Owner decision 2026-11-03: a fourth application role, MODERATOR. Its only job is intake: register a new Lead or a direct (Walk-In)
-- Patient and assign it, at creation, to an active Sales / Reception employee. It holds the four Intake keys and nothing else (no
-- inbox, no patient directory, no CRM management, no scheduling, clinical, finance, expense, payroll or report key).
--
-- Creating brand-new Leads / Patients is no longer Sales / Reception work: the two creation routes now require keys held by the
-- Manager only (Crm.Leads.Create, Patients.Register). Sales keeps every key it had, so viewing and working its own Leads (update,
-- convert), searching / opening / editing existing patients, booking, arrival and the rest are unchanged. No row is deleted.
INSERT INTO identity.roles (id, name) VALUES (gen_random_uuid(), 'MODERATOR');

INSERT INTO identity.permissions (key) VALUES
    ('Crm.Leads.Create'),
    ('Patients.Register'),
    ('Intake.SalesEmployees.Read'),
    ('Intake.Leads.Create'),
    ('Intake.Patients.Create'),
    ('Intake.DuplicateCheck');

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, k.key FROM identity.roles r CROSS JOIN (VALUES ('Crm.Leads.Create'), ('Patients.Register')) AS k(key)
WHERE r.name = 'MANAGER';

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, k.key FROM identity.roles r
CROSS JOIN (VALUES ('Intake.SalesEmployees.Read'), ('Intake.Leads.Create'), ('Intake.Patients.Create'), ('Intake.DuplicateCheck')) AS k(key)
WHERE r.name = 'MODERATOR';
