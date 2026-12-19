using Organization.Application.Exceptions;
using Organization.Application.Interfaces.Financial;
using Organization.Application.Interfaces.Security;
using Organization.Contracts.Financial;
using Organization.Contracts.Security;

namespace Organization.Application.Services.Financial;

public sealed class BudgetReservationService : IBudgetReservationService
{
    private const int VerifiedMaximumAttempts = 1;

    private readonly ImmutableBudgetPolicyCollection _policies;
    private readonly IRequestCostBoundPolicyResolver _policyResolver;
    private readonly IRequestCostBoundCalculator _calculator;
    private readonly IBudgetReservationStore _reservationStore;
    private readonly IBudgetProviderRequestAuthorizationContext _authorizationContext;
    private readonly IProviderRequestPolicyEvaluator _providerPolicyEvaluator;
    private readonly TimeProvider _timeProvider;

    public BudgetReservationService(
        ImmutableBudgetPolicyCollection policies,
        IRequestCostBoundPolicyResolver policyResolver,
        IRequestCostBoundCalculator calculator,
        IBudgetReservationStore reservationStore,
        IBudgetProviderRequestAuthorizationContext authorizationContext,
        IProviderRequestPolicyEvaluator providerPolicyEvaluator,
        TimeProvider timeProvider)
    {
        _policies = policies ?? throw new ArgumentNullException(nameof(policies));
        _policyResolver = policyResolver ?? throw new ArgumentNullException(nameof(policyResolver));
        _calculator = calculator ?? throw new ArgumentNullException(nameof(calculator));
        _reservationStore = reservationStore ?? throw new ArgumentNullException(nameof(reservationStore));
        _authorizationContext = authorizationContext ?? throw new ArgumentNullException(nameof(authorizationContext));
        _providerPolicyEvaluator = providerPolicyEvaluator ?? throw new ArgumentNullException(nameof(providerPolicyEvaluator));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public BudgetReservationResult Reserve(
        ProviderRequestAuthorization authorization,
        InputTokenBound inputBound,
        UsageExecutionContextSnapshot execution)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(inputBound);
        ArgumentNullException.ThrowIfNull(execution);

        _providerPolicyEvaluator.Validate(authorization);
        if (_authorizationContext.Current != authorization)
            throw new ProviderRequestRejectedException("Authorization does not match the active trusted request.");
        if (authorization.RequestOccurredAtUtc == default ||
            authorization.RequestOccurredAtUtc > authorization.IssuedAt)
            throw new ProviderRequestRejectedException("Original request occurrence is missing or inconsistent.");
        if (execution.ExecutionId is not Guid executionId || executionId == Guid.Empty ||
            executionId != authorization.ExecutionId || execution.AssignmentId != authorization.AssignmentId ||
            execution.AssignmentId == Guid.Empty)
            throw new ProviderRequestRejectedException("Trusted execution correlation does not match authorization.");
        if (!inputBound.IsVerified || inputBound.MaximumInputTokens is not > 0)
            throw new ProviderRequestRejectedException("A verified positive input-token maximum is required.");
        if (authorization.MaximumOutputTokens <= 0 || authorization.RequestId == Guid.Empty)
            throw new ProviderRequestRejectedException("Authorization limits or request identity are invalid.");
        if (!_policies.IdentityMapping.AgentToEmployee.ContainsKey(authorization.AgentName) ||
            !_policies.IdentityMapping.TryResolveEmployeeId(authorization.AgentName, out var employeeId))
            throw new ProviderRequestRejectedException("The authorized agent is not an exact registered financial identity.");

        var calculationTime = _timeProvider.GetUtcNow().ToUniversalTime();
        if (authorization.RequestOccurredAtUtc.ToUniversalTime() > calculationTime)
            throw new ProviderRequestRejectedException("Original request occurrence is in the future.");

        var organizationId = _policies.TrustedOrganizationId;
        var period = BudgetPeriod.FromUtc(calculationTime);
        var budgetPolicy = _policies.ResolveForAdmission(organizationId, period, calculationTime);
        var trustedBoundPolicy = _policyResolver.Resolve(new RequestCostBoundPolicyQuery(
            authorization.Provider,
            authorization.Model,
            authorization.ProcessingTier,
            "USD"));

        var calculationInput = new RequestCostBoundInput(
            RequestId: authorization.RequestId,
            Provider: authorization.Provider,
            Model: authorization.Model,
            RequestedProcessingTier: authorization.ProcessingTier,
            MaximumInputTokens: inputBound.MaximumInputTokens,
            MaximumOutputTokens: authorization.MaximumOutputTokens,
            MaximumAttempts: VerifiedMaximumAttempts,
            InputLimitVerified: true,
            OutputLimitVerified: true,
            AttemptLimitVerified: true,
            RequestedAt: calculationTime);

        var calculation = _calculator.Calculate(
            calculationInput,
            trustedBoundPolicy.CalculationPolicy);
        if (!IsValidCalculation(calculationInput, calculation, trustedBoundPolicy, inputBound))
            throw new ProviderRequestRejectedException("Trusted conservative monetary bound could not be established.");

        var policy = trustedBoundPolicy.CalculationPolicy;
        var monetaryBound = new MonetaryBoundProvenance(
            policy,
            calculationInput,
            calculation,
            inputBound,
            authorization.MaximumOutputTokens,
            VerifiedMaximumAttempts,
            trustedBoundPolicy.Coverage.PolicyEvidenceIdentity,
            trustedBoundPolicy.Coverage.CoverageEvidenceReference,
            calculation.MaximumTotalCost!.Value);
        var correlation = new PreDispatchCorrelation(
            authorization.RequestId,
            execution.ExecutionId,
            execution.AssignmentId,
            organizationId,
            employeeId,
            authorization.AgentName,
            authorization.Provider,
            authorization.Model,
            authorization.ProcessingTier,
            "Global",
            "USD",
            authorization.RequestOccurredAtUtc.ToUniversalTime(),
            calculationTime);
        var reservationRequest = new BudgetReservationRequest(
            correlation,
            period,
            budgetPolicy,
            monetaryBound,
            calculationTime);

        return _reservationStore.TryReserve(reservationRequest);
    }

