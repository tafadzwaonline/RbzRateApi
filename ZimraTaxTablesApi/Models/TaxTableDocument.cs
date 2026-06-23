using System;
using System.Collections.Generic;

namespace ZimraTaxTablesApi.Models;

public sealed class TaxBand
{
    public decimal From { get; set; }
    public decimal? To { get; set; } // Null represents "and above"
    public decimal Rate { get; set; } // Percentage value (e.g. 20 for 20%)
    public decimal Deduct { get; set; }
}

public sealed class TaxTableDocument
{
    public string Title { get; set; } = string.Empty;
    public string Url { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty; // "USD" or "ZWG"
    public DateTime ParsedAt { get; set; }
    public string ExtractedTextSample { get; set; } = string.Empty;
    public int TaxYear { get; set; }
    public string Source { get; set; } = "ZIMRA Scraper";
    public Dictionary<string, List<TaxBand>> Frequencies { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
