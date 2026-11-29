-- Owner decision 2026-10-31 (Doctor module):
--   * the Doctor no longer has own-work finance or own payroll (UI removed and the keys revoked; the Manager's pages and keys are
--     unchanged and the keys stay in the catalog without a role);
--   * the Doctor enters a prosthetic case's installment months (Doctor only; never contact-bearing).
DELETE FROM identity.role_permissions rp
USING identity.roles r
WHERE r.id = rp.role_id AND r.name = 'DOCTOR' AND rp.permission_key IN ('Finance.OwnWork.Read', 'Payroll.Doctor.ReadOwn');

INSERT INTO identity.permissions (key) VALUES ('Finance.InstallmentPlan.Set');

INSERT INTO identity.role_permissions (role_id, permission_key)
SELECT r.id, 'Finance.InstallmentPlan.Set' FROM identity.roles r WHERE r.name = 'DOCTOR';
