using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using ZimraTaxTablesApi.Models;
using ZimraTaxTablesApi.Services;

namespace ZimraTaxTablesApi.Mcp;

public sealed record TaxTableResult(
    string Currency, int TaxYear, string Frequency, List<TaxBand> Bands,
    string Source, string Url, bool IsLive, bool LiveScrapeFailed, bool IsCurrentYear);

public sealed record PayeResult(
    decimal TaxableIncome, string Currency, string Frequency, int TaxYear,
    decimal BandRatePercent, decimal BandDeduct, decimal IncomeTax, decimal AidsLevy, decimal TotalPaye,
    decimal IncomeAfterPaye, string Assumptions, string Source, bool IsLive, bool LiveScrapeFailed, bool IsCurrentYear);

[McpServerToolType]
public sealed class TaxTools(IZimraScraperService scraperService)
{
    private const string LiveSource = "ZIMRA Live Scraper";
    private const int MaxLiveWaitSeconds = 10;
    private const decimal AidsLevyRate = 0.03m;

    [McpServerTool(Name = "get_tax_tables", ReadOnly = true)]
    [Description("Get the ZIMRA (Zimbabwe) PAYE tax bands for a currency and pay frequency. " +
                 "Tax = income * rate% - deduct, before the 3% AIDS levy. " +
                 "If isLive is false, the bands are built-in backup tables, not read from ZIMRA: tell the user. " +
                 "If isCurrentYear is false, say which year the tables are for.")]
    public async Task<TaxTableResult> GetTaxTables(
        [Description("USD or ZWG")] string currency,
        [Description("Daily, Weekly, Fortnightly, Monthly or Annual")] string frequency = "Monthly",
        CancellationToken ct = default)
    {
        var (doc, name, bands) = await LoadAsync(currency, frequency, ct);
        return new TaxTableResult(doc.Currency, doc.TaxYear, name, bands, doc.Source, doc.Url,
            doc.Source == LiveSource, scraperService.IsLastScrapeFailed, doc.TaxYear == DateTime.UtcNow.Year);
    }

    [McpServerTool(Name = "calculate_paye", ReadOnly = true)]
    [Description("Calculate Zimbabwean PAYE, including the 3% AIDS levy, on taxable income. " +
                 "Use this instead of doing the arithmetic yourself. " +
                 "If isLive is false, it used built-in backup tables, not ones read from ZIMRA: tell the user. " +
                 "If isCurrentYear is false, say which year the tables are for.")]
    public async Task<PayeResult> CalculatePaye(
        [Description("Taxable income for one pay period, after allowable deductions such as NSSA")] decimal taxableIncome,
        [Description("USD or ZWG")] string currency,
        [Description("Daily, Weekly, Fortnightly, Monthly or Annual")] string frequency = "Monthly",
        CancellationToken ct = default)
    {
        if (taxableIncome < 0) throw new McpException("Taxable income must be zero or more.");

        var (doc, name, bands) = await LoadAsync(currency, frequency, ct);

        // Match on the upper bound: published bands leave small gaps (e.g. 1200 then 1201).
        var band = bands.FirstOrDefault(b => b.To is null || taxableIncome <= b.To)
            ?? throw new McpException("The tax table has no band for this income.");

        // Rate is a percentage; dividing income first avoids overflow on very large values.
        var tax   = Round(Math.Max(0m, taxableIncome / 100m * band.Rate - band.Deduct));
        var levy  = Round(tax * AidsLevyRate);
        var total = tax + levy;

        return new PayeResult(
            taxableIncome, doc.Currency, name, doc.TaxYear, band.Rate, band.Deduct, tax, levy, total,
            taxableIncome - total,
            "Income is treated as already taxable: NSSA, pension, medical and other credits are not applied.",
            doc.Source, doc.Source == LiveSource, scraperService.IsLastScrapeFailed, doc.TaxYear == DateTime.UtcNow.Year);
    }

    private async Task<(TaxTableDocument Doc, string Frequency, List<TaxBand> Bands)> LoadAsync(
        string currency, string frequency, CancellationToken ct)
    {
        TaxTableDocument doc;
        try
        {
            doc = await scraperService.GetByCurrencyAsync(currency.Trim(), ct);

            // Just after startup the service returns backup tables while it loads the live ones
            var deadline = DateTime.UtcNow.AddSeconds(MaxLiveWaitSeconds);
            while (doc.Source != LiveSource && !scraperService.IsLastScrapeFailed && DateTime.UtcNow < deadline)
            {
                await Task.Delay(250, ct);
                doc = await scraperService.GetByCurrencyAsync(currency.Trim(), ct);
            }
        }
        catch (KeyNotFoundException)
        {
            throw new McpException($"No tax tables for '{currency}'. Use USD or ZWG.");
        }

        // Tables restored from the disk cache lose their case-insensitive comparer.
        var match = doc.Frequencies.FirstOrDefault(
            f => string.Equals(f.Key, frequency.Trim(), StringComparison.OrdinalIgnoreCase));

        return match.Value is { Count: > 0 }
            ? (doc, match.Key, match.Value)
            : throw new McpException($"No '{frequency}' table. Available: {string.Join(", ", doc.Frequencies.Keys)}");
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
