using System.Globalization;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using RbzRateApi.Models;

namespace RbzRateApi.Services;

public sealed class RbzRateService : IRbzRateService
{
   

    private const string RbzUrl      = "https://www.rbz.co.zw/";
    private const int    CacheMinutes = 60;   // RBZ updates once per business day

    
    private static readonly Regex RateRegex = new(
        @"(?<pair>[A-Z]{3}/[A-Z]{3})\s+(?<bid>\d+\.\d+)\s+(?<ask>\d+\.\d+)\s+(?<avg>\d+\.\d+)",
        RegexOptions.Compiled
    );

    
    private static readonly Regex DateRegex = new(
        @"EXCHANGE RATES\s+(\d{2}-\d{2}-\d{4})",
        RegexOptions.Compiled | RegexOptions.IgnoreCase
    );

    // ── State ─────────────────────────────────────────────────────────────────

    private readonly HttpClient          _http;
    private readonly ILogger<RbzRateService> _logger;
    private readonly SemaphoreSlim       _lock = new(1, 1);

    private Dictionary<string, ExchangeRate>? _cache;
    private DateTime                           _cacheExpiry = DateTime.MinValue;

    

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

            _logger.LogInformation("Fetching fresh rates from {Url}", RbzUrl);
            Dictionary<string, ExchangeRate> rates;
            try
            {
                var html  = await FetchHtmlAsync(ct);
                rates = ParseRates(html);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to scrape RBZ page. Attempting fallback to exchange-rate API.");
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

    private async Task<string> FetchHtmlAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, RbzUrl);

        // RBZ returns 403 for the default HttpClient user-agent.
        request.Headers.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        request.Headers.TryAddWithoutValidation("Accept",          "text/html,application/xhtml+xml,*/*");
        request.Headers.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");

        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    private static Dictionary<string, ExchangeRate> ParseRates(string html)
    {
        var rates = new Dictionary<string, ExchangeRate>(StringComparer.OrdinalIgnoreCase);

        // Parse rate date from page text
        var dateMatch = DateRegex.Match(html);
        var rateDate  = dateMatch.Success
            ? DateTime.ParseExact(dateMatch.Groups[1].Value, "dd-MM-yyyy", CultureInfo.InvariantCulture)
            : DateTime.UtcNow.Date;

        // HtmlAgilityPack: strip tags to get clean whitespace-delimited text
        var doc  = new HtmlDocument();
        doc.LoadHtml(html);
        var text = doc.DocumentNode.InnerText;

        var fetchedAt = DateTime.UtcNow;

        foreach (Match m in RateRegex.Matches(text))
        {
            var pair = m.Groups["pair"].Value.ToUpperInvariant();

            // Avoid duplicates (regex may match same row twice in messy HTML)
            if (rates.ContainsKey(pair)) continue;

            rates[pair] = new ExchangeRate
            {
                Pair      = pair,
                Bid       = decimal.Parse(m.Groups["bid"].Value, CultureInfo.InvariantCulture),
                Ask       = decimal.Parse(m.Groups["ask"].Value, CultureInfo.InvariantCulture),
                Avg       = decimal.Parse(m.Groups["avg"].Value, CultureInfo.InvariantCulture),
                RateDate  = rateDate,
                FetchedAt = fetchedAt,
                Source    = "Official Scraper",
            };
        }

        if (rates.Count == 0)
            throw new InvalidOperationException(
                "No exchange rates parsed from RBZ response. " +
                "The page structure may have changed.");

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
