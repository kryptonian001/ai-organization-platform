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
    BeforeSnapshotConstruction
}
