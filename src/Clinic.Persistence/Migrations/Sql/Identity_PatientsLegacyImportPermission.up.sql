-- Owner decision 2026-11-29: the Manager imports the patients of the clinic's old daily sheet (Walk-In, no Sales employee, no
-- appointment, no charge; the age may be missing because the old sheet never recorded one). MANAGER only — Sales / Reception, DOCTOR and
-- MODERATOR never get this key (it writes contact data: never DOCTOR, SECURITY_DESIGN.md §4).
INSERT INTO identity.permissions (key) VALUES ('Patients.LegacyImport');

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Patients.LegacyImport' FROM identity.roles r WHERE r.name = 'MANAGER';
