# Doctor module — Owner decisions of 2026-10-31 and their implementation

**Audience:** developers and reviewers. This is implementation-phase documentation. It records Owner decisions that revise
parts of the frozen V1.1 Doctor experience. The frozen documents under `/docs` are not edited. Where this file and a frozen
document differ on the points below, this file holds the newer Owner decision.

## Owner decisions

| # | Decision | Replaces / extends |
|---|---|---|
| D1 | The Doctor's navigation is exactly الرئيسية / المرضى / قائمة الانتظار / جدولي (plus تغيير كلمة المرور). The Doctor has no finance and no payroll pages, and the keys `Finance.OwnWork.Read` and `Payroll.Doctor.ReadOwn` are revoked from the DOCTOR role (API answers 403). The Manager keeps all finance and payroll views. | FRS actor table: "own work finance and own payroll" |
| D2 | The Doctor's start page has exactly three figures: في الانتظار الآن, المؤكد اليوم, مكتملة اليوم. Below them: the waiting patients, the next few appointments and today's table. Nothing duplicates the sidebar. | Demo-upgrade start page |
| D3 | A Reception arrival reaches the right Doctor in real time. A Doctor who is not inside an active Visit gets a prominent banner. A Doctor inside an active Visit (an editable own Visit open on screen) gets a small notice, and that Visit is never replaced or interrupted. The record is never opened automatically. | FRS: "No notifications" for the Doctor. This is an ephemeral screen notice only; the Doctor still has no inbox. |
| D4 | Prosthetic installment months: Fixed and Removable Prosthetics only, optional, entered by the performing Doctor before the case's first charge. No deposit. Plan = the case's billed amount split equally over the months (the last month absorbs the rounding; first due one calendar month after the first charge, the ortho rule). Payments stay ordinary ledger payments; each month's paid / remaining / status is derived from the money collected on the case. Reception sees the plan, never the Lab Cost. The Manager sees every plan. | New |
| D5 | The Doctor's working schedule is a standing weekly schedule set by the Manager when creating the Doctor and changed only by the Manager. A date without a published week uses it. A published week (the existing FR-SCH-001 flow) still overrides its seven days. The Doctor's «جدولي» is read-only. | FR-SCH-001 / -002 (weekly publication) |
| D6 | Next-visit types are suggestions only. They prefill the reason, use only the existing appointment kinds, and never imply an interval. The Doctor chooses whether to book and the date, time and duration. | — |

Unchanged: Visit ≠ Case, the catalog and its fields, fixed-EGP discounts, the Fixed Lab rules (Doctor enters the initial amount once, the Manager revises it, an unknown amount is never zero), charge establishment at finalization, ledger semantics, privacy boundaries.

## How it is built

**Reception → Doctor handoff (D3)**
- `GET /api/doctor/today` returns the Doctor's day: today's derived queue (FR-SCH-011) and today's own appointments, in Doctor DTOs only.
- `GET /api/doctor/today/stream` pushes the same snapshot as Server-Sent Events, on connect and on every change.
  - Changes are detected by a cheap per-Doctor fingerprint every 2 s. The arrival endpoints also send an in-process signal after commit, so an arrival appears at once. This works across API instances.
  - The stream is background traffic. It never renews the 20-minute sliding session (`DoesNotExtendSessionMetadata` and `OnCheckSlidingExpiration`).
  - It ends at the session's expiry or after `Scheduling:LiveStreamSeconds` (default 300). Every reconnect is authenticated and authorized again.
- The SPA reads the stream with `fetch`, not `EventSource`, so a 401 ends the session and a 403 stops it. Other interruptions reconnect with back-off (`src/web/src/live/DoctorLive.tsx`).

**Standing working schedule (D5)**
- Tables:
  - `scheduling.doctor_working_schedules`: one row per Doctor, versioned.
  - `scheduling.doctor_working_hours`: weekday ranges. Ranges are withdrawn, never deleted, and live ranges of one weekday cannot overlap (exclusion constraint).
- Routes: `GET/PUT /api/manager/doctors/{id}/working-hours`, key `Scheduling.Availability.Publish`, Manager only. The Doctor has no write route.
- Effective hours per day: a published week's ranges, otherwise the standing week. `AvailabilityService.EffectiveRangesAsync` feeds both the Sales booking slots and the Doctor's schedule.

**Prosthetic installment months (D4)**
- Storage: `finance.installment_plan_revisions`, insert-only revisions. A database trigger refuses a non-prosthetic case or a case that already has a charge.
- Doctor routes: `GET/PUT /api/doctor/installment-plans/{caseId}`, key `Finance.InstallmentPlan.Set`, DOCTOR only.
  - The Doctor must have priced work on the case.
  - Refusals: `installment_plan.not_eligible` (422) and `installment_plan.locked` (409).
- Reception: `PatientBalanceDto.installmentPlans`, which has no lab, percentage, share or entitlement member.
- Manager: `GET /api/manager/installment-plans`, key `Finance.Management.Read`.
- One rule set: `Clinic.SharedKernel.Money.EqualInstallments` (split and the five derived statuses), shared with Orthodontics.

**Migrations**
- `Scheduling_DoctorWorkingHours`
- `Finance_InstallmentPlans`
- `Xref_DoctorModuleForeignKeys`
- `Identity_DoctorModulePermissions`: revokes two DOCTOR mappings and adds `Finance.InstallmentPlan.Set`. It is marked `ApprovedDestructiveMigration` with its reason.