    public bool BindAuthorizationToReservation(Guid requestId, BudgetReservationHandle owner) =>
        _authorizationContext.TryBindReservation(requestId, owner);

    public bool ConsumeAuthorization(Guid requestId, BudgetReservationHandle owner)
    {
        if (!_authorizationContext.TryConsume(requestId, owner, out var evidence) || evidence is null)
            return false;

        return _reservationStore.RecordAuthorizationConsumption(owner, evidence);
    }

    public DispatchAuthorizationResult AuthorizeFirstDispatch(BudgetReservationHandle owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var result = _authorizationContext.TryAuthorizeFirstDispatch(
            owner.RequestId,
            owner,
            () => _reservationStore.AuthorizeFirstDispatch(owner),
            out var dispatchResult);
        if (result && dispatchResult is not null)
            return dispatchResult;

        return new DispatchAuthorizationResult(
            DispatchDisposition.AuthorizationMismatch,
            owner.ReservationId,
            owner.RequestId,
            _timeProvider.GetUtcNow(),
            "Active reservation-bound authorization is unavailable.");
    }

    public BudgetOperationResult ReleaseConfirmedNoDispatch(
        BudgetReservationHandle owner,
        string evidenceReference) =>
        _reservationStore.ReleaseConfirmedNoDispatch(owner, evidenceReference);

    private static bool IsValidCalculation(
        RequestCostBoundInput input,
        RequestCostBoundResult result,
        TrustedRequestCostBoundPolicy trustedPolicy,
        InputTokenBound inputBound)
    {
        var policy = trustedPolicy.CalculationPolicy;
        if (!result.IsBounded || result.RequestId != input.RequestId ||
            result.PolicyId != policy.PolicyId || result.Currency != "USD" ||
            result.MaximumInputCost is not decimal inputCost || inputCost < 0m ||
            result.MaximumOutputCost is not decimal outputCost || outputCost < 0m ||
            result.MaximumAdditionalCost is not decimal additionalCost || additionalCost < 0m ||
            result.MaximumTotalCost is not decimal totalCost || totalCost <= 0m ||
            input.MaximumInputTokens != inputBound.MaximumInputTokens ||
            input.MaximumOutputTokens is not long outputTokens || outputTokens <= 0 ||
            outputTokens > policy.MaximumSupportedOutputTokens ||
            input.MaximumAttempts != VerifiedMaximumAttempts || !input.InputLimitVerified ||
            !input.OutputLimitVerified || !input.AttemptLimitVerified ||
            !policy.BillingCoverageVerified ||
            policy.EffectiveFrom.ToUniversalTime() > input.RequestedAt ||
            input.RequestedAt >= policy.ExpiresAt.ToUniversalTime() ||
            trustedPolicy.Coverage.ReviewedAtUtc.ToUniversalTime() > input.RequestedAt)
            return false;

        try
        {
            return checked(inputCost + outputCost + additionalCost) == totalCost;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
