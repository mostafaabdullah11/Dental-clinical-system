// The day's operations (Owner decision 2026-11-13): the Daily Sheet, its totals and the Manager's commission-eligibility audit.
// Money is a decimal string (two places); the SPA never computes money with floating point.

export interface DailySheetProcedure {
  name: string;
  /** The patient price of this treatment once the Visit is finalized. */
  price: string | null;
}

export type DailySheetRowKind = 'Appointment' | 'Visit' | 'Collection';

export interface DailySheetRow {
  kind: DailySheetRowKind;
  appointmentId: string | null;
  visitId: string | null;
  patient: { id: string; patientCode: string; fullName: string };
  phone: string | null;
  startAt: string | null;
  appointmentStatus: string | null;
  arrivedAt: string | null;
  visitStatus: string | null;
  doctorName: string | null;
  procedures: DailySheetProcedure[];
  /** Cost = the patient price of the Visit's treatments after discount (never an internal lab / material cost). */
  cost: string | null;
  consultation: string | null;
  cash: string;
  instaPay: string;
  card: string;
  /** Still unpaid on this Visit's charges (null before the Visit is finalized). */
  remaining: string | null;
  patientOutstanding: string;
  salesName: string | null;
  salesIsOriginal: boolean;
}

export interface DailySheetSummary {
  grossCash: string;
  instaPay: string;
  card: string;
  electronic: string;
  expenses: string;
  totalIncome: string;
  netCash: string;
  refundsAndReversals: string;
}

export interface DailySheetCounts {
  scheduled: number;
  confirmed: number;
  arrived: number;
  inTreatment: number;
  completed: number;
  noShow: number;
  cancelled: number;
}

export interface DailySheet {
  date: string;
  weekday: number;
  rows: DailySheetRow[];
  summary: DailySheetSummary;
  counts: DailySheetCounts;
  /** Owner decision 2026-11-21: the expenses counted in «مجموع المصروفات» (they add up to summary.expenses). */
  expenses: DailySheetExpense[];
}

export interface DailySheetExpense {
  id: string;
  category: string;
  description: string;
  amount: string;
  recordedAt: string;
}

/** GET /api/sales/doctor-presence: a patient whose file a Doctor has open right now (ids only). */
export interface DoctorPresence {
  patientId: string;
  visitId: string | null;
  openSince: string;
}

export type CommissionState = 'LeadNeverArrived' | 'ConfirmedNeverArrived' | 'ArrivedNoCollection' | 'ArrivedEligible';

export const commissionStateLabels: Record<CommissionState, string> = {
  LeadNeverArrived: 'عميل لم يحضر بعد',
  ConfirmedNeverArrived: 'موعد مؤكد ولم يحضر',
  ArrivedNoCollection: 'حضر — لا تحصيل بعد',
  ArrivedEligible: 'حضر وسدد — مستحق للعمولة',
};

export interface CommissionEligibilityRow {
  kind: 'Lead' | 'Patient';
  id: string;
  patientCode: string | null;
  name: string | null;
  phone: string | null;
  salesName: string | null;
  state: CommissionState;
  firstPresenceAt: string | null;
  collected: string;
}

export interface CommissionEligibility {
  rows: CommissionEligibilityRow[];
  byState: { key: CommissionState; count: number }[];
  walkInPatients: number;
  walkInCollected: string;
}

/** GET /api/{sales|manager}/lab-expenses (Owner decision 2026-11-21): Fixed / Removable Prosthetics cases and their internal lab expense. */
export interface LabExpenseRow {
  treatmentCaseId: string;
  date: string;
  patient: { id: string; patientCode: string; fullName: string };
  doctorId: string;
  doctorName: string;
  procedureCode: string;
  procedureName: string;
  material: string | null;
  prosthesisType: string | null;
  /** Null while none has been entered — never shown as zero. */
  labExpense: string | null;
  revised: boolean;
}

/** A Doctor of the sheets' «الطبيب» filter (every active Doctor, plus a deactivated one who still has cases on the sheet). */
export interface SheetDoctorOption {
  id: string;
  fullName: string;
  isActive: boolean;
}

/** One page of a sheet: the filters apply on the server, and every total / count covers all filtered cases, not only this page. */
interface SheetPage<TRow> {
  from: string;
  to: string;
  doctorId: string | null;
  query: string | null;
  rows: TRow[];
  page: number;
  pageSize: number;
  totalCount: number;
  withoutExpense: number;
  doctors: SheetDoctorOption[];
}

export interface LabExpenseSheet extends SheetPage<LabExpenseRow> {
  total: string;
}

/**
 * What is known about an Implant case's cost: Crown / Abutment / Screw ('Parts'), the earlier breakdown under its own labels
 * ('EarlierParts'), one total only ('TotalOnly'), or nothing yet ('NotEntered').
 */
export type ImplantCostKind = 'Parts' | 'EarlierParts' | 'TotalOnly' | 'NotEntered';

/** GET /api/{sales|manager}/implant-expenses (Owner decision 2026-11-27): Implant cases with Crown, Abutment, Screw and the total. */
export interface ImplantExpenseRow {
  treatmentCaseId: string;
  date: string;
  patient: { id: string; patientCode: string; fullName: string };
  doctorId: string;
  doctorName: string;
  /** Null unless costKind is 'Parts' (never invented for an earlier case). */
  crown: string | null;
  abutment: string | null;
  screw: string | null;
  total: string | null;
  costKind: ImplantCostKind;
  /** 'EarlierParts' only: «سعر الزرعة», «الأكسسوريز», «سعر الطربوش» as entered — shown under those labels, never as Crown / Abutment / Screw. */
  earlierImplantFixture: string | null;
  earlierAccessories: string | null;
  earlierTarboosh: string | null;
  revised: boolean;
}

export interface ImplantExpenseSheet extends SheetPage<ImplantExpenseRow> {
  crownTotal: string;
  abutmentTotal: string;
  screwTotal: string;
  /** The earlier cases without Crown / Abutment / Screw (their sum and count) — never re-split into parts. */
  withoutBreakdownTotal: string;
  withoutBreakdownCount: number;
  total: string;
}
