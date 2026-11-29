// Task 3 audience DTOs (appointments, visits, clinical work, prescriptions, referrals, feedback, notifications) and their
// Arabic labels. Money is a decimal string; the SPA never computes with floating point.

import type { AgeDisplay } from './types';

export type AppointmentStatus = 'Scheduled' | 'Confirmed' | 'InTreatment' | 'Completed' | 'Cancelled' | 'NoShow' | 'Rescheduled';
export type AppointmentKind = 'Standard' | 'ImplantFollowUp';

/** Exactly the seven frozen statuses. Arrival is an event (arrivedAt), never a status. */
export const appointmentStatusLabels: Record<AppointmentStatus, string> = {
  Scheduled: 'محجوز',
  Confirmed: 'مؤكد',
  InTreatment: 'قيد العلاج',
  Completed: 'مكتمل',
  Cancelled: 'ملغي',
  NoShow: 'لم يحضر',
  Rescheduled: 'أعيدت جدولته',
};

export const appointmentKindLabels: Record<AppointmentKind, string> = {
  Standard: 'موعد عادي',
  ImplantFollowUp: 'متابعة زراعة',
};

export const isOpenAppointment = (status: AppointmentStatus) => status === 'Scheduled' || status === 'Confirmed';

export interface NamedRef {
  id: string;
  name: string;
}

export interface SalesDoctorLookupItem {
  id: string;
  name: string;
  specialty: string | null;
}

export interface AvailabilityRange {
  id: string;
  date: string;
  start: string;
  end: string;
}

export interface AvailabilityWeek {
  doctorId: string;
  weekStart: string;
  status: 'None' | 'Draft' | 'Published';
  publishedAt: string | null;
  ranges: AvailabilityRange[];
  version: string | null;
}

export interface AvailabilitySlots {
  doctor: NamedRef;
  ranges: AvailabilityRange[];
  booked: { appointmentId: string; startAt: string; effectiveEndAt: string }[];
}

export interface SalesAppointment {
  id: string;
  patient: { id: string; patientCode: string; fullName: string; phone: string | null };
  doctor: NamedRef;
  startAt: string;
  durationMinutes: number;
  effectiveEndAt: string;
  status: AppointmentStatus;
  reason: string;
  salesNotes: string | null;
  kind: AppointmentKind;
  previousAppointmentId: string | null;
  rescheduledToAppointmentId: string | null;
  arrivedAt: string | null;
  arrivalRecordedByUserId: string | null;
  statusChangedAt: string | null;
  statusChangeReason: string | null;
  visitEndedAt: string | null;
  createdAt: string;
  version: string;
  /** The patient's Sales employee (the Lead's original one, otherwise the responsible one) — Sales / Manager views only. */
  salesName?: string | null;
}

export interface DoctorPatientRef {
  id: string;
  patientCode: string;
  fullName: string;
  ageDisplay: AgeDisplay;
}

export interface DoctorAppointment {
  id: string;
  patient: DoctorPatientRef;
  startAt: string;
  durationMinutes: number;
  effectiveEndAt: string;
  status: AppointmentStatus;
  reason: string;
  kind: AppointmentKind;
  arrivedAt: string | null;
  canReschedule: boolean;
  version: string;
}

export interface DoctorQueueItem {
  appointmentId: string;
  patient: DoctorPatientRef;
  reason: string;
  startAt: string;
  durationMinutes: number;
  arrivedAt: string;
}

/** One range of a Doctor's standing week (weekday 0 = Sunday … 6 = Saturday), defined by the Manager only. */
export interface WorkingHoursRange {
  weekday: number;
  start: string;
  end: string;
}

export interface WorkingSchedule {
  doctorId: string;
  defined: boolean;
  ranges: WorkingHoursRange[];
  updatedAt: string | null;
  version: string | null;
}

/** The Doctor's read-only week: effective hours per day (a published week, else the standing week) and the standing week. */
export interface DoctorSchedule {
  weekStart: string;
  published: boolean;
  ranges: AvailabilityRange[];
  appointments: DoctorAppointment[];
  workingHours: WorkingHoursRange[];
}

/** The Doctor's day (live stream and start page): today's queue and today's own appointments, Doctor DTOs only. */
export interface DoctorToday {
  date: string;
  queue: DoctorQueueItem[];
  appointments: DoctorAppointment[];
}

// ---- Clinical (Doctor audience) ----

/** A catalog condition on another field: it equals a value, or (a `multi` field) contains it. */
export interface OptionCondition {
  field: string;
  equals?: string;
  contains?: string;
}

export interface OptionField {
  name: string;
  /** `multi` = one or more of `values`, stored comma-separated (Orthodontics: upper arch, lower arch, appliance). */
  kind: 'enum' | 'multi' | 'text';
  values?: string[];
  required?: boolean;
  requiredWhen?: OptionCondition;
  allowedWhen?: OptionCondition;
}

