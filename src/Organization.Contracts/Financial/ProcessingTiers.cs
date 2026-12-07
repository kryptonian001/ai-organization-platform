namespace Organization.Contracts.Financial;

public static class ProcessingTiers
{
    public const string Standard = "Standard";
    public const string Fast = "Fast";

    public static bool IsSupported(string? value)
    {
        return value is Standard or Fast;
    }
}