using System.ComponentModel;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using RbzRateApi.Models;
using RbzRateApi.Services;

namespace RbzRateApi.Mcp;

public sealed record RateResult(
    string Pair, decimal Bid, decimal Ask, decimal Avg, DateTime RateDate, string Source, bool IsOfficial);

public sealed record ConversionResult(
    decimal Amount, string From, string To, decimal ConvertedAmount, decimal RateUsed,
    string Basis, DateTime RateDate, string Source, bool IsOfficial);

[McpServerToolType]
public sealed class RateTools(IRbzRateService rateService, ILogger<RateTools> logger)
{
    private const string OfficialSource = "Official Scraper";

    [McpServerTool(Name = "get_all_rates", ReadOnly = true)]
    [Description("Get all current Reserve Bank of Zimbabwe (RBZ) interbank exchange rates. " +
                 "X/ZWG is the ZWG price of 1 X; ZWG/ZAR is the ZAR price of 1 ZWG. " +
                 "If isOfficial is false, the rates are estimates from a backup source: tell the user.")]
    public async Task<List<RateResult>> GetAllRates(CancellationToken ct) =>
        (await LoadAsync(ct)).Values.OrderBy(r => r.Pair).Select(ToResult).ToList();

    [McpServerTool(Name = "get_rate", ReadOnly = true)]
    [Description("Get the current RBZ interbank bid, ask and average rate for one currency pair. " +
                 "If isOfficial is false, the rate is an estimate from a backup source: tell the user.")]
    public async Task<RateResult> GetRate(
        [Description("Currency pair, e.g. USD/ZWG, GBP/ZWG, EUR/ZWG, BWP/ZWG or ZWG/ZAR")] string pair,
        CancellationToken ct)
    {
        var rates = await LoadAsync(ct);
        var key = pair.Trim().Replace("-", "/").ToUpperInvariant();

        return rates.TryGetValue(key, out var rate)
            ? ToResult(rate)
            : throw new McpException($"Pair '{key}' not found. Available: {string.Join(", ", rates.Keys)}");
    }

    [McpServerTool(Name = "convert_currency", ReadOnly = true)]
    [Description("Convert an amount between ZWG, USD, GBP, EUR, BWP and ZAR at the average RBZ interbank rate. " +
                 "Use this instead of doing the arithmetic yourself. " +
                 "If isOfficial is false, the rate is an estimate from a backup source: tell the user.")]
    public async Task<ConversionResult> ConvertCurrency(
        [Description("Amount to convert, zero or more")] decimal amount,
        [Description("Currency code to convert from, e.g. USD")] string from,
        [Description("Currency code to convert to, e.g. ZWG")] string to,
        CancellationToken ct)
    {
        if (amount < 0) throw new McpException("Amount must be zero or more.");

        var rates = await LoadAsync(ct);
        from = from.Trim().ToUpperInvariant();
        to   = to.Trim().ToUpperInvariant();

        var (fromZwg, fromRate) = ZwgPerUnit(rates, from);
        var (toZwg, toRate)     = ZwgPerUnit(rates, to);

        // ZWG itself has no rate row; ZWG to ZWG falls back to any row for the date and source.
        var used = new[] { fromRate, toRate }.OfType<ExchangeRate>().DefaultIfEmpty(rates.Values.First()).ToList();

        try
        {
            return new ConversionResult(
                amount, from, to,
                Math.Round(amount * fromZwg / toZwg, 2, MidpointRounding.AwayFromZero),
                Math.Round(fromZwg / toZwg, 6),
                "Average (mid) rate; banks apply their own bid/ask",
                used.Min(r => r.RateDate),
                string.Join(", ", used.Select(r => r.Source).Distinct()),
                used.All(r => r.Source == OfficialSource));
        }
        catch (OverflowException)
        {
            throw new McpException("Amount is too large to convert.");
        }
    }

    private static (decimal Zwg, ExchangeRate? Rate) ZwgPerUnit(Dictionary<string, ExchangeRate> rates, string currency)
    {
        if (currency == "ZWG") return (1m, null);
        if (rates.TryGetValue($"{currency}/ZWG", out var direct) && direct.Avg > 0) return (direct.Avg, direct);
        if (rates.TryGetValue($"ZWG/{currency}", out var inverse) && inverse.Avg > 0) return (1m / inverse.Avg, inverse);

        throw new McpException($"No rate for '{currency}'. Available pairs: {string.Join(", ", rates.Keys)}");
    }

    private async Task<Dictionary<string, ExchangeRate>> LoadAsync(CancellationToken ct)
    {
        try
        {
            return await rateService.GetAllRatesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogError(ex, "MCP: failed to fetch rates");
            throw new McpException("Exchange rates are unavailable right now. Try again later.");
        }
    }

    private static RateResult ToResult(ExchangeRate r) =>
        new(r.Pair, r.Bid, r.Ask, r.Avg, r.RateDate, r.Source, r.Source == OfficialSource);
}
