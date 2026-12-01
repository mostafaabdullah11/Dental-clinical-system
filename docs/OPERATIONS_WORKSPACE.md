# Operations workspace — Owner decisions of 2026-11-13 and their implementation

**Audience:** developers and reviewers. Implementation-phase documentation: it records the Owner's master prompt of 2026-11-13 ("complete
integrated operations & Doctor workspace") and the four points the Owner settled when asked. The frozen documents under `/docs` are not
edited; where this file and a frozen document (or `DOCTOR_MODULE.md`) differ on the points below, this file holds the newer decision.

## Owner decisions

| # | Decision | Replaces / extends |
|---|---|---|
| O1 | Four roles: Manager, Doctor, Sales / Reception, Moderator (the Moderator role already existed). | — |
| O2 | A Lead may be registered with its **phone only**; the name is optional and is never replaced by a made-up name. The phone and the responsible Sales employee are required. | Moderator intake of 2026-11-03 (name was required) |
| O3 | The responsible Sales employee adds or corrects the Lead's name in place. | — |
| O4 | Five contact outcomes — مهتم, مهتم وحجز, لم يرد, تم إرسال واتساب, غير مهتم — recorded per contact, kept apart from the eight Lead statuses. «مهتم وحجز» needs a real active appointment. | FR-CRM contact handling |
| O5 | The follow-up date belongs to the Lead («هكلمه تاني يوم»); «متابعات اليوم» is a filter of the Lead list. The standalone «متابعاتي» stays removed. | — |
| O6 | Targeted operational notifications, delivered at once, stored, with read state. | FR-NOTIF-001 (seven types) |
| O7 | «إدارة اليوم»: Sales / Reception's day on one page; the Daily Sheet with the clinic's Excel columns and day totals. | Sales dashboard of 8 items (kept as الرئيسية) |
| O8 | **Daily Sheet `Cost` = the patient price** of the Visit's treatments after discount (answered by the Owner). Reception never sees Lab / Material cost. | — |
| O9 | **Day totals** (answered by the Owner): grosscash = cash collected that day; instapay / V.C = InstaPay + Visa collected that day (both net of the day's refunds / reversals); total income = grosscash + instapay / V.C; netcash = grosscash − مجموع المصروفات. | — |
| O10 | **Commission needs genuine presence**: a Lead-sourced patient earns Sales commission only after they came to the clinic — a recorded (non-voided) Arrival **or a finalized Visit** (answered by the Owner). Booking, confirming or a No Show never count. Money collected before the first presence becomes commissionable in the payroll month of that presence, at the rate in force when it was collected (answered by the Owner). Amounts, rates and items are otherwise unchanged. | FR-PAYROLL-001..007 eligibility |
| O11 | Doctor dental chart: quadrant numbering — permanent 1–8, primary A–E, counted from the midline; each jaw reads 8…1 \| 1…8 (E…A \| A…E). Saved teeth are always shown with their quadrant. | Universal 1–32 / A–T of 2026-11-01 |
| O12 | Fixed and Removable Prosthetics on teeth only (at least one, several allowed); removable materials read «مرن» / «أكريليك»; the cost reads «تكلفة الماتريال» (Implant: «تكلفة الماتيريال»). | Area selector on prosthetics |
| O13 | Implant: «طعم عظمي» reads «زرعة عظم»; the procedure date uses the calendar picker. | — |
| O14 | Cleaning and cosmetic treatments: no tooth or area step; stored as the whole mouth. | Optional teeth / area |
| O15 | Orthodontics: any combination of upper arch / lower arch / appliance in **one** case. | One option per case |
| O16 | The Lab / Material cost is entered explicitly wherever the procedure has one; blank is never zero; 0 is a real answer. | The cost was already required before finalization; now also required in the add form and by the API request |
| O17 | (2026-11-14) The Daily Sheet card carries **only** the patient search (name, patient code, phone) and the day controls (previous / next day, calendar, «اليوم»). No add-patient, Excel export, print or filter control on the sheet; the status filter chips are removed. Patient registration itself is unchanged elsewhere. Layout follows the approved mockup: day totals as a compact table beside an «اليوم / التاريخ» box; the existing columns and status labels are kept. | The filter chips of 2026-11-13 |
| O18 | (2026-11-14) **«الملف مفتوح عند الطبيب»**: while a Doctor has a patient's file or Visit open, that patient's sheet row turns soft red for every Sales / Manager reader, without a refresh, and returns to normal when the Doctor leaves. Presence only — never an appointment status, Arrival, treatment or money change. | — |
| O19 | (2026-11-14) **«الديلي شيت» on the Sales / Reception home**, full width directly under the seven figures and before the dashboard lists — the same component and API as «إدارة اليوم» (no second implementation). Its search also lists the **registered patients** (name / code / phone) with their appointments of today and an explicit **«تسجيل حضور»** through the existing arrival endpoint (today only, open appointments only, one live arrival; the Doctor's waiting queue follows). No appointment today: «حجز موعد» opens booking for that patient. Headers read «الرقم» and «التكلفة». Sign-out first closes the Doctor's open files. | O17 (sheet only on «إدارة اليوم» / «شيت اليوم») |
| O20 | (2026-11-14) **«مواعيد الأطباء اليوم»** replaces the home's «1. مواعيد اليوم» list: one table per active Doctor (busy first), every appointment of the day chosen in the Daily Sheet by time — time and duration, patient (link), phone, reason, Sales employee, status (the seven statuses, coloured) with arrival as a separate chip, and the existing actions (arrival, undo arrival, confirm, reschedule, cancel, no-show) shared with «المواعيد». The appointment list gains `salesName` (Sales / Manager only) with the Daily Sheet's rule. | O19 |
| O21 | (2026-11-15) **«عملائي المحتملون»**: the table rows carry no call / WhatsApp icons and the table has no actions column (five columns: العميل, الهاتف, آخر تواصل, المتابعة القادمة, الحجز). The phone stays in its column; the Lead's panel keeps its call / WhatsApp links, the outcome, the follow-up date and the history. UI only. | Row icons of 2026-11-13 |
| O22 | (2026-11-15) **«إضافة تقييم» on the Sales home** («7. مرضى بدون تقييم مسجل»): one compact button per row opens the same dialog as «التقييمات» — the row's patient (fixed), the Doctor (required; the latest finalized Visit's Doctor preselected, changeable) and the patient's words (required); saved through `POST /api/sales/feedback-entries`. After saving: Arabic confirmation, the patient leaves the list and the figure, the entry heads «التقييمات المسجلة». No rating, link, sending or status. A second click while saving sends nothing. | — |
| O23 | (2026-11-15) **«تحويلات الأطباء»**: Sales / Reception see no «الحالة» column and no per-row status dropdown (six columns). The Manager keeps the column and the dropdown (the only place a referral status changes, so «تحويلات جديدة» can still be cleared); the top status filter, the statuses, the status API, its permissions and the data are unchanged. UI only. | — |
| O24 | (2026-11-15) **«تسجيل دفعة» from the Daily Sheet** (Sales home, «إدارة اليوم», the Manager's «شيت اليوم»): on every row whose patient still owes money. A dialog with the patient fixed, the patient's open balances (the row's Visit first and prefilled, then older charges oldest first; an Orthodontic case as its unpaid deposit and its open installments, each chosen by hand — FR-ORT-006, never automatic; a prosthetic plan offers its next month), the amount per line (never above what is owed), the method (نقدي / إنستاباي / فيزا) and the total. Saving = the existing `POST /api/sales/payments` (one allocation per charge, one Idempotency-Key per dialog: a retry or double click never pays twice; nothing becomes Patient Credit), then for Orthodontics the existing `POST …/orthodontic-cases/{id}/installment-payments` on the patient's EXISTING case (a retry after a recorded payment only re-applies). The sheet re-reads at once; other open sheets within 30 s. Under «الباقي» each row shows its payment state derived from the ledger figures (التكلفة + الكشف vs الباقي): «غير مدفوع» / «مدفوع جزئياً» / «مدفوع بالكامل» — never typed in, never an appointment status. Corrections stay the Manager's audited reversal / refund / reallocation. | — |
| O25 | (2026-11-15) **No «نوع الموعد» in the Sales / Reception booking form** («المواعيد → حجز موعد»): the field, its label and options are gone; the form sends `kind: "Standard"` (the API's own default). The API contract, its validation, the stored types and historical appointments are unchanged; implant follow-ups are booked by the Doctor from the Visit; a rescheduled appointment keeps its type; the schedule's «النوع» column still reads each appointment's type. Layout: Doctor and date on full rows, then time beside duration (the time list depends on the duration). UI only. | Appointment type chosen by Sales |
| O26 | (2026-11-15) **«تحويلات الأطباء» for Sales / Reception = view and book**: every referral, newest first, live (a new one shows when its «تحويل جديد من طبيب» notification arrives); columns التاريخ, المريض, الجهة, السبب, تعليمات المتابعة, الطبيب, حجز موعد — no status filter, column or dropdown. «حجز موعد» opens the normal booking form for that patient with the referral shown beside it and the visit reason started from it (no Doctor forced, the existing validation and availability guidance unchanged; one booking per click). Opening or booking never creates an appointment by itself and never changes a referral status; the row shows the patient's next live booking (`nextBooking`, read-only) so it is not booked twice by mistake. The Manager keeps the status filter and column; statuses, the status API and history are unchanged. | O23 (Sales status filter) |
| O27 | (2026-11-15) **The Daily Sheet search creates a missing patient**: (A) a patient on the day's sheet → the row; (B) a registered patient not on it → «تسجيل حضور» for today's appointment, or — no appointment today — «إضافة لليوم» (Doctor + reason → a regular 30-minute appointment starting now through the booking API, then the arrival through the arrival API: two explicit Reception actions, one click, retry records only the arrival) or «حجز موعد»; (C) nobody → «لم يتم العثور على المريض» + «تسجيل مريض جديد»: the existing Sales registration (shared fields, checks, duplicate-phone note with «استخدام هذا المريض», one save) in a dialog started with what was typed (name or phone). Saving registers the patient only — no appointment, arrival, Visit or money — and searches the new patient by code at once; the date stays. No permanent toolbar «إضافة مريض». Permissions unchanged (`Patients.Register`, `Scheduling.Appointments.Book` + `Scheduling.Arrival.Record`). | O19 (no patient is created from the sheet) |

| O28 | (2026-11-21) **«+ تسجيل مصروف» on the Daily Sheet** (Sales home, «إدارة اليوم», the Manager's «شيت اليوم»): the one approved extra toolbar button (no Excel / print / filter / permanent add-patient). A dialog with الفئة (the existing canonical categories, from the server), اسم / بيان المصروف, المبلغ (> 0) and ملاحظات; saved through the existing `POST /api/sales/expenses` with one Idempotency-Key per dialog (a double click or a retry records it once). The date is always the clinic's actual today (Africa/Cairo) — a sheet showing another day says so and never back-dates. After saving: Arabic confirmation, the sheet re-reads (مجموع المصروفات and netcash follow; grosscash and instapay / V.C never move because of an expense). «مجموع المصروفات» is clickable: the expenses counted in that day's total (category, description, amount, time), read-only. | O17 (toolbar = search + day) |
| O29 | (2026-11-21) **Medical History in the registration form** (Sales / Reception, the Daily Sheet's «تسجيل مريض جديد», the Manager): an optional, collapsible «التاريخ المرضي» with exactly the existing structured questions (tri-state نعم / لا / —, partial allowed). With answers, the patient and the intake are saved in ONE transaction through `POST …/patients/with-medical-history` (the plain registration still refuses any medical member — FR-PAT-001 unchanged); without answers the plain route is used. One Idempotency-Key per form: a retry returns the patient already registered. Needs the intake key, so the Moderator's form has no such section. The Doctor reads the intake read-only, as before. | FR-PAT-001 UI ("intake is a separate form") |
| O30 | (2026-11-21) **«إعادة جدولة» is a dialog** with the booking form's controls (quick days + calendar, time list marked by the Doctor's working hours and by overlaps with OTHER bookings — the moved appointment is left out —, duration), the patient fixed, the current Doctor, the visit reason and the Sales notes prefilled, no «نوع الموعد». Saved through the existing reschedule route (If-Match; the old appointment stays «أعيدت جدولته», one new linked appointment; a second save is refused). The route gains an optional `salesNotes` (absent = kept as before). | The inline reschedule form |
| O31 | (2026-11-21) **«عملائي المحتملون» by registration month and day**: a month bar (previous / next / month picker / «الشهر الحالي») and the month's days with the number of Leads REGISTERED each day (original `created_at`, clinic time — an edit, a contact or a follow-up never moves a Lead). The list follows the chosen day or the whole month (server-side `from` / `to`); «متابعات اليوم» and a search look across every month so no due or overdue follow-up is hidden. The Manager's «كل العملاء المحتملين» has the same bar. | — |
| O32 | (2026-11-21) **«مصاريف معمل»** replaces «تكلفة الماتريال» for Fixed and Removable Prosthetics (same Fixed Lab amount, required, blank never zero). **«مصاريف المعمل»** and **«مصاريف الزراعة»** sheets: every case of the month with the date, patient, Doctor, type and the current internal cost — read-only for Sales / Reception (a narrow, Owner-approved exception: new key `Reports.LabExpenses.Read`, no share / percentage / entitlement / covered amount / price / payment / note), and for the Manager with «مراجعة» (the existing audited Fixed Lab revision). An internal cost is not a payment and never part of «مجموع المصروفات». | O8 / O12 / O16 wording ("Reception never sees Lab cost") |
| O33 | (2026-11-21) **«مصاريف زراعة»**: an Implant's cost is exactly three required parts — «سعر الزرعة», «الأكسسوريز», «سعر الطربوش» — with «إجمالي مصاريف الزراعة» computed on the screen (exact decimals) and again on the server, which stores the sum as the case's Fixed Lab amount (Lab-First priority unchanged). Explicit 0 allowed; a missing part is refused; a sent `amount` must equal the sum; the database CHECK keeps parts and total consistent. The Manager revises an Implant with its three parts. Earlier Implant revisions keep their total only (no part is invented). | O12 / O16 (one Implant amount) |
| O34 | (2026-11-21) **Manager review**: one page header on every Manager page; المالية lists open on the current month with a date range, Doctor and «المتبقي فقط» (existing API filters), their totals, scrolling inside their card; المصروفات with one filter bar, totals, add / edit in a dialog (audited edit unchanged), categories folded; الرواتب with kind tabs and an Arabic month bar; التقارير with grouped money and zero lines folded; the Manager home with the shared date picker, shortcuts to شيت اليوم / المصروفات / مصاريف المعمل / مصاريف الزراعة, and a live re-read (30 s and on notifications); a denser menu for the long Manager navigation. No new figure, permission or business rule. | — |
| O35 | (2026-11-21) **«مصاريف المعمل» / «مصاريف الزراعة» complete**: both sheets filter on the server — date range (من / إلى), **«الطبيب»** (`كل الأطباء` + every active Doctor and any deactivated one who still has cases, by id, from the database; the Doctor who opened the case owns it), patient name / code, «مسح الفلاتر» — together, page 50 cases at a time (never a silent cut), and every total / count covers exactly the filtered cases. Lab sheet columns: التاريخ، المريض (name + code)، الطبيب، نوع التركيبة (the procedure)، تفاصيل التركيبة (stored type / material)، مصاريف المعمل; top total «إجمالي مصاريف المعمل». Implant sheet: سعر الزرعة، الأكسسوريز، سعر الطربوش، الإجمالي; an Implant recorded before the breakdown shows «مصاريف سابقة — إجمالي فقط» (its total, never re-split) and is totalled apart; «إجمالي مصاريف الزراعة» = the three part totals + those. Same page for Sales (read-only) and the Manager («مراجعة»); live re-read. | O32 / O33 (month bar, client-side search) |
| O36 | (2026-11-21) **Manager «المالية» by Doctor or Sales**: «عرض الحسابات حسب» [كل الحسابات · حسب الدكتور · حسب السيلز] (default كل الحسابات) with «اختر الطبيب» / «اختر موظف المبيعات» (database lists, inactive included) and one shared date range. Filters are server-side: Doctor = the performing Doctor of the charge (payments: those allocated to that Doctor's work, plus «منها لأعمال الطبيب»); Sales = patients whose persisted attribution is a Lead of that Original Sales Employee (Walk-In / Direct never belong to anyone). A summary card per person (Doctor: billed / collected / outstanding / entitlement / recognized / pending / current percentage / payrolls paid or not; Sales: Lead-sourced collected, commission accrued, awaiting arrival, Lead eligibility counts, commission paid or not) from the existing ledger and reports — no new rate or rule. Credit is not filtered by Doctor and pending entitlements not by Sales: the page says so. Every list and summary re-reads live (30 s and on notifications), so a payment, a finalized Visit or a correction shows without a reload. | — |
| O37 | (2026-11-21) **Sales / Manager UI unification**: every page both roles use is ONE component — شيت اليوم (the Sales home's «الديلي شيت» + one table per Doctor), المرضى (search, آخر المرضى, عرض المزيد, تسجيل مريض جديد with Medical History), العملاء المحتملون (the same figures, month / day bar, search, outcome chips and table; the Manager reads `/api/manager/leads` with the same server filters plus «الموظف المسؤول», the responsible / original employee column, «إضافة عميل محتمل» and (re)assignment in the panel), تحويلات الأطباء (the same seven columns for both — **no status column, filter or dropdown for the Manager either**; the status API is unchanged), the expense form's four fields (الفئة، المبلغ، اسم / بيان المصروف، ملاحظات — the Manager adds التاريخ، وسيلة الدفع، المورد), الأرصدة المتبقية (now in the Manager's menu), التقييمات and the two sheets. Manager-only pages and routes are unchanged and still refused to Sales by the server. | O24 (Manager's referral status column), the separate Manager Leads / patients / Daily Sheet pages |
| O38 | (2026-11-21) **Demo data**: `today` has a second phase — 3-part Implants by د. هشام and د. ياسمين on the pack day (besides د. أحمد's), so each sheet has several Doctors to filter; `today --date yyyy-MM-dd` completes the pack of an earlier date (anchored at 18:00 Cairo, never today / the future). Idempotent through the sentinel note «(مكتملة مع شيتات المعمل والزراعة)». | — |
| O39 | (2026-11-23, Owner answer) **«تحويلات جديدة» on the Sales home** (no screen changes a referral's status since O37): a referral still marked New whose patient has had no appointment booked since it was written — any Doctor, an appointment created at or after the referral (the patient's earlier booking, e.g. the Visit in which it was written, never counts), a Cancelled appointment is not a booking. Derived on every read: no status is written and booking still changes no referral status; a referral moved off New earlier stays off. | The status-New-only card |
| O40 | (2026-11-27) **«مصاريف زراعة» = «Crown», «Abutment», «Screw»** (English names inside the Arabic RTL screen, section title «مصاريف زراعة» and «إجمالي مصاريف الزراعة» kept): the Doctor enters all three (blank is never zero, explicit 0 allowed, ≥ 0, two decimals), the total is shown while typing and recomputed by the server as the case's Fixed Lab amount; the Manager's revision asks the same three. Stored in NEW columns: the Owner did not confirm that the earlier parts («سعر الزرعة» / «الأكسسوريز» / «سعر الطربوش», 2026-11-21 → 27) are the same components, so those values stay as they are and are shown under their own labels («تفصيل سابق بمسميات أخرى»), never relabelled, re-split or copied; total-only implants stay «مصاريف سابقة — إجمالي فقط». «مصاريف الزراعة» columns: التاريخ، المريض، الطبيب، Crown، Abutment، Screw، الإجمالي; figures إجمالي Crown / Abutment / Screw, the earlier cases without this breakdown (count + sum) and «إجمالي مصاريف الزراعة» = all of them. The lab sheet's detail column is «التفاصيل». No payment, operating expense or ledger row comes from any cost. | O33 labels (سعر الزرعة / الأكسسوريز / سعر الطربوش) |
| O41 | (2026-11-27) **Sales / Reception creates Leads** («+ إضافة عميل محتمل» beside the title of «عملائي المحتملون»; the Manager uses the same button and dialog): phone required, name optional (a phone-only Lead is valid), optional source / requested service / follow-up date / notes. The Lead is the creating employee's own — Original and Responsible Sales (the existing attribution); a Sales caller naming an owner gets 400; the Manager still names the owner. No patient, appointment or commission comes from creating a Lead; nobody is notified about their own Lead. The phone gets the Moderator's yes / no duplicate hint (informational, never blocks). After saving: the dialog closes, an Arabic confirmation shows, the list jumps to today's registration day and opens the Lead for the first contact. The Moderator intake is unchanged. | O-2026-11-03 (Lead creation Manager-only) |
| O42 | (2026-11-27) **Leads month / day really filter the list**: the chosen day or «كل الشهر» limits the list on the server by the ORIGINAL registration time (`crm.leads.created_at`, Africa/Cairo) — never the contact, follow-up, booking or edit time — **together with the search and the outcome chips** (only «متابعات اليوم» still looks across every month); the page states exactly what it shows («N عملاء محتملون — سُجّلوا في يوم …» / «… في شهر …», plus the search), pages reset on every change, an empty day says «لا يوجد عملاء محتملون في هذا اليوم» with «عرض كل الشهر». A late answer for an earlier day can no longer replace the newer one (newest request wins) and the previous day's rows are never shown while the next day loads; the day strip shows «تعذّر تحميل أعداد الأيام» instead of zeros when its counts fail, and the list refuses to present rows outside the chosen range (only an API process older than the web app does that). The top figures keep their own scope and say so («لا تتغير باليوم أو الشهر المختار»); the chips carry no misleading counts. Root cause of the reported bug: the running API was started (2026-11-21 17:34) before the calendar route and the `from` / `to` filter existed — it answered 404 for the counts and ignored the dates. | O34 (search across every month) |
| O43 | (2026-11-27) **Demo data**: `sheets-leads` adds, through the real API at past moments, 12 Leads over two months (several on one day, Moderator and Sales-created, phone-only and named, follow-ups and later contacts on other days), Fixed + Removable of د. كريم, Fixed of د. سارة, Removable of د. ياسمين, and Crown / Abutment / Screw implants of د. كريم, د. هشام and د. ياسمين. Idempotent (sentinel Lead 01077500001). | — |
| O44 | (2026-11-29) **Legacy patient import without age**: the patients of the clinic's old daily-sheet workbook may be registered without a date of birth or an age — the old sheet never recorded one and nothing is invented. Only the Manager's legacy import (`POST /api/manager/patients/legacy-import`, key `Patients.LegacyImport`, MANAGER only, mandatory `Idempotency-Key`) creates such a patient: Walk-In, no Original or Responsible Sales employee (no commission), no appointment, no charge, marked `legacy_import`. Every screen shows «العمر غير مسجل» (age kind `NotRecorded`); Reception records the age through the normal identity edit at the next visit. Every other registration (Sales, Manager, Moderator, Lead conversion) still requires a date of birth or an age, in the API and in the database (`ck_patients_dob_or_age` now = date of birth OR age OR legacy import). The import tool and its rules: `docs/PATIENT_IMPORT.md`. | DESIGN_BASELINE Patients "DOB or Age" (for legacy-imported patients only) |
| O45 | (2026-12-01) **Old daily-sheet history migrated, not archived**: eligible rows of the old workbook are stored read-only with their source sheet + row (`finance.legacy_history_entries`, shown to Sales / Reception and the Manager, never to a Doctor); opening balances where two independent methods agree become one collectable `LegacyBalance` charge per patient (no Visit, no Doctor: no Doctor share, Lab or Sales commission; not «billed» revenue; collections are clinic revenue). Uncertain rows and balances stay in the review workbook. Manager-only import (`Finance.LegacyHistory.Import`), idempotent, insert-only, audited. Applying it to production needs the Owner's explicit approval of the reconciled preview. See `DAILY_SHEET_HISTORY.md`. | |

Unchanged and still enforced: exactly seven appointment statuses (arrival is an event), Visit ≠ Case, charges at finalization, the
ledger, discounts, Fixed Lab rules, installment plans, privacy boundaries, no «راتبي» for Sales, no Post & Core, feedback recorded
manually.

## Roles and permissions

| Key | Manager | Doctor | Sales / Reception | Moderator |
|---|---|---|---|---|
| `Reports.DailySheet.Read` (new, contact-bearing) | ✔ | — | ✔ | — |
| `Crm.Leads.Manage` (now also name edit and contacts) | ✔ | — | ✔ | — |
| `Crm.Leads.ViewOwn` (now also the summary) | — | — | ✔ | — |
| `Notifications.Read.Own` (now also `live` and `stream`) | ✔ | — | ✔ | — |
| `Reports.Financial` (now also the commission-eligibility audit) | ✔ | — | — | — |
| `Crm.Leads.Create` (O41: now also Sales / Reception, own Leads only; the Lead form's phone check) | ✔ | — | ✔ | — (keeps `Intake.Leads.Create`) |

The full matrix (237 routes, each checked over HTTP for every role) is `docs/security/ENDPOINT_ROLE_MATRIX.md`.

## API

| Route | Notes |
|---|---|
| `POST /api/moderator/leads` | `name` optional, `phone` and `salesEmployeeId` required. Notifies the assigned employee in the same transaction. |
| `POST /api/moderator/patients` | Unchanged input; now notifies the assigned employee (`PatientAssigned`) in the same transaction. |
| `GET /api/sales/leads/my` | New filters: `q` (name / phone), `followUp` = `due` \| `today` \| `overdue` \| `upcoming` \| `none`, `outcome` = one of the five \| `none`. |
| `GET /api/sales/leads/my/summary` | Own Leads: total, open, due today, overdue, not contacted. |
| `PUT /api/sales/leads/{id}/name` | If-Match. Only the name changes. Audit says added / corrected, never the name. |
| `GET /api/sales/leads/{id}/contacts` | The contact history, newest first. |
| `POST /api/sales/leads/{id}/contacts` | `{ outcome, notes?, nextFollowUpDate? }`. 422 `lead.booking_required` for «مهتم وحجز» without an active appointment of the converted patient. A date before today, or a date with «غير مهتم», is 400. |
| `LeadDto` | `name` nullable; new `lastContactOutcome`, `lastContactAt`, `booking` (the converted patient's next active appointment). |
| `GET /api/me/notifications/live` · `/stream` | Unread count and newest id / type (ids only). The stream (SSE) re-reads every 2 s, never renews the session, ends after `Notifications:LiveStreamSeconds` (default 300) or at session expiry. |
| `GET /api/sales/daily-sheet?date=` · `/api/manager/daily-sheet?date=` | `DailySheetDto` (rows, summary, counts). |
| `GET /api/manager/reports/commission-eligibility` | `CommissionEligibilityDto`. |
| `POST /api/doctor/visits/{id}/orthodontic-cases` | New `areas: string[]`; the single `area` is still accepted. `OrthoCaseDto` / `OrthoCaseView` add `areas`. |
| `POST /api/doctor/fixed-lab/{caseId}`, `PUT /api/manager/fixed-lab/{caseId}` | `amount` is required (400 `required` when absent or null). |
| `POST /api/doctor/visits/{id}/treatments` | Catalog rules now refuse an area on prosthetics, any tooth / area on cleaning, and store cleaning as «الفم كامل». |
| `PUT /api/doctor/workspace-presence/{patientId}` | O18. `{ visitId? }`. Doctor only (a Manager is 404; Sales 403). Unknown patient 404; a Visit of another patient 400 `visitId: invalid`. Upserts the Doctor + patient row (`last_seen_at = now`, reopened rows get a new `opened_at`). Does not extend the session. |
| `POST /api/doctor/workspace-presence/{patientId}/close` | O18. Marks the row closed (idempotent). Sent when the Doctor leaves the page (1.5 s grace so file → Visit of the same patient does not flicker) and with `keepalive` on tab close. |
| `GET /api/sales/appointments` · `/api/manager/appointments` | O20. New `salesName`: the Lead's Original Sales Employee, otherwise the responsible one (as the Daily Sheet's «السيلز»); never in the Doctor's appointment views. |
| `GET /api/sales/dashboard` | O22. Each `patientsWithoutFeedback` row gains `doctorId` (the latest finalized Visit's Doctor, already named by `doctorName`) to preselect the dialog's Doctor. |
| `GET /api/sales/referrals` | O26. Each referral gains `nextBooking` (`appointmentId`, `startAt`, `durationMinutes`, `status`, `doctorName`): the patient's next live appointment, from the same reader as a Lead's booking state; null when none. |
| `POST /api/sales/expenses` | O28. Optional `Idempotency-Key` (GUID): the same key from the same user returns the first record (200); another user's key is 409 `expense.idempotency_conflict`. Date = clinic today. |
| `GET /api/{sales,manager}/daily-sheet` | O28. `DailySheetDto.expenses`: `[{ id, category, description, amount, recordedAt }]` — the rows of «مجموع المصروفات» (they add up to `summary.expenses`). |
| `POST /api/sales/patients/with-medical-history` · `/api/manager/patients/with-medical-history` | O29. `{ patient: RegisterPatientRequest, medicalHistory: MedicalHistoryIntakeRequest }`; keys `Patients.Register` + `Patients.Identity.Write` + `Patients.Contact.Write` + `Patients.MedicalHistory.EditIntake` (Moderator 403). One transaction. Optional `Idempotency-Key` (also on the plain registration routes): a repeat returns 200 with the same patient. |
| `POST /api/sales/appointments/{id}/reschedule` | O30. Optional `salesNotes` (null / absent = keep; "" = clear). |
| `GET /api/sales/leads/my?from=&to=` · `/api/manager/leads?from=&to=` | O31. Clinic-local registration dates, inclusive (from > to is 400). |
| `GET /api/sales/leads/my/calendar?month=yyyy-MM` · `/api/manager/leads/calendar?month=` | O31. `{ month, total, days: [{ date, count }] }` (own Leads / all Leads). |
| `GET /api/{sales,manager}/lab-expenses?from=&to=&doctorId=&q=&page=&pageSize=` | O32 / O35. `Reports.LabExpenses.Read`. Default the current month; ≤ 400 days; `q` ≤ 100 chars (patient name / code, LIKE-escaped); `pageSize` 1–200 (default 50). Rows: `treatmentCaseId, date, patient, doctorId, doctorName, procedureCode, procedureName, material, prosthesisType, labExpense (null = not entered), revised`; `page, pageSize, totalCount, total, withoutExpense` over all filtered cases; `doctors: [{ id, fullName, isActive }]`. |
| `GET /api/{sales,manager}/implant-expenses?…` (same filters) | O35 / O40. Rows: `doctorId`, `crown, abutment, screw` (null unless `costKind` = `Parts`), `total`, `costKind` (`Parts` · `EarlierParts` · `TotalOnly` · `NotEntered`), `earlierImplantFixture, earlierAccessories, earlierTarboosh` (the earlier breakdown under its own names), `revised`; `crownTotal, abutmentTotal, screwTotal, withoutBreakdownTotal, withoutBreakdownCount, total` over all filtered cases. |
| `POST /api/sales/leads` (Sales / Reception and Manager) · `POST /api/sales/leads/phone-check` | O41. `Crm.Leads.Create` (now also SALES_RECEPTION). Sales: `phone` required, `salesEmployeeId` refused (400 `not_allowed`), the Lead is the caller's own. Manager: `salesEmployeeId` required as before. The phone check answers `{ patientExists, leadExists }` only. |
| `GET /api/manager/finance/{charges,payments}?doctorId=&salesEmployeeId=` · `/finance/credit?salesEmployeeId=` · `/finance/pending-entitlements?doctorId=` · `/installment-plans?doctorId=&salesEmployeeId=` | O36. Combine with the existing filters; payments carry `doctorAllocated` when filtered by a Doctor (null otherwise). Instants with any offset are read as the same moment. |
| `GET /api/manager/reports/commission-eligibility?salesEmployeeId=` | O36. The audit of one employee (rows carry `salesEmployeeId`; `byState` counts those rows). |
| `GET /api/manager/leads?q=&outcome=&followUp=&salesEmployeeId=` · `/api/manager/leads/summary` · `/leads/calendar?salesEmployeeId=&unassigned=` | O37. The Sales list's filters and figures (one definition, `LeadListFilters`) over every Lead, one responsible employee or the unassigned ones. `Crm.Leads.ViewAll` (Manager only). |
| `POST /api/doctor/fixed-lab/{caseId}` · `PUT /api/manager/fixed-lab/{caseId}` | **O40 supersedes the part names below: `crownAmount`, `abutmentAmount`, `screwAmount`** (the earlier names are unknown members → 400); reads return `implantParts { crown, abutment, screw }` and, for an earlier revision, `legacyImplantParts { implantFixture, accessories, tarboosh }`. O33. Implant: `implantFixtureAmount`, `accessoriesAmount`, `abutmentAmount` required (≥ 0, 2 decimals), `amount` optional and must equal the sum; prosthetics: `amount` as before, parts refused (400 `not_allowed`). `FixedLabDto.implantParts`, `FixedLabRevisionDto.implantParts`, `ManagerFixedLabDto.isImplant`. |
| `GET /api/sales/doctor-presence` | O18. `Reports.DailySheet.Read` (Sales, Manager). `[{ patientId, visitId, openSince }]` of rows not closed and refreshed within 90 s — ids only, no Doctor, no clinical value. Does not extend the session. The sheet polls it every 4 s while visible; the Doctor's page refreshes every 20 s. |

## Schema and migrations

| Migration | What |
|---|---|
| `Orthodontics_MultiArea` | `ortho_cases.areas text[]`; existing rows get `areas = [area]`; CHECKs: 1+ known values, `area = areas[1]`, appliance type ⇔ Appliance selected. |
| `Clinical_TreatmentScopeRules` | Data only: catalog rules of Fixed / Removable Prosthetics (`teeth: required`, `area: none`), cleaning / bleaching (`teeth: none`, `area: fullMouth`), Orthodontics (`areas`, kind `multi`). Stored cases untouched. |
| `Notifications_OperationalEvents` | Widens `ck_notifications_type` with the eleven operational types. |
| `Crm_LeadContacts` | `leads.name` nullable + `ck_leads_name_or_phone`; `leads.last_contact_outcome / last_contact_at`; table `crm.lead_contact_attempts` (insert-only for `clinic_app`; outcome CHECK; appointment ⇔ «مهتم وحجز»). |
| `Xref_LeadContactForeignKeys` | FKs of the contact history to `identity.users` and `scheduling.appointments` (NO ACTION). |
| `Identity_OperationsWorkspacePermissions` | `Reports.DailySheet.Read` → SALES_RECEPTION, MANAGER. |
| `Clinical_DoctorWorkspacePresence` | O18. `clinical.doctor_workspace_presence` (PK Doctor + patient; `visit_id` FK; `opened_at`, `last_seen_at`, `closed_at`; partial index on live rows). `clinic_app`: SELECT, INSERT and UPDATE of the four presence columns only — no DELETE (AC-STAFF-011): stale and closed rows are simply ignored, and reused when the file is opened again. |
| `Xref_DoctorWorkspacePresenceForeignKeys` | FKs to `staff.doctors` and `patients.patients` (NO ACTION). |
| `Expenses_IdempotencyKey` | O28. `expenses.clinic_expenses.idempotency_key uuid NULL` + unique partial index. |
| `Patients_RegistrationKey` | O29. `patients.patients.registration_key uuid NULL` + unique partial index (insert-only, like the other identity columns). |
| `Finance_ImplantCostParts` | O33. `finance.fixed_lab_revisions.implant_fixture_amount / accessories_amount / abutment_amount numeric(12,2) NULL` + CHECK `ck_fixed_lab_revisions_implant_parts` (all null, or all ≥ 0 and summing to `amount`). The table stays insert-only. |
| `Identity_LabExpenseSheetsPermission` | O32. `Reports.LabExpenses.Read` → SALES_RECEPTION, MANAGER. |
| `Finance_ImplantCrownAbutmentScrew` | O40. Additive: `crown_part_amount / abutment_part_amount / screw_part_amount numeric(12,2) NULL` + CHECK `ck_fixed_lab_revisions_crown_abutment_screw` (all null, or all ≥ 0 adding up to `amount`) + CHECK `ck_fixed_lab_revisions_single_breakdown` (never both breakdowns on one revision). The earlier part columns and every existing row are untouched. |
| `Identity_SalesLeadCreation` | O41. `Crm.Leads.Create` → SALES_RECEPTION (MANAGER already has it). |
| `Patients_LegacyImportWithoutAge` | O44. Additive: `patients.patients.legacy_import boolean NOT NULL DEFAULT false`; `ck_patients_dob_or_age` = `date_of_birth IS NOT NULL OR age_years_recorded IS NOT NULL OR legacy_import`. Existing rows unchanged. |
| `Identity_PatientsLegacyImportPermission` | O44. `Patients.LegacyImport` → MANAGER only (contact-bearing: never DOCTOR). |

Every migration applies from zero and over the previous schema (integration fixture and `Task3_database_upgrades_to_task4`); no row is
deleted or rewritten except the additive backfill `areas = [area]`.

## Lead status vs contact outcome

The eight lifecycle statuses stay the source of truth for open / closed. A contact moves the status only along existing values:
مهتم → Interested, لم يرد → NoAnswer, تم إرسال واتساب → Contacted, غير مهتم → NotInterested (closed), «مهتم وحجز» leaves it (it is
only possible on a converted Lead, which stays Converted). The newest outcome is repeated on the Lead for the list; the history is the
insert-only `lead_contact_attempts`. A contact without a date clears the follow-up date (that follow-up has been done).

## Daily Sheet: where each column comes from

Derived on every read (`Reports/Infrastructure/DailySheet.cs`); nothing is typed into it and no copy of money is stored.

| Column | Source |
|---|---|
| الاسم / NUMBER | `patients.patients.full_name`, `patients.patient_contacts.phone` |
| Cost | Σ the Visit's **Treatment** charges: `final_price` + adjustments — the patient price; null until finalization |
| الإجراء | The Visit's treatment records → procedure display name (no tooth, detail, note or cost) |
| CASH / INSTA / V.C | `finance.payments.amount` of that clinic date by `payment_method_code` (Cash / InstaPay / Visa), signed — refunds and reversals of that date are negative. A patient's money of the day is on their first row only. |
| الكشف | The Visit's **Consultation** charge (billed), shown apart and never added to Cost |
| DR | The appointment's (or walk-in Visit's) Doctor |
| الباقي | What is still unpaid on that Visit's charges now; `patientOutstanding` = the patient's whole balance |
| السيلز | The Lead's Original Sales Employee, otherwise the employee responsible for the patient (`salesIsOriginal` says which) |
| اليوم / التاريخ | The selected clinic-local date and its weekday |

Rows: an appointment of the date that is Confirmed (or arrived, or has a Visit) — a merely Scheduled booking is not on the sheet; a
Rescheduled appointment leaves the old date and its successor appears on the new date once confirmed; Cancelled / No Show stay, without
treatment. A Visit started without an appointment is a `Visit` row. A patient who only paid that day (an earlier balance, an
installment) is a `Collection` row, so service date and payment date stay separate.

Day totals (O9): `GrossCash` = Σ Cash; `Electronic` = Σ InstaPay + Σ Visa; `Expenses` = Σ `expenses.clinic_expenses.amount` of the
date; `TotalIncome` = GrossCash + Electronic; `NetCash` = GrossCash − Expenses; `RefundsAndReversals` is informational (already inside
the figures). An integration test checks the summary against the ledger and the expenses table.

## Commission eligibility (O10)

`IPatientPresenceSource` (Clinical) gives each patient's first presence: the earliest non-voided arrival (`IArrivalReader`, Scheduling)
or finalized Visit. `SalesPayrollService.CommissionLinesAsync` takes the month's allocations plus earlier allocations of patients first
present in the month; an allocation counts only when the patient has a presence, and is earned at `max(allocated_at, first presence)`,
which must fall in the payroll month and before the employee's deactivation. The rate is still the one in force at the collection (a
reversal: the original collection's rate). Items stay unique per allocation, so a repeated arrival never pays twice; finalized payrolls
are untouched. The Manager's Sales report uses the same rule in SQL and adds "awaiting arrival". The audit report classifies every Lead
and Lead-sourced patient: LeadNeverArrived, ConfirmedNeverArrived, ArrivedNoCollection, ArrivedEligible; Walk-In is a total with no
commission.

In V1 a charge exists only after a finalized Visit, so treatment money can never be allocated before presence; an advance payment is
Patient Credit (no allocation) until it is applied after the patient came. The rule still guards the order explicitly.

## Dental chart: quadrant mapping

The stored identity is unchanged (FDI codes; validated by the server). `src/web/src/lib/teeth.ts` is the only mapping.

| Quadrant (patient's) | Permanent FDI | Label | Primary FDI | Label | Chart position |
|---|---|---|---|---|---|
| علوي يمين | 11–18 | 1–8 | 51–55 | A–E | upper, viewer's left |
| علوي يسار | 21–28 | 1–8 | 61–65 | A–E | upper, viewer's right |
| سفلي يمين | 41–48 | 1–8 | 81–85 | A–E | lower, viewer's left |
| سفلي يسار | 31–38 | 1–8 | 71–75 | A–E | lower, viewer's right |

The label is the FDI position digit (1 = central incisor, nearest the midline). The chart is drawn left-to-right inside the RTL page,
so the patient's right is on the viewer's left. Every read-back (selection chips, treatment card, Visit summary, case history, Manager
clinical views) uses `teethText` / `caseWhere`: «علوي يمين — 1، 2 · سفلي يسار — 6».

## Orthodontics multi-select

One Orthodontics case, one work item (price = Gross), one terms revision, one charge, one schedule — whatever is selected. The selection
is stored twice, consistently: `clinical.treatment_cases.details.areas` ("UpperArch,LowerArch", catalog order) and
`orthodontics.ortho_cases.areas`; `ortho_cases.area` keeps the first value for earlier readers. Earlier one-option cases read back as one
option (`areas = [area]`).

## Cost validation

- Add form: the cost field of Implant / Fixed / Removable Prosthetics is marked required, starts empty, accepts an explicit 0, and
  «إضافة العلاج إلى الزيارة» is blocked while it is blank.
- API: `amount` is required on the Doctor's and the Manager's cost routes; the existing finalization guard still refuses a Fixed-Lab case
  without its cost (`fixed_lab.initial_required`).
- Labels only change in the Doctor's form; the stored Fixed Lab expense / revisions and their accounting are unchanged.

## Notification routing

| Event | Type | Recipients |
|---|---|---|
| Moderator / Manager registers a Lead; a Lead is (re)assigned; redistribution on deactivation | `LeadAssigned` | the new owner |
| Lead reassigned | `LeadReassignedAway` | the previous owner (active only) |
| Someone else edits / renames / records a contact on the Lead | `LeadUpdated` | the owner, once per Lead per day |
| Someone else converts the Lead | `LeadConverted` | the owner |
| Moderator registers a patient | `PatientAssigned` | the assigned employee |
| Someone else books / reschedules / cancels | `AppointmentBooked` / `AppointmentRescheduled` / `AppointmentCancelled` | the patient's own Sales employee; if none, every active Sales user only when the actor is not Reception |
| Doctor books the next appointment | `DoctorNextAppointment` | as above |
| Working hours / published week changed | `DoctorScheduleChanged` | every active Sales user (once per Doctor per minute) |
| Visit finalized with money still due | `PatientBalanceDue` | the patient's own Sales employee |
| Doctor referral | `NewDoctorReferral` | every active Sales user (now delivered at once) |

Rules: written in the transaction of the change (a failed change notifies nobody); the actor is never notified of their own action;
inactive users are skipped; `dedupe_key` makes every occurrence unique per recipient; rows hold ids only (no name, phone, reason, note,
amount, cost or clinical value); delivered as Sent at once (the planned reminders still go through the Worker). The SPA keeps one stream
per Sales / Manager tab for the badge, a short notice and live refresh of the open page.

## Interface

- **Sales home** (`/`, O19): the seven figures, then «الديلي شيت» (`HomeDailySheet` → `DailySheetPanel` + `PatientCheckIn`), then the dashboard lists. The sheet re-reads itself every 30 s, on every notification, after a check-in and whenever a Doctor opens or leaves a file (that is when treatments, prices and finalization are saved).
- **Sales:** «إدارة اليوم» (`/today`): overview figures, «متابعات اليوم», one card per Doctor (confirm, arrival), the Daily Sheet and the
  day's money; refreshes itself every 30 s and on every notification. The sheet card: search + day controls, the day's money table and
  «اليوم / التاريخ», the table; a row whose file a Doctor has open is soft red with «الملف مفتوح عند الطبيب» (O17, O18). «عملائي المحتملون»: search, filters, the Lead panel beside the
  list (name, call / WhatsApp, outcome buttons, follow-up date, history). The Lead file converts to a patient, or converts and opens
  booking. The inbox opens the Lead / patient a notification is about; each row names its patient, or for «تغيير في مواعيد عمل
  طبيب» the Doctor (resolved on screen from the booking Doctor list, never stored in the row).
- **Manager:** «شيت اليوم» (`/daily-sheet`); the commission-eligibility audit under التقارير → أداء المبيعات.
- **Moderator:** phone first, the name marked optional.
- **Doctor:** quadrant chart, tooth-only prosthetics, whole-mouth cleaning without a tooth step, Orthodontics choice cards, the
  calendar date picker, «زرعة عظم», required material cost.

## Tests

- `tests/Clinic.IntegrationTests/CrossRole/MasterWorkflowsTests.cs` — O28–O33: the Daily Sheet expense (today's date, one record per key, totals and list against the Manager's list / report, permissions), registration with Medical History (atomic: a refused intake leaves no patient; retry returns the same patient; Doctor read-only; Moderator 403; FR-PAT-001 plain route unchanged), the reschedule notes and history, Leads by registration day with a moving clock (edits never move a Lead; calendars per owner / all), «مصاريف معمل» (required, read-only for Sales, audited Manager revision, no payment / expense / sheet figure moved), and the implant parts (required, summed on the server, revisions with parts, DB CHECK, earlier total-only rows readable).
- `tests/Clinic.IntegrationTests/CrossRole/ExpenseSheetFilterTests.cs` — O35: Fixed + Removable of two Doctors, the Doctor filter and its totals, implant parts per Doctor and total-only history totalled apart, date × Doctor × patient name / code combined, pages with the same count / totals on every page, literal search (`%`, `_`, `\`), bad input 400, roles (Doctor / Moderator 403), a Manager revision read at once by Sales, a deactivated Doctor still listed and filterable, no payment / expense created.
- `tests/Clinic.IntegrationTests/Finance/FinanceScopeFilterTests.cs` — O36: two Doctors × two Sales employees × a Walk-In: charges / payments (with `doctorAllocated`) / pending / plans by Doctor, charges / payments / credit / eligibility by Sales, Walk-In never attributed, commission unchanged (5 % of Lead money), a refund and a reversal reconciled inside each Doctor / Sales view (Σ part allocated to the Doctor = Σ collected on the Doctor's charges; Lead payments net of the refund = Lead charges collected), no row listed twice, dates and combinations, Manager-only, bad ids 400.
- `tests/Clinic.IntegrationTests/CrossRole/SalesManagerUnificationTests.cs` — O37: the Manager's Leads list for one employee equals that employee's list filter for filter (rows, order, count, figures, calendar); a Sales contact read by the Manager, a Manager reassignment read by the new owner; expenses and payments by either role on both Daily Sheets; the shared lists identical for both roles; Manager-only routes still 403 for Sales.
- `tests/Clinic.IntegrationTests/Patients/LegacyImportTests.cs` — O44: the Manager imports without age once (201, then 200 with the same patient), Walk-In without Sales employee, no appointment / charge / payment, audited, found by Sales with age not recorded; the key is mandatory; Sales and Manager forms still require a date of birth or age; the database still refuses an ageless non-legacy patient; Sales / Doctor / Moderator 403.
- `tests/Clinic.IntegrationTests/Import/PatientImportTests.cs` — O44: the import tool on synthetic workbooks only — Egyptian phone canonical forms, name matching keys, every identity rule (merge / separate / review / reject), the .xlsx reader, an end-to-end import run twice (the second registers nobody), private outputs refused inside a git repository.
- `tests/Clinic.IntegrationTests/CrossRole/SalesLeadsTests.cs` — O41 / O42: Sales creates phone-only and named Leads of its own (Original = Responsible = creator, immediately in today's list and calendar, audited, no patient / notification), the duplicate check is a hint only, phone required, no owner for Sales, the Moderator and Manager creation unchanged, Doctor / Moderator 403; Leads by Cairo registration day (23:30 vs 00:15 across the UTC midnight), a later contact never moves a Lead, «كل الشهر», calendar counts = lists, search with the day / month, pages, another employee's Lead never shown, follow-ups still across months.
- `tests/Clinic.IntegrationTests/CrossRole/MasterWorkflowsTests.cs` → `F_implant_expense_parts…` — O40: Crown / Abutment / Screw required (missing, negative, three decimals, a mismatching amount, the earlier names all refused, nothing stored), persisted in the new columns, revisions with parts, the database CHECKs (sum, partial, negative, both breakdowns), total-only and earlier-breakdown history readable under their own names; `ExpenseSheetFilterTests` — the three totals + without-breakdown reconcile with the grand total under the Doctor filter.
- `tests/Clinic.IntegrationTests/Demo/DemoDaysTests.cs` → `DemoSheetsAndLeadsPackTests` — O43: `sheets-leads` runs once (the second run adds nothing); Fixed + Removable of one Doctor, Fixed / Removable of two others, Crown / Abutment / Screw implants of three Doctors adding up to their totals, 12 Leads over two months (several on one day, Moderator and Sales-created, phone-only and named, follow-ups on other days).
- `tests/Clinic.IntegrationTests/CrossRole/NewReferralsCardTests.cs` — O39: on the card while unbooked (the Visit's own earlier booking ignored), off once booked with any Doctor, back when that booking is cancelled, never a status change or audit row, a referral moved off New stays off, Doctor 403.
- `tests/Clinic.IntegrationTests/Demo/DemoDaysTests.cs` → `DemoTodayPackTests` — the `today` pack and `manager.demo` (idempotent, reconciled, every appointment state, both sheets, Medical History, Leads).
- `tests/Clinic.ArchitectureTests/MasterWorkflowsContractTests.cs` — the sheet DTOs carry exactly the approved members; the read key is Sales / Manager only and never writes; the registration request has no medical member; the reschedule dialog sends no type; the Moderator form has no intake.
- `tests/Clinic.IntegrationTests/Clinical/TreatmentScopeRulesTests.cs` — prosthetics on teeth only (and area history readable), removable
  material codes, whole-mouth cleaning, every Orthodontics combination as one case / charge / schedule, legacy one-option cases, required
  material cost (explicit 0 accepted), privacy of the cost.
- `tests/Clinic.IntegrationTests/CrossRole/DoctorPresenceTests.cs` — O18: the open file shows for Sales and the Manager and clears on
  close; no appointment / Arrival / Visit / payment / charge changes; a silent page drops out after 90 s (moving clock) with no row
  deleted; Doctor-only writes, reader-only reads, real ids only.
- `tests/Clinic.IntegrationTests/CrossRole/OperationsWorkspaceTests.cs` — phone-only Lead and its routing, Moderator patient notice and a
  refused one, name edit and contacts with follow-up dates (moving clock), booking proof and single conversion, reassignment notices,
  appointment / Doctor / schedule / balance notices and their privacy, the inbox stream, the Daily Sheet from confirmation to refund and
  its totals against the ledger, No Show / reschedule / collection rows, and the commission gate with the eligibility audit.
- Updated: `DoctorModuleTests`, `CrossRoleScenarioTests`, `RedistributionTests`, `CrmPrivacyAndDatabaseTests`, `DatabaseGateTests`,
  `Task4SecurityDatabaseTests`, the OpenAPI snapshots and the role matrix.
- Web (`npm test`): `teeth.test.ts`, `doctor.test.ts`, `treatmentDraft.test.ts`, `calendar.test.ts`, `moderator.test.ts`,
  `operations.test.ts`, `masterWorkflows.test.ts` (O28–O33 helpers: months / days, reschedule defaults and body, implant parts, intake in the form, the sheets, the menu; O35 sheet filters / query / pages), `financeScope.test.ts` (O36: which tab honours which filter, the query, the address bar, exact sums), `unification.test.ts` (O37: one component per shared page, the menus).
