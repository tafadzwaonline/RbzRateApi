using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using RbzRateApi.Models;
using UglyToad.PdfPig;

namespace RbzRateApi.Services;

public sealed class RbzRateService : IRbzRateService
{
    private const int CacheMinutes = 60;   // RBZ updates once per business day

    // ── State ─────────────────────────────────────────────────────────────────

    private readonly HttpClient          _http;
    private readonly ILogger<RbzRateService> _logger;
    private static readonly SemaphoreSlim _lock = new(1, 1);

    private static Dictionary<string, ExchangeRate>? _cache;
    private static DateTime                           _cacheExpiry = DateTime.MinValue;

    public RbzRateService(HttpClient http, ILogger<RbzRateService> logger)
    {
        _http   = http;
        _logger = logger;
    }

    public async Task<ExchangeRate> GetUsdZwgAsync(CancellationToken ct = default)
    {
        var all = await GetAllRatesAsync(ct);

        return all.TryGetValue("USD/ZWG", out var rate)
            ? rate
            : throw new KeyNotFoundException("USD/ZWG rate not found in RBZ response.");
    }

    public async Task<Dictionary<string, ExchangeRate>> GetAllRatesAsync(CancellationToken ct = default)
    {
        if (_cache is not null && DateTime.UtcNow < _cacheExpiry)
        {
            _logger.LogDebug("Returning cached RBZ rates (expires {Expiry:HH:mm:ss})", _cacheExpiry);
            return _cache;
        }

        await _lock.WaitAsync(ct);
        try
        {
            // Double-check after acquiring lock
            if (_cache is not null && DateTime.UtcNow < _cacheExpiry)
                return _cache;

            _logger.LogInformation("Attempting to fetch rates from daily RBZ PDF publications.");

            Dictionary<string, ExchangeRate>? rates = null;
            Exception? lastException = null;

            // Zimbabwe is in Central Africa Time (UTC+2)
            var todayZim = DateTime.UtcNow.AddHours(2).Date;

            // Loop backwards up to 5 days to find the most recent published rates PDF (handles weekends, holidays, publishing delays)
            for (int i = 0; i < 5; i++)
            {
                var targetDate = todayZim.AddDays(-i);
                try
                {
                    rates = await FetchRatesFromPdfAsync(targetDate, ct);
                    if (rates is not null && rates.Count > 0)
                    {
                        _logger.LogInformation("Successfully fetched and parsed rates for date {Date:yyyy-MM-dd} from PDF.", targetDate);
                        break;
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to retrieve or parse rates from PDF for date {Date:yyyy-MM-dd}", targetDate);
                    lastException = ex;
                }
            }

            // Fallback if no PDF rates could be fetched/parsed
            if (rates is null || rates.Count == 0)
            {
                _logger.LogWarning(lastException, "Failed to scrape PDF rates for any recent date. Attempting fallback to exchange-rate API.");
                rates = await FetchRatesFromFallbackApiAsync(ct);
            }

            _cache       = rates;
            _cacheExpiry = DateTime.UtcNow.AddMinutes(CacheMinutes);

            _logger.LogInformation("Cached {Count} rate(s). Next refresh at {Expiry:HH:mm:ss} UTC",
                rates.Count, _cacheExpiry);

            return _cache;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void InvalidateCache()
    {
        _cache       = null;
        _cacheExpiry = DateTime.MinValue;
        _logger.LogInformation("RBZ rate cache invalidated.");
    }

    // ── Private helpers ───────────────────────────────────────────────────────

    private async Task<Dictionary<string, ExchangeRate>> FetchRatesFromPdfAsync(DateTime date, CancellationToken ct)
    {
        var year = date.Year.ToString();
        var monthName = date.ToString("MMMM", CultureInfo.InvariantCulture); // e.g. "June"
        var day = date.Day.ToString(); // Day number without leading zero, e.g. "23"
        var monthNameUpper = monthName.ToUpperInvariant();

        // Predictable URL structure for daily exchange rates PDF
        var pdfUrl = $"https://www.rbz.co.zw/documents/Exchange_Rates/{year}/{monthName}/RATES_{day}_{monthNameUpper}_{year}.pdf";

        _logger.LogDebug("Downloading rates PDF from {Url}", pdfUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, pdfUrl);
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");

        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();

        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        using var stream = new MemoryStream(bytes);
        using var document = PdfDocument.Open(stream);
        if (document.NumberOfPages == 0)
        {
            throw new InvalidOperationException("The downloaded PDF contains no pages.");
        }

        var page = document.GetPage(1);
        var text = page.Text;

        return ParseRatesFromPdfText(text, date);
    }

    private Dictionary<string, ExchangeRate> ParseRatesFromPdfText(string text, DateTime rateDate)
    {
        var rates = new Dictionary<string, ExchangeRate>(StringComparer.OrdinalIgnoreCase);

        // Regex matches currency pair + optional formatting, then a large space gap (>= 5 spaces) followed by 3 contiguous 4-decimal values
        var regex = new Regex(
            @"(?<currency>USD|ZAR|GBP|EUR|BWP)[^\n]*?\s{5,}(?<bid>\d+\.\d{4})(?<ask>\d+\.\d{4})(?<avg>\d+\.\d{4})",
            RegexOptions.Compiled
        );

        var matches = regex.Matches(text);
        var fetchedAt = DateTime.UtcNow;

        foreach (Match m in matches)
        {
            var currency = m.Groups["currency"].Value.ToUpperInvariant();
            var bid = decimal.Parse(m.Groups["bid"].Value, CultureInfo.InvariantCulture);
            var ask = decimal.Parse(m.Groups["ask"].Value, CultureInfo.InvariantCulture);
            var avg = decimal.Parse(m.Groups["avg"].Value, CultureInfo.InvariantCulture);

            string pair;
            switch (currency)
            {
                case "USD":
                    pair = "USD/ZWG";
                    break;
                case "GBP":
                    pair = "GBP/ZWG";
                    break;
                case "EUR":
                    pair = "EUR/ZWG";
                    break;
                case "BWP":
                    pair = "BWP/ZWG";
                    break;
                case "ZAR":
                    // Table rates are ZWG/ZAR (ZAR per ZWG)
                    pair = "ZWG/ZAR";
                    break;
                default:
                    continue;
            }

            if (rates.ContainsKey(pair)) continue;

            rates[pair] = new ExchangeRate
            {
                Pair      = pair,
                Bid       = bid,
                Ask       = ask,
                Avg       = avg,
                RateDate  = rateDate,
                FetchedAt = fetchedAt,
                Source    = "Official Scraper"
            };
        }

        if (rates.Count == 0)
        {
            throw new InvalidOperationException("No currency rates were parsed from the PDF text. The layout format might have changed.");
        }

        return rates;
    }

    private async Task<Dictionary<string, ExchangeRate>> FetchRatesFromFallbackApiAsync(CancellationToken ct)
    {
        const string FallbackUrl = "https://open.er-api.com/v6/latest/USD";
        _logger.LogInformation("Fetching rates from fallback API: {Url}", FallbackUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, FallbackUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", "RbzRateApi/1.0");

        var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadFromJsonAsync<ExchangeRateApiResult>(cancellationToken: ct);
        if (json?.rates is null || !json.rates.TryGetValue("ZWG", out var usdZwgVal))
        {
            throw new InvalidOperationException("Failed to retrieve ZWG exchange rate from fallback API.");
        }

        var rates = new Dictionary<string, ExchangeRate>(StringComparer.OrdinalIgnoreCase);
        var rateDate = json.time_last_update_utc != null 
            ? DateTime.Parse(json.time_last_update_utc, CultureInfo.InvariantCulture)
            : DateTime.UtcNow.Date;
        var fetchedAt = DateTime.UtcNow;

        decimal usdZwg = (decimal)usdZwgVal;

        // USD/ZWG
        AddFallbackRate(rates, "USD/ZWG", usdZwg, rateDate, fetchedAt);

        // GBP/ZWG
        if (json.rates.TryGetValue("GBP", out var gbpVal) && gbpVal > 0)
        {
            AddFallbackRate(rates, "GBP/ZWG", usdZwg / (decimal)gbpVal, rateDate, fetchedAt);
        }

        // EUR/ZWG
        if (json.rates.TryGetValue("EUR", out var eurVal) && eurVal > 0)
        {
            AddFallbackRate(rates, "EUR/ZWG", usdZwg / (decimal)eurVal, rateDate, fetchedAt);
        }

        // ZWG/ZAR
        if (json.rates.TryGetValue("ZAR", out var zarVal) && zarVal > 0)
        {
            AddFallbackRate(rates, "ZWG/ZAR", (decimal)zarVal / usdZwg, rateDate, fetchedAt);
        }

        // BWP/ZWG
        if (json.rates.TryGetValue("BWP", out var bwpVal) && bwpVal > 0)
        {
            AddFallbackRate(rates, "BWP/ZWG", usdZwg / (decimal)bwpVal, rateDate, fetchedAt);
        }

        return rates;
    }

    private static void AddFallbackRate(
        Dictionary<string, ExchangeRate> rates,
        string pair,
        decimal avg,
        DateTime rateDate,
        DateTime fetchedAt)
    {
        decimal spread = avg * 0.025m;
        rates[pair] = new ExchangeRate
        {
            Pair      = pair,
            Bid       = Math.Round(avg - spread, 4),
            Ask       = Math.Round(avg + spread, 4),
            Avg       = Math.Round(avg, 4),
            RateDate  = rateDate,
            FetchedAt = fetchedAt,
            Source    = "Fallback API"
        };
    }

    private sealed class ExchangeRateApiResult
    {
        public string? result { get; set; }
        public string? time_last_update_utc { get; set; }
        public Dictionary<string, double>? rates { get; set; }
    }
}
