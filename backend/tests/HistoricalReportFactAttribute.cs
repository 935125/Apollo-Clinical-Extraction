namespace Apollo.Backend.Tests;

public sealed class HistoricalReportFactAttribute : FactAttribute
{
    public HistoricalReportFactAttribute()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable("APOLLO_HISTORICAL_FOUNDRY_REPORT")))
            Skip = "Optional archived response requires APOLLO_HISTORICAL_FOUNDRY_REPORT; no external model junction is used.";
    }
}

public sealed class HistoricalLedgerFactAttribute : FactAttribute
{
    public HistoricalLedgerFactAttribute()
    {
        if (!File.Exists(Environment.GetEnvironmentVariable("APOLLO_HISTORICAL_FOUNDRY_LEDGER")))
            Skip = "Optional archived ledger requires APOLLO_HISTORICAL_FOUNDRY_LEDGER; current schema uses self-contained fixtures.";
    }
}
