using Clinic.SharedKernel.Security;

namespace Clinic.Modules.Patients.Contracts.Contact;

/// <summary>Phone / WhatsApp of a patient for Sales / Manager operational DTOs. C-Contact: never used by Doctor code.</summary>
[ContactData]
/// <summary>
/// <paramref name="AttributedSalesEmployeeId"/>: the Sales employee the clinic's sheets show for the patient (Owner decisions 2026-11-13 /
/// -14) — the Lead's Original Sales Employee for a Lead-sourced patient, otherwise the responsible employee; null when there is none.
/// Sales / Manager audiences only (never a Doctor DTO).
/// </summary>
public sealed record PatientContactSummary(Guid PatientId, string? Phone, string? Whatsapp, Guid? AttributedSalesEmployeeId = null);

/// <summary>
/// Contact lookup for other modules' Sales / Manager audiences only (appointments, referrals, feedback queue).
/// An architecture test keeps every Doctor feature namespace away from this contract.
/// </summary>
public interface IPatientContactDirectory
{
    Task<IReadOnlyDictionary<Guid, PatientContactSummary>> FindManyAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken);
}

/// <summary>
/// Moderator duplicate check (Owner decision 2026-11-03): whether a registered patient already has this phone. The same match the Sales
/// registration form used (the phone-prefix search, then the same digits), answered as a yes / no only: no patient data is returned.
/// </summary>
public interface IPatientPhoneLookup
{
    Task<bool> AnyWithPhoneAsync(string phone, CancellationToken cancellationToken);
}

/// <summary>Acquisition attribution of a patient (Q-PAT-1): WalkIn has no Original Sales Employee; Lead keeps it forever.</summary>
public sealed record PatientAttribution(Guid PatientId, string PatientSource, Guid? OriginalSalesEmployeeId);

/// <summary>Manager-side compensation input (Sales commission, FR-PAYROLL-001 / -004). Never used by Doctor code.</summary>
public interface IPatientAttributionSource
{
    Task<IReadOnlyDictionary<Guid, PatientAttribution>> AttributionsAsync(IEnumerable<Guid> patientIds, CancellationToken cancellationToken);

    /// <summary>
    /// Owner decision 2026-11-21 (Manager finance by Sales employee): the patients whose persisted attribution is a Lead of this Original
    /// Sales Employee. Walk-In / Direct patients are never attributed to anyone (not even their responsible employee).
    /// </summary>
    Task<IReadOnlyList<Guid>> LeadPatientsOfAsync(Guid originalSalesEmployeeId, CancellationToken cancellationToken);
}
