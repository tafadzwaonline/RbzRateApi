namespace RbzRateApi.Models;

public record ExchangeRate
{
    public string   Pair      { get; init; } = string.Empty;
    public decimal  Bid       { get; init; }
    public decimal  Ask       { get; init; }
    public decimal  Avg       { get; init; }
    public DateTime RateDate  { get; init; }
    public DateTime FetchedAt { get; init; }
    public string   Source    { get; init; } = string.Empty;
}

public record ExchangeRateResponse
{
    public bool              Success   { get; init; }
    public string?           Error     { get; init; }
    public ExchangeRate?     Rate      { get; init; }
    public bool              FromCache { get; init; }
}

public record AllRatesResponse
{
    public bool                        Success   { get; init; }
    public string?                     Error     { get; init; }
    public IEnumerable<ExchangeRate>   Rates     { get; init; } = [];
    public bool                        FromCache { get; init; }
}
