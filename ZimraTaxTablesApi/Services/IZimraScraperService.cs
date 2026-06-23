using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ZimraTaxTablesApi.Models;

namespace ZimraTaxTablesApi.Services;

public interface IZimraScraperService
{
    Task<List<TaxTableDocument>> GetTaxTablesAsync(CancellationToken ct = default);
    Task<TaxTableDocument> GetByCurrencyAsync(string currency, CancellationToken ct = default);
    void InvalidateCache();
    bool IsLastScrapeFailed { get; }
}
