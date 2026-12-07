using Microsoft.Extensions.AI;

namespace Agents.Runtime.Middleware;

public sealed class StreamingUsageAccumulator(
    StreamingUsageAggregationMode mode)
{
    private int _reports;

    private UsageDetails? _usage;

    public bool IsAmbiguous { get; private set; }

    public UsageDetails? Usage =>
        IsAmbiguous ? null : _usage;

    public void Add(UsageDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);

        _reports++;

        switch (mode)
        {
            case StreamingUsageAggregationMode.Incremental:

                _usage ??= new UsageDetails();
                _usage.Add(details);

                break;

            case StreamingUsageAggregationMode.Cumulative:

                _usage = new UsageDetails();
                _usage.Add(details);

                break;

            case StreamingUsageAggregationMode.SingleReportOnly:

                if (_reports > 1)
                {
                    IsAmbiguous = true;
                    _usage = null;
                }
                else
                {
                    _usage = new UsageDetails();
                    _usage.Add(details);
                }

                break;

            default:

                throw new ArgumentOutOfRangeException(
                    nameof(mode));
        }
    }
}