export interface ProcedureType {
  code: string;
  name: string;
  category: string;
  labModel: 'General' | 'Fixed';
  optionDefinition: {
    teeth: 'none' | 'optional' | 'single' | 'required';
    /** `none` = recorded on teeth only; `fullMouth` = always the whole mouth, nothing to choose. Absent = a free area may be given. */
    area?: 'none' | 'fullMouth';
    fields: OptionField[];
  };
}

export interface Step {
  id: string;
  stepCode: string;
  status: 'Pending' | 'Completed';
  completedAt: string | null;
  completedInVisitId: string | null;
  completedBy: NamedRef | null;
}

export interface Measurement {
  id: string;
  canalNumber: number;
  lengthMm: string;
  recordedInVisitId: string;
  recordedBy: NamedRef;
  recordedAt: string;
}

export interface Implant {
  hasBoneGraft: boolean;
  hasMembrane: boolean;
  procedureDate: string | null;
  healingMonths: number;
}

export interface OwnPricing {
  workItemId: string;
  lineId: string;
  price: string;
  discount: string;
  entrySeq: number;
  version: string;
}

export interface CaseSummary {
  id: string;
  procedureCode: string;
  procedureName: string;
  status: 'Planned' | 'Active' | 'Completed' | 'Cancelled';
  teeth: string[];
  area: string | null;
  details: Record<string, string>;
  labModel: 'General' | 'Fixed';
  startedBy: NamedRef;
  startedAt: string;
  completedAt: string | null;
  version: string;
}

export interface TreatmentRecord {
  recordId: string;
  doctor: NamedRef;
  case: CaseSummary;
  startedInThisVisit: boolean;
  steps: Step[];
  measurements: Measurement[];
  implant: Implant | null;
  ownPricing: OwnPricing | null;
}

export interface VisitDetail {
  id: string;
  patient: DoctorPatientRef;
  doctor: NamedRef;
  appointmentId: string | null;
  status: 'Draft' | 'InProgress' | 'Finalized';
  startedAt: string;
  finalizedAt: string | null;
  clinicalNotes: string | null;
  consultationFee: string | null;
  consultationLine: { lineId: string; fee: string; discount: string; entrySeq: number } | null;
  isOwn: boolean;
  canEdit: boolean;
  treatments: TreatmentRecord[];
  version: string;
}

export interface VisitListItem {
  id: string;
  doctor: NamedRef;
  status: VisitDetail['status'];
  startedAt: string;
  finalizedAt: string | null;
  treatmentCount: number;
}

export const visitStatusLabels: Record<VisitDetail['status'], string> = {
  Draft: 'مسودة',
  InProgress: 'جارية',
  Finalized: 'منتهية',
};

export const caseStatusLabels: Record<CaseSummary['status'], string> = {
  Planned: 'مخططة',
  Active: 'نشطة',
  Completed: 'مكتملة',
  Cancelled: 'ملغاة',
};

export const stepLabels: Record<string, string> = {
  AccessCavity: 'فتح التجويف',
  MechanicalPreparation: 'التحضير الميكانيكي',
  Obturation: 'الحشو النهائي للقنوات',
  /** History only (Owner decision 2026-11-01: Post & Core is no longer offered; earlier records stay readable). */
  PostAndCore: 'الوتد والقلب',
};

/** Arabic labels for catalog option fields and values (the codes stay language-neutral in the API). */
export const optionLabels: Record<string, string> = {
  filling_type: 'نوع الحشو',
  composite_zone: 'منطقة الكومبوزيت',
  extraction_type: 'نوع الخلع',
  material: 'الخامة',
  type: 'النوع',
  quality: 'الجودة',
  name: 'الاسم',
  details: 'التفاصيل',
  area: 'المنطقة',
  areas: 'التقويم',
  appliance_type: 'نوع الجهاز',
  GIC: 'زجاجي أيونومر (GIC)',
  Composite: 'كومبوزيت',
  Anterior: 'أمامي',
  Posterior: 'خلفي',
  Simple: 'بسيط',
  Surgical: 'جراحي',
  AdvancedSurgical: 'جراحي متقدم',
  PorcelainPFM: 'بورسلين / PFM',
  Zirconia: 'زيركونيا',
  Emax: 'إي ماكس',
  Complete: 'كامل',
  Partial: 'جزئي',
  // Owner decision 2026-11-13: the two removable materials read «مرن» and «أكريليك»; the stored codes are unchanged.
  FlexibleAcrylic: 'مرن',
  StandardAcrylic: 'أكريليك',
  Basic: 'أساسي',
  HighQuality: 'جودة عالية',
  UpperArch: 'الفك العلوي',
  LowerArch: 'الفك السفلي',
  Appliance: 'جهاز',
};

