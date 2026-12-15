namespace Organization.Infrastructure.Financial;

internal enum BudgetStoreFailurePoint
{
    DuringAccountPreparation,
    DuringSettlementPreparation,
    BeforeReservationPublication,
    BeforeAuditPreparation,
    BeforeDispatchPublication,
    BeforeSettlementPublication,
    DuringConflictPreparation,
    BeforeSnapshotConstruction,
    BeforeConsumptionAuditPreparation,
    BeforeDispatchAuditPreparation,
    BeforeReleasePreparation,
    BeforeReleaseAuditPreparation,
    BeforeUnresolvedAuditPreparation,
    BeforeSettlementAuditPreparation,
    BeforeCriticalProtectionPreparation,
    BeforeCriticalProtectionPublication,
    BeforeConflictAuditPreparation,
    DuringReservationAccountPreparation,
    BeforeReservationAuditPreparation,
    BeforeCriticalFallbackPreparation,
    BeforeCriticalFallbackAuditValidation,
    BeforeCriticalFallbackPublication,
    BeforeConflictQualificationPublication,
    BeforeConflictPublication
}
