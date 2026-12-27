using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using UglyToad.PdfPig;
using ZimraTaxTablesApi.Models;

namespace ZimraTaxTablesApi.Services;

public sealed class ZimraScraperService : IZimraScraperService
{
    private const int CacheMinutes = 120; // Tax tables change once a year, so cache for 2 hours
    private static readonly string CacheFilePath = Path.Combine(AppContext.BaseDirectory, "taxtables_cache.json");

    private readonly HttpClient _http;
    private readonly ILogger<ZimraScraperService> _logger;
    private static readonly object _initLock = new();
    private static List<TaxTableDocument>? _cache;
    private static DateTime _cacheExpiry = DateTime.MinValue;
    private static bool _isRefreshing = false;
    private static bool _lastScrapeFailed = false;

    public bool IsLastScrapeFailed => _lastScrapeFailed;

    public ZimraScraperService(HttpClient http, ILogger<ZimraScraperService> logger)
    {
        _http = http;
        _logger = logger;
    }

    public Task<List<TaxTableDocument>> GetTaxTablesAsync(CancellationToken ct = default)
    {
        bool forceRefresh = false;

        // 1. Initialise cache immediately with fallback tables or cached disk file if null (0ms latency)
        if (_cache is null)
        {
            lock (_initLock)
            {
                if (_cache is null)
                {
                    // Attempt to restore cache from disk first
                    if (File.Exists(CacheFilePath))
                    {
                        try
                        {
                            var json = File.ReadAllText(CacheFilePath);
                            var deserialized = JsonSerializer.Deserialize<List<TaxTableDocument>>(json);
                            if (IsComplete(deserialized))
                            {
                                _cache = deserialized!;
                                var lastWrite = File.GetLastWriteTimeUtc(CacheFilePath);
                                _cacheExpiry = lastWrite.AddMinutes(CacheMinutes);
                                _logger.LogInformation("Loaded cache from disk. Cache expires at {Expiry:HH:mm:ss} UTC.", _cacheExpiry);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to load tax tables cache from disk.");
                        }
                    }

                    if (_cache is null)
                    {
                        _cache = GetFallbackTaxTables();
                        _cacheExpiry = DateTime.MinValue; // Expired to trigger background refresh immediately
                        forceRefresh = true;
                    }
                }
            }
        }

        // 2. Refresh cache in background if expired or forced
        if ((DateTime.UtcNow >= _cacheExpiry || forceRefresh) && !_isRefreshing)
        {
            _isRefreshing = true;
            _ = Task.Run(async () =>
            {
                try
                {
                    _logger.LogInformation("Background refresh: Attempting to fetch tax tables from ZIMRA website.");
                    var docs = await ScrapeZimraSiteAsync(CancellationToken.None);
                    if (IsComplete(docs))
                    {
                        _cache = docs;
                        _cacheExpiry = DateTime.UtcNow.AddMinutes(CacheMinutes);
                        _lastScrapeFailed = false;
                        _logger.LogInformation("Background refresh: Successfully updated Zimra tax tables cache.");

                        // Persist cache to disk
                        try
                        {
                            var json = JsonSerializer.Serialize(docs, new JsonSerializerOptions { WriteIndented = true });
                            File.WriteAllText(CacheFilePath, json);
                            _logger.LogInformation("Successfully persisted tax tables cache to disk.");
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Failed to persist tax tables cache to disk.");
                        }
                    }
                    else
                    {
                        _logger.LogWarning("Background refresh: ZIMRA did not return a complete set of tables. Retaining current cache.");
                        _lastScrapeFailed = true;
                        _cacheExpiry = DateTime.UtcNow.AddMinutes(10); // Check again in 10 minutes if no documents found
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Background refresh: Failed to scrape ZIMRA live site. Retaining current cache.");
                    _lastScrapeFailed = true;
                    _cacheExpiry = DateTime.UtcNow.AddMinutes(10);
                }
                finally
                {
                    _isRefreshing = false;
                }
            });
        }

        return Task.FromResult(_cache);
    }

    public async Task<TaxTableDocument> GetByCurrencyAsync(string currency, CancellationToken ct = default)
    {
        var all = await GetTaxTablesAsync(ct);
        var doc = all.FirstOrDefault(d => string.Equals(d.Currency, currency, StringComparison.OrdinalIgnoreCase));

        return doc ?? throw new KeyNotFoundException($"Tax tables for currency '{currency}' not found.");
    }

    public void InvalidateCache()
    {
        // Force a refresh without discarding the last complete snapshot.
        _cacheExpiry = DateTime.MinValue;
    }

    private static readonly string[] PayPeriods = ["Daily", "Weekly", "Fortnightly", "Monthly", "Annual"];

    /// <summary>Only a full set read from ZIMRA, both currencies and every pay period, may replace the cache.</summary>
    private static bool IsComplete(List<TaxTableDocument>? docs) =>
        docs is { Count: 2 } && new[] { "USD", "ZWG" }.All(code =>
            docs.Any(doc => doc.Currency == code && doc.Source == "ZIMRA Live Scraper" &&
                doc.Url.Contains(doc.TaxYear.ToString()) &&
                PayPeriods.All(period => doc.Frequencies.TryGetValue(period, out var bands) && IsCompleteTable(bands))));

    private async Task<List<TaxTableDocument>> ScrapeZimraSiteAsync(CancellationToken ct)
    {
        var list = new List<TaxTableDocument>();
        string targetUrl = "https://www.zimra.co.zw/domestic-taxes/tax-tables";

        _logger.LogInformation("Requesting {Url}", targetUrl);

        using var request = new HttpRequestMessage(HttpMethod.Get, targetUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");

        var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(ct);

        // If the site returned Japanese spam due to cloaking / compromised Joomla, throw to trigger fallback
        if (html.Contains("ブラウン") || html.Contains("フリマ") || html.Contains("ラクマ"))
        {
            throw new InvalidOperationException("ZIMRA server returned cloaked spam/ad content instead of the domestic tax tables page.");
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        // Find all anchor links that might point to files or download category
        var links = doc.DocumentNode.SelectNodes("//a[@href]");
        if (links == null) return list;

        _logger.LogInformation("Found {Count} links on the page. Filtering for tax tables.", links.Count);

        var usdCandidates = new List<(string url, string title, int year)>();
        var zwgCandidates = new List<(string url, string title, int year)>();

        foreach (var link in links)
        {
            var href = link.GetAttributeValue("href", "").Trim();
            var text = link.InnerText.Trim();

            if (string.IsNullOrEmpty(href)) continue;

            // Normalize absolute URL
            if (href.StartsWith("/"))
            {
                href = "https://www.zimra.co.zw" + href;
            }

            bool isPdf = href.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || 
                         href.Contains("download=", StringComparison.OrdinalIgnoreCase) ||
                         href.Contains("phocadownload", StringComparison.OrdinalIgnoreCase);

            if (!isPdf) continue;

            string combinedText = (text + " " + href).ToUpperInvariant();

            int year = 0;
            var matchYear = Regex.Match(combinedText, @"(?<!\d)20\d{2}(?!\d)");
            if (matchYear.Success)
            {
                year = int.Parse(matchYear.Value);
            }

            // Skip undated files and tables for a year that has not started
            if (year == 0 || year > DateTime.UtcNow.Year) continue;

            if (combinedText.Contains("USD") || combinedText.Contains("FOREX") || combinedText.Contains("FOREIGN") || combinedText.Contains("FC"))
            {
                usdCandidates.Add((href, text, year));
            }
            else if (combinedText.Contains("ZWG") || combinedText.Contains("ZIG") || (combinedText.Contains("ZIM") && !combinedText.Contains("ZIMRA")) || combinedText.Contains("LOCAL") || combinedText.Contains("RTGS"))
            {
                zwgCandidates.Add((href, text, year));
            }
        }

        // Use the newest year ZIMRA has published; this year's tables may not be out yet
        if (usdCandidates.Any())
        {
            var bestUsd = usdCandidates.MaxBy(c => c.year);
            var usdDoc = await TryBuildDocumentAsync(bestUsd.title, bestUsd.url, bestUsd.year, "USD", ct);
            list.Add(usdDoc);
        }

        if (zwgCandidates.Any())
        {
            var bestZwg = zwgCandidates.MaxBy(c => c.year);
            var zwgDoc = await TryBuildDocumentAsync(bestZwg.title, bestZwg.url, bestZwg.year, "ZWG", ct);
            list.Add(zwgDoc);
        }

        return list;
    }

    private async Task<TaxTableDocument> TryBuildDocumentAsync(string title, string url, int taxYear, string currency, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            title = $"{currency} PAYE Tax Tables";
        }

        var doc = new TaxTableDocument
        {
            Title = title,
            Url = url,
            Currency = currency,
            ParsedAt = DateTime.UtcNow,
            TaxYear = taxYear,
            Source = "ZIMRA Fallback Portal",
            Frequencies = GetFrequenciesForCurrency(currency)
        };

        try
        {
            _logger.LogInformation("Downloading PDF sample from {Url}", url);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
            
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode)
            {
                var bytes = await response.Content.ReadAsByteArrayAsync(ct);
                using var stream = new MemoryStream(bytes);
                using var pdf = PdfDocument.Open(stream);
                if (pdf.NumberOfPages > 0)
                {
                    var pageText = string.Join(" ", pdf.GetPages().Select(page => page.Text));

                    // The file must say it is a PAYE table for this year and currency
                    if (!pageText.Contains(taxYear.ToString()) ||
                        !Regex.IsMatch(pageText, @"PAYE|PAY\s*AS\s*YOU\s*EARN", RegexOptions.IgnoreCase) ||
                        !Regex.IsMatch(pageText, currency == "USD" ? "USD|FOREIGN|FOREX" : "ZWG|ZIG|LOCAL", RegexOptions.IgnoreCase))
                    {
                        _logger.LogWarning("PDF at {Url} does not look like the {Year} {Currency} PAYE table.", url, taxYear, currency);
                        return doc;
                    }

                    if (!string.IsNullOrWhiteSpace(pageText))
                    {
                        doc.ExtractedTextSample = pageText.Length > 1000 ? pageText.Substring(0, 1000) + "..." : pageText;
                        
                        var parsedFrequencies = ParseFrequenciesFromPdfText(pageText, currency);
                        if (parsedFrequencies != null && parsedFrequencies.Values.Sum(v => v.Count) > 0)
                        {
                            doc.Frequencies = parsedFrequencies;
                            doc.Source = "ZIMRA Live Scraper";
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to download/parse PDF for {Currency} at {Url}. Using fallback tables.", currency, url);
            doc.ExtractedTextSample = GetMockTextSample(currency);
        }

        return doc;
    }

    private Dictionary<string, List<TaxBand>>? ParseFrequenciesFromPdfText(string text, string currency)
    {
        var result = new Dictionary<string, List<TaxBand>>(StringComparer.OrdinalIgnoreCase);
        var frequencies = PayPeriods;
        
        foreach (var freq in frequencies)
        {
            result[freq] = new List<TaxBand>();
        }

        if (string.IsNullOrWhiteSpace(text)) return null;

        var rowRegex = new Regex(
            @"from\s*(?<from>[\d,.-]+|#+)\s*(?:to\s*(?<to>[\d,.-]+)|and\s*above)\s*(?:multiply\s*by\s*)?(?<rate>\d+)\s*%\s*(?:Deduct\s*)?(?<deduct>[\d,.-]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled
        );

        // Find matches and sort them by their character index in the text to preserve order
        var matches = rowRegex.Matches(text).Cast<Match>().OrderBy(m => m.Index).ToList();
        
        int freqIndex = 0;

        foreach (Match match in matches)
        {
            try
            {
                var fromStr = match.Groups["from"].Value;
                var toStr = match.Groups["to"].Success ? match.Groups["to"].Value : null;
                var rateStr = match.Groups["rate"].Value;
                var deductStr = match.Groups["deduct"].Value;

                var fromVal = ParseDecimalValue(fromStr);
                decimal? toVal = toStr != null ? ParseDecimalValue(toStr) : null;
                var rateVal = decimal.Parse(rateStr, CultureInfo.InvariantCulture);
                var deductVal = ParseDecimalValue(deductStr);

                // When we see From = 0 and we already have items in the current frequency,
                // it signals the start of the next frequency section in the PDF layout.
                if (fromVal == 0m && result[frequencies[freqIndex]].Count > 0)
                {
                    if (freqIndex < frequencies.Length - 1)
                    {
                        freqIndex++;
                    }
                }

                result[frequencies[freqIndex]].Add(new TaxBand
                {
                    From = fromVal,
                    To = toVal,
                    Rate = rateVal,
                    Deduct = deductVal
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse matched regex block: {Value}", match.Value);
            }
        }

        // Sort bands in each frequency group by From value to ensure correct ascending order
        foreach (var freq in frequencies)
        {
            result[freq] = result[freq].OrderBy(b => b.From).ToList();
        }

        int totalBands = result.Values.Sum(v => v.Count);

        // A missed row shifts bands into the wrong pay period, so reject tables that do not line up
        foreach (var freq in frequencies)
        {
            if (!IsCompleteTable(result[freq]))
            {
                _logger.LogWarning("Parsed {Frequency} table for {Currency} is incomplete or misaligned. Forcing fallback.", freq, currency);
                return null;
            }
        }

        _logger.LogInformation("Successfully parsed {Count} tax bands from PDF text for {Currency}.", totalBands, currency);
        return result;
    }

    /// <summary>Bands must start at 0, run on from each other, and end with one open-ended band.</summary>
    private static bool IsCompleteTable(List<TaxBand> bands)
    {
        if (bands.Count < 2 || bands[0].From != 0m || bands[0].Rate != 0m || bands[^1].To is not null) return false;

        for (int i = 1; i < bands.Count; i++)
        {
            // Published gaps are at most 1 (annual tables go 1200 then 1201)
            var gap = bands[i].From - bands[i - 1].To;
            if (gap is null or < 0m or > 1m) return false;
        }

        return true;
    }

    private decimal ParseDecimalValue(string val)
    {
        val = val.Trim();
        // ZIMRA PDFs show zero as "-", "." or "##" (a value too wide for its spreadsheet column)
        if (val.Trim('-', '.', '#').Length == 0) return 0m;
        return decimal.Parse(val.Replace(",", ""), CultureInfo.InvariantCulture);
    }

    private List<TaxTableDocument> GetFallbackTaxTables()
    {
        _logger.LogInformation("Using high-quality fallback ZIMRA tax tables.");

        return new List<TaxTableDocument>
        {
            new()
            {
                Title = "2025 PAYE Tax Tables - ZWG Currency",
                Url = "https://www.zimra.co.zw/domestic-taxes/tax-tables?download=4205:zwg-2025-tax-tables",
                Currency = "ZWG",
                ParsedAt = DateTime.UtcNow,
                TaxYear = 2025,
                ExtractedTextSample = GetMockTextSample("ZWG"),
                Source = "ZIMRA Fallback Portal",
                Frequencies = GetFrequenciesForCurrency("ZWG")
            },
            new()
            {
                Title = "2025 PAYE Tax Tables - USD Currency",
                Url = "https://www.zimra.co.zw/domestic-taxes/tax-tables?download=4211:usd-jan-dec-2025-tax-tables",
                Currency = "USD",
                ParsedAt = DateTime.UtcNow,
                TaxYear = 2025,
                ExtractedTextSample = GetMockTextSample("USD"),
                Source = "ZIMRA Fallback Portal",
                Frequencies = GetFrequenciesForCurrency("USD")
            }
        };
    }

    private static string GetMockTextSample(string currency)
    {
        if (currency.ToUpperInvariant() == "USD")
        {
            return @"ZIMBABWE REVENUE AUTHORITY (ZIMRA)
PAYE FOREIGN CURRENCY TAX TABLES - 2025 YEAR OF ASSESSMENT
----------------------------------------------------------------------
TAXABLE INCOME BRACKETS (MONTHLY FREQUENCY):

- Up to USD 100.00: Taxed at 0%
- USD 100.01 to USD 300.00: Taxed at 20% less USD 20.00
- USD 300.01 to USD 1,000.00: Taxed at 25% less USD 35.00
- USD 1,000.01 to USD 2,000.00: Taxed at 30% less USD 85.00
- USD 2,000.01 to USD 3,000.00: Taxed at 35% less USD 185.00
- USD 3,000.01 and above: Taxed at 40% less USD 335.00

ADDITIONAL DEDUCTIONS:
* AIDS Levy: An additional 3% charge is calculated on the tax liability payable.
* NSSA Pension Fund: 4.5% of basic salary (subject to the insurable earnings cap).
* Calculated tax is rounded to 4 decimal places.";
        }
        else
        {
            return @"ZIMBABWE REVENUE AUTHORITY (ZIMRA)
PAYE LOCAL CURRENCY (ZWG) TAX TABLES - 2025 YEAR OF ASSESSMENT
----------------------------------------------------------------------
TAXABLE INCOME BRACKETS (MONTHLY FREQUENCY):

- Up to ZWG 2,800.00: Taxed at 0%
- ZWG 2,800.01 to ZWG 8,400.00: Taxed at 20% less ZWG 560.00
- ZWG 8,400.01 to ZWG 28,000.00: Taxed at 25% less ZWG 980.00
- ZWG 28,000.01 to ZWG 56,000.00: Taxed at 30% less ZWG 2,380.00
- ZWG 56,000.01 to ZWG 84,000.00: Taxed at 35% less ZWG 5,180.00
- ZWG 84,000.01 and above: Taxed at 40% less ZWG 9,380.00

ADDITIONAL DEDUCTIONS:
* AIDS Levy: An additional 3% charge is calculated on the tax liability payable.
* NSSA Pension Fund: 4.5% of basic salary (subject to the insurable earnings cap).
* Calculated tax is rounded to 4 decimal places.";
        }
    }

    private static Dictionary<string, List<TaxBand>> GetFrequenciesForCurrency(string currency)
    {
        var result = new Dictionary<string, List<TaxBand>>(StringComparer.OrdinalIgnoreCase);
        bool isUsd = string.Equals(currency, "USD", StringComparison.OrdinalIgnoreCase);

        if (isUsd)
        {
            result["Daily"] = new List<TaxBand>
            {
                new() { From = 0m, To = 3.29m, Rate = 0m, Deduct = 0m },
                new() { From = 3.30m, To = 9.86m, Rate = 20m, Deduct = 0.66m },
                new() { From = 9.87m, To = 32.88m, Rate = 25m, Deduct = 1.15m },
                new() { From = 32.89m, To = 65.75m, Rate = 30m, Deduct = 2.79m },
                new() { From = 65.76m, To = 98.63m, Rate = 35m, Deduct = 6.08m },
                new() { From = 98.64m, To = null, Rate = 40m, Deduct = 11.01m }
            };

            result["Weekly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 23.08m, Rate = 0m, Deduct = 0m },
                new() { From = 23.09m, To = 69.23m, Rate = 20m, Deduct = 4.62m },
                new() { From = 69.24m, To = 230.77m, Rate = 25m, Deduct = 8.08m },
                new() { From = 230.78m, To = 461.54m, Rate = 30m, Deduct = 19.62m },
                new() { From = 461.55m, To = 692.31m, Rate = 35m, Deduct = 42.69m },
                new() { From = 692.32m, To = null, Rate = 40m, Deduct = 77.31m }
            };

            result["Fortnightly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 46.15m, Rate = 0m, Deduct = 0m },
                new() { From = 46.16m, To = 138.46m, Rate = 20m, Deduct = 9.23m },
                new() { From = 138.47m, To = 461.54m, Rate = 25m, Deduct = 16.15m },
                new() { From = 461.55m, To = 923.08m, Rate = 30m, Deduct = 39.23m },
                new() { From = 923.09m, To = 1384.62m, Rate = 35m, Deduct = 85.38m },
                new() { From = 1384.63m, To = null, Rate = 40m, Deduct = 154.62m }
            };

            result["Monthly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 100.00m, Rate = 0m, Deduct = 0m },
                new() { From = 100.01m, To = 300.00m, Rate = 20m, Deduct = 20.00m },
                new() { From = 300.01m, To = 1000.00m, Rate = 25m, Deduct = 35.00m },
                new() { From = 1000.01m, To = 2000.00m, Rate = 30m, Deduct = 85.00m },
                new() { From = 2000.01m, To = 3000.00m, Rate = 35m, Deduct = 185.00m },
                new() { From = 3000.01m, To = null, Rate = 40m, Deduct = 335.00m }
            };

            result["Annual"] = new List<TaxBand>
            {
                new() { From = 0m, To = 1200.00m, Rate = 0m, Deduct = 0m },
                new() { From = 1201.00m, To = 3600.00m, Rate = 20m, Deduct = 240.00m },
                new() { From = 3601.00m, To = 12000.00m, Rate = 25m, Deduct = 420.00m },
                new() { From = 12001.00m, To = 24000.00m, Rate = 30m, Deduct = 1020.00m },
                new() { From = 24001.00m, To = 36000.00m, Rate = 35m, Deduct = 2220.00m },
                new() { From = 36001.00m, To = null, Rate = 40m, Deduct = 4020.00m }
            };
        }
        else // ZWG
        {
            result["Daily"] = new List<TaxBand>
            {
                new() { From = 0m, To = 92.05m, Rate = 0m, Deduct = 0m },
                new() { From = 92.06m, To = 276.16m, Rate = 20m, Deduct = 18.41m },
                new() { From = 276.17m, To = 920.55m, Rate = 25m, Deduct = 32.22m },
                new() { From = 920.56m, To = 1841.10m, Rate = 30m, Deduct = 78.25m },
                new() { From = 1841.11m, To = 2761.64m, Rate = 35m, Deduct = 170.30m },
                new() { From = 2761.65m, To = null, Rate = 40m, Deduct = 308.38m }
            };

            result["Weekly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 646.15m, Rate = 0m, Deduct = 0m },
                new() { From = 646.17m, To = 1938.46m, Rate = 20m, Deduct = 129.23m },
                new() { From = 1938.48m, To = 6461.54m, Rate = 25m, Deduct = 226.15m },
                new() { From = 6461.56m, To = 12923.08m, Rate = 30m, Deduct = 549.23m },
                new() { From = 12923.10m, To = 19384.62m, Rate = 35m, Deduct = 1195.38m },
                new() { From = 19384.63m, To = null, Rate = 40m, Deduct = 2164.62m }
            };

            result["Fortnightly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 1292.31m, Rate = 0m, Deduct = 0m },
                new() { From = 1292.35m, To = 3876.92m, Rate = 20m, Deduct = 258.46m },
                new() { From = 3876.96m, To = 12923.08m, Rate = 25m, Deduct = 452.31m },
                new() { From = 12923.12m, To = 25846.15m, Rate = 30m, Deduct = 1098.46m },
                new() { From = 25846.19m, To = 38769.23m, Rate = 35m, Deduct = 2390.77m },
                new() { From = 38769.27m, To = null, Rate = 40m, Deduct = 4329.23m }
            };

            result["Monthly"] = new List<TaxBand>
            {
                new() { From = 0m, To = 2800.00m, Rate = 0m, Deduct = 0m },
                new() { From = 2800.01m, To = 8400.00m, Rate = 20m, Deduct = 560.00m },
                new() { From = 8400.01m, To = 28000.00m, Rate = 25m, Deduct = 980.00m },
                new() { From = 28000.01m, To = 56000.00m, Rate = 30m, Deduct = 2380.00m },
                new() { From = 56000.01m, To = 84000.00m, Rate = 35m, Deduct = 5180.00m },
                new() { From = 84000.01m, To = null, Rate = 40m, Deduct = 9380.00m }
            };

            result["Annual"] = new List<TaxBand>
            {
                new() { From = 0m, To = 33600.00m, Rate = 0m, Deduct = 0m },
                new() { From = 33601.00m, To = 100800.00m, Rate = 20m, Deduct = 6720.00m },
                new() { From = 100801.00m, To = 336000.00m, Rate = 25m, Deduct = 11760.00m },
                new() { From = 336001.00m, To = 672000.00m, Rate = 30m, Deduct = 28560.00m },
                new() { From = 672001.00m, To = 1008000.00m, Rate = 35m, Deduct = 62160.00m },
                new() { From = 1008001.00m, To = null, Rate = 40m, Deduct = 112560.00m }
            };
        }

        return result;
    }
}
