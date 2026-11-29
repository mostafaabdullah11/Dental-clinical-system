// «تحويلات الأطباء» → «حجز موعد» (Owner decision 2026-11-15): the referral row opens the one booking form with the referred patient
// chosen and the referral shown beside it. Nothing is booked, linked or changed by opening it; the booking is the normal booking.
// Pure functions (no React, no network) so the behaviour is unit-tested.
import type { SalesReferral } from '../api/task3';

export interface ReferralBooking {
  referralId: string;
  patient: { id: string; patientCode: string; fullName: string };
  /** The referral's destination as Reception reads it (زراعة, تقويم …). */
  destination: string;
  reason: string;
  instructions: string | null;
  doctorName: string;
}

/** Where «حجز موعد» goes: the booking page for that patient, carrying the referral to show (not to store). */
export function referralBookingTarget(referral: SalesReferral, destination: string): { to: string; state: { referralBooking: ReferralBooking } } {
  return {
    to: `/appointments?patientId=${encodeURIComponent(referral.patient.id)}`,
    state: {
      referralBooking: {
        referralId: referral.id,
        patient: { id: referral.patient.id, patientCode: referral.patient.patientCode, fullName: referral.patient.fullName },
        destination, reason: referral.reason, instructions: referral.followUpInstructions, doctorName: referral.referringDoctorName,
      },
    },
  };
}

/** The referral the booking page was opened from — only when it is about the patient in the address. */
export function referralStart(patientId: string | null, state: unknown): ReferralBooking | null {
  const handed = (state as { referralBooking?: ReferralBooking } | null)?.referralBooking;
  return handed?.patient?.id && (!patientId || handed.patient.id === patientId) ? handed : null;
}

/** The visit reason the form starts with (editable): the destination and the referral's reason, within the 500-character limit. */
export function referralReason(booking: ReferralBooking): string {
  return `تحويل ${booking.destination}: ${booking.reason.trim()}`.slice(0, 500);
}
