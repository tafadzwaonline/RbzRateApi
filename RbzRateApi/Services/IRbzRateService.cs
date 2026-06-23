using RbzRateApi.Models;

namespace RbzRateApi.Services;

public interface IRbzRateService
{
    Task<ExchangeRate>                        GetUsdZwgAsync(CancellationToken ct = default);
    Task<Dictionary<string, ExchangeRate>>    GetAllRatesAsync(CancellationToken ct = default);
    void                                      InvalidateCache();
}
