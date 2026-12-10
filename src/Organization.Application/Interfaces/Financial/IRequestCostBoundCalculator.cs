using Organization.Contracts.Financial;

namespace Organization.Application.Interfaces.Financial;

public interface IRequestCostBoundCalculator
{
    RequestCostBoundResult Calculate(
        RequestCostBoundInput input,
        RequestCostBoundPolicy? policy);
}