export const label = (code: string) => optionLabels[code] ?? code;

/** A stored detail value as text: a multi-value detail («UpperArch,LowerArch») reads «الفك العلوي + الفك السفلي». */
export const detailLabel = (value: string) => value.split(',').map(label).join(' + ');

/** The Orthodontics options of a case: every selected one (new cases) or the single earlier one. */
export function orthoAreasOf(ortho: { area: string; areas?: string[] | null }): string[] {
  return ortho.areas && ortho.areas.length > 0 ? ortho.areas : [ortho.area];
}

export interface PricingLineSales {
  lineId: string;
  kind: 'WorkItem' | 'Consultation';
  patient: { id: string; patientCode: string; fullName: string };
  procedureName: string | null;
  treatingDoctor: NamedRef;
  price: string;
  discount: string;
  total: string;
  entrySeq: number;
  lastSetBy: { role: string; at: string } | null;
}

export interface SalesClinicalSummary {
  patientId: string;
  cases: {
    caseId: string;
    procedureName: string;
    treatingDoctor: NamedRef;
    status: CaseSummary['status'];
    price: string | null;
    discount: string | null;
    total: string | null;
    paid: string | null;
    remaining: string | null;
  }[];
  referrals: { referralType: ReferralType; reason: string; followUpInstructions: string | null; status: ReferralStatus; createdAt: string }[];
}

export interface OrthoCase {
  treatmentCaseId: string;
  /** The first selected option (kept for earlier one-option cases). */
  area: string;
  /** Every selected option: one or more of UpperArch, LowerArch, Appliance. */
  areas: string[];
  applianceType: string | null;
  terms: { revisionNumber: number; grossTotalPrice: string; depositAmount: string; numberOfMonths: number; enteredAt: string };
  chargeEstablished: boolean;
}

export interface FixedLab {
  treatmentCaseId: string;
  entered: boolean;
  currentAmount: string | null;
  revisionNumber: number | null;
  enteredAt: string | null;
  /** Crown / Abutment / Screw of an Implant; null for prosthetics and for earlier implants. */
  implantParts?: import('../lib/treatmentDraft').SavedImplantParts | null;
  /** An Implant entered with the earlier breakdown (shown under its own labels); null otherwise. */
  legacyImplantParts?: import('../lib/treatmentDraft').EarlierImplantParts | null;
}

// ---- Prescriptions ----

export interface MedicationItem {
  id: string;
  sortOrder: number;
  medicationName: string;
  dosage: string | null;
  frequency: string | null;
  duration: string | null;
  instructions: string | null;
  /** The structured catalog product; null = an explicit custom (not listed) medicine. */
  catalogCode: string | null;
  isCustom: boolean;
}

// ---- Structured prescription catalog (Owner decision 2026-11-01) ----

export type MedicationForm = 'Tablet' | 'Capsule' | 'Syrup' | 'Suspension' | 'Mouthwash' | 'Gel' | 'Paste';

export interface CatalogVariant {
  strength: string;
  displayName: string;
}

export interface CatalogProduct {
  code: string;
  brand: string;
  generic: string;
  manufacturer: string;
  category: string;
  form: MedicationForm;
  pediatric: boolean;
  variants: CatalogVariant[];
  defaultDose: string;
  defaultFrequency: string;
  defaultDuration: string;
  suggestedInstructions: string[];
  /** Added by the clinic through «إضافة علاج غير موجود» (code «local:…»), reusable by every prescriber. */
  local: boolean;
}

export interface PrescriptionCatalog {
  categories: { code: string; label: string }[];
  products: CatalogProduct[];
  choices: { dosesByForm: Record<string, string[]>; frequencies: string[]; durations: string[]; instructions: string[]; instructionsByForm: Record<string, string[]> };
}

// ---- The Doctor's recent patients (Owner decision 2026-11-01) ----

export interface DoctorRecentPatient {
  id: string;
  patientCode: string;
  fullName: string;
  ageDisplay: AgeDisplay;
  lastVisitId: string;
  lastVisitAt: string;
  lastVisitStatus: VisitDetail['status'];
  lastTreatments: string[];
  visitCount: number;
}

export interface Prescription {
  id: string;
  patientId: string;
  visitId: string;
  doctor: NamedRef;
  generalNotes: string | null;
  createdAt: string;
  visitFinalized: boolean;
  isOwn: boolean;
  items: MedicationItem[];
  version: string;
}

export interface PrescriptionPrint {
  clinicName: string;
  clinicContact: string;
  patientName: string;
  patientCode: string;
  patientAge: AgeDisplay;
  doctorName: string;
  doctorSpecialty: string | null;
  date: string;
  generalNotes: string | null;
  medications: MedicationItem[];
}

