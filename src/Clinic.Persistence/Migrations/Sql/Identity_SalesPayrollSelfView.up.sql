-- Owner decision 2026-11-01: Sales / Reception no longer has a «راتبي» self-view (UI and route removed). Its only key is revoked from
-- the role; the key stays in the catalog without a role (as the Doctor's own-payroll key). Manager payroll keys, payroll rows and their
-- history are untouched.
DELETE FROM identity.role_permissions rp
USING identity.roles r
WHERE r.id = rp.role_id AND r.name = 'SALES_RECEPTION' AND rp.permission_key = 'Payroll.Sales.ReadOwn';
