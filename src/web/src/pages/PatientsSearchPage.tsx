import { useAuth } from '../auth/AuthContext';
import { DoctorPatientsPage } from './doctor/DoctorPatientsPage';
import { SalesPatientsPage } from './SalesPatientsPage';

/**
 * «المرضى» (FR-PAT-004). The Doctor has their own page (code / name only, no contact data — Owner decision 2026-11-01). Sales / Reception
 * and the Manager share one page (Owner decision 2026-11-21, Sales / Manager unification): search by code, name or phone, «آخر المرضى»
 * with «عرض المزيد», and «تسجيل مريض جديد» with the Medical History section. Each role reads its own audience route; the server decides
 * what a result contains.
 */
export function PatientsSearchPage() {
  const { me } = useAuth();
  return me?.role === 'DOCTOR' ? <DoctorPatientsPage /> : <SalesPatientsPage />;
}