// ---- Referrals ----

export type ReferralType = 'Surgery' | 'Implant' | 'Orthodontics' | 'Prosthetics' | 'Other';
export type ReferralStatus = 'New' | 'Contacted' | 'Booked' | 'Completed' | 'Lost';

export const referralTypeLabels: Record<ReferralType, string> = {
  Surgery: 'جراحة',
  Implant: 'زراعة',
  Orthodontics: 'تقويم',
  Prosthetics: 'تركيبات',
  Other: 'أخرى',
};

export const referralStatusLabels: Record<ReferralStatus, string> = {
  New: 'جديد',
  Contacted: 'تم التواصل',
  Booked: 'تم الحجز',
  Completed: 'مكتمل',
  Lost: 'لم يتم',
};

export interface DoctorReferral {
  id: string;
  referralType: ReferralType;
  reason: string;
  notes: string | null;
  followUpInstructions: string | null;
  status: ReferralStatus;
  referringDoctor: NamedRef;
  createdAt: string;
}

/** Sales view: destination, reason and instructions — the Doctor's notes do not exist on this type. */
export interface SalesReferral {
  id: string;
  patient: { id: string; patientCode: string; fullName: string; phone: string | null };
  referralType: ReferralType;
  reason: string;
  followUpInstructions: string | null;
  status: ReferralStatus;
  referringDoctorId: string;
  referringDoctorName: string;
  createdAt: string;
  version: string;
  /** The patient's next live appointment (Owner decision 2026-11-15), so a referral is not booked twice by mistake. */
  nextBooking?: { appointmentId: string; startAt: string; durationMinutes: number; status: string; doctorName: string } | null;
}

// ---- Feedback ----

/** «التقييمات» (owner decision 2026-11-03): a patient with a finalized Visit and no recorded feedback; the latest Visit's Doctor and time. */
export interface PatientWithoutFeedback {
  patient: { id: string; patientCode: string; fullName: string };
  doctor: NamedRef;
  lastVisitAt: string;
}

/** A recorded feedback as Sales / Reception reads it: what the patient said about a Doctor (older patient-web entries may carry a rating). */
export interface RecordedFeedback {
  id: string;
  patient: { id: string; patientCode: string; fullName: string };
  doctor: NamedRef;
  comment: string | null;
  rating: number | null;
  recordedAt: string;
}

export interface FeedbackResult {
  id: string;
  source: 'PatientWeb' | 'SalesEntered';
  doctor: NamedRef;
  patient: { id: string; patientCode: string; fullName: string };
  visitId: string | null;
  rating: number | null;
  comment: string | null;
  recordedAt: string;
}

export const feedbackSourceLabels: Record<FeedbackResult['source'], string> = {
  PatientWeb: 'نموذج الموقع',
  SalesEntered: 'سجلته المبيعات',
};

// ---- Notifications ----

export interface InboxItem {
  id: string;
  notificationType: string;
  relatedEntityType: string;
  relatedEntityId: string;
  patient: { id: string; patientCode: string; fullName: string } | null;
  sentAt: string | null;
  readAt: string | null;
}

export const notificationTypeLabels: Record<string, string> = {
  AppointmentTomorrow: 'موعد غداً',
  ImplantFollowUpTomorrow: 'متابعة زراعة غداً',
  OrthodonticInstallmentDueTomorrow: 'قسط تقويم مستحق غداً',
  NewDoctorReferral: 'تحويل جديد من طبيب',
  OutstandingPaymentFollowUp: 'متابعة مبلغ متبقٍ',
  PendingFollowUp: 'متابعة مستحقة',
  FeedbackRequestPending: 'مريض بانتظار تسجيل تقييم',
  // Operational events (Owner decision 2026-11-13)
  LeadAssigned: 'عميل محتمل جديد مُسند إليك',
  LeadReassignedAway: 'نُقل عميل محتمل إلى زميل',
  LeadUpdated: 'تعديل على عميل محتمل لديك',
  LeadConverted: 'تحويل عميل محتمل إلى مريض',
  PatientAssigned: 'مريض جديد مُسند إليك',
  AppointmentBooked: 'حجز موعد جديد',
  AppointmentRescheduled: 'تغيير موعد',
  AppointmentCancelled: 'إلغاء موعد',
  DoctorNextAppointment: 'موعد قادم حدده الطبيب',
  DoctorScheduleChanged: 'تغيير في مواعيد عمل طبيب',
  PatientBalanceDue: 'مبلغ متبقٍ بعد انتهاء زيارة',
};

export const discountRoleLabels: Record<string, string> = {
  DOCTOR: 'الطبيب',
  SALES_RECEPTION: 'المبيعات / الاستقبال',
  MANAGER: 'المدير',
};