**Doctor UI**
- Patient workspace: header, today's context, medical alerts from the Reception intake (read-only), and tabs.
- Treatment workspace:
  1. Work items: FDI tooth or area chart, the Owner's procedure groups, catalog fields as one-tap choices, price and discount. Procedure panels on each work item: canals and steps, implant details, internal Lab Cost, installment months, case journey.
  2. Clinical notes.
  3. «روشتة العلاج مطلوبة؟».
  4. Next appointment, referral or none.
  5. Review: the patient total and the internal Lab Cost are shown apart. Then finalize.

## Tests

- `tests/Clinic.IntegrationTests/Clinical/DoctorModuleTests.cs`: arrival handoff and the live stream, Doctor isolation, active Visit untouched, read-only intake and privacy, multiple work items with prescription, referral and next appointment, finalization and ledger integrity, every procedure path, Lab Cost visibility, installment months, the Manager-only schedule.
- `tests/Clinic.ArchitectureTests/DoctorModuleContractTests.cs`: source contracts for nav, the three figures, removed routes, the read-only schedule and Doctor-safe DTOs.
- `src/web/tests/doctor.test.ts`: nav, KPIs, upcoming list, arrival detection, SSE parsing, every procedure form, tooth chart, suggestions with no interval, alerts, money.
- The demo seed adds standing schedules for all Doctors and one exception week, two prosthetic plans, Doctor-booked next appointments, and «Other» / Pediatric «Other» treatments. `DemoSeedTests` checks them.

## Owner decision 2026-11-01 — Post & Core removed

The optional Post & Core step listed in the frozen baseline (FRS root-canal rules) is no longer part of the Doctor workflow: the card's
«إضافة وإتمام الوتد والقلب» action is gone and `POST …/steps/PostAndCore/complete` returns 404 (the step is never created or completed).
Nothing is deleted: the `PostAndCore` step code and its CHECK value remain, and steps recorded earlier are still read back and shown as
history (read-only). Root canal steps are Access Cavity, Mechanical Preparation and Obturation.

## Cross-role reconciliation (2026-11-01) — Doctor ↔ Sales / Reception ↔ Manager

What the Doctor records reaches Sales / Reception only as its operational consequence and the Manager as oversight. Verified end to
end by `tests/Clinic.IntegrationTests/CrossRole/CrossRoleScenarioTests.cs` (scenarios A–G) and the existing Doctor, finance and
referral suites.

- **One procedure name for every role.** `ProcedureDisplayNames.For(code, catalogName)` (Clinical contracts) is applied in every
  projection — Doctor views, the procedure list, recent patients, the Sales clinical summary and open pricing lines, and Finance
  (charges, balance, installment plans, Manager finance). The «أطفال» procedures read Pulpotomy, Pulpectomy, Space Maintainer,
  Stainless Steel Crown, Extraction, Zircon Crown, Other; the catalog rows and stored codes are unchanged. The interface has no second
  mapping.
- **Nothing before «إضافة العلاج إلى الزيارة».** The treatment form is local state; the server sees the work item only when it is
  added. Its price is an open pricing line (Sales may see / discount it, FR-FIN-022); the patient is charged only at finalization.
- **Teeth** are stored as FDI codes and shown by the interface for the Doctor and the Manager's clinical section — since the Owner
  decision of 2026-11-13 as quadrant labels (1–8 / A–E with the quadrant named; see `OPERATIONS_WORKSPACE.md`), no longer 1–32 / A–T; no Sales DTO has a tooth, detail, step, measurement, note, medication or lab member (reflection tests in
  `Task3BoundaryTests` / `Task4BoundaryTests`).
- **Clinic-added medicines** are audited (`entity.created` on `prescriptions.local_medications`, Manager audit API) and listed in the
  catalog for every prescriber, including the Manager; Sales / Reception has no catalog access.

| Feature | Doctor | Sales / Reception | Manager |
|---|---|---|---|
| Treatment details (fields, steps, implant) | Clinical edit (own open Visit) / read | Never — procedure name, status and money only | Clinical read; may edit any open Visit (current policy: `IsManager`) |
| Tooth / area | Clinical (1–32, A–T) | Never | Clinical read |
| Root canal measurements (قناة 1–5, working length) | Yes | Never | Clinical read |
| Clinical notes | Own Visit edit, all read | Never | Clinical read |
| روشتة العلاج | Prescriber (create / edit own open Visit; correct own finalized) | None (no prescription route; operational timeline excludes it) | Read; may write on any open Visit (current policy) |
| Clinic-added medicine | Add + use | 403 (read and write) | Read catalog; audit trail; add by key |
| Price / discount | Enter on own added work | Open lines before finalization; charges / balance after | Full finance |
| Lab Cost | Initial amount once per case | Never | Read and revise |
| Installment months (prosthetics) | Set before the first charge | Plan, installments, paid / remaining in the balance | All plans |
| Arrival | Sees own queue live | Records / voids | Appointment oversight |
| Appointment status (In Treatment → Completed) | Drives it by starting / finalizing | Sees it | Sees it |
| Next appointment | Chooses date, time, duration | Sees and manages it | Sees it |
| Referral | Creates (with private notes) | Type, reason, follow-up instructions (no notes) | Oversight |
| Working schedule | Read only | Booking availability | Manages standing week and exceptions |
| Structured medical intake | Read only | Records | Read |
