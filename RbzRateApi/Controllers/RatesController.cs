using Microsoft.AspNetCore.Mvc;
using RbzRateApi.Attributes;
using RbzRateApi.Models;
using RbzRateApi.Services;

namespace RbzRateApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
[ApiKey]
public class RatesController : ControllerBase
{
    private readonly IRbzRateService         _rateService;
    private readonly ILogger<RatesController> _logger;

    public RatesController(IRbzRateService rateService, ILogger<RatesController> logger)
    {
        _rateService = rateService;
        _logger      = logger;
    }

    // ── GET /api/rates/usd-zwg ────────────────────────────────────────────────
    /// <summary>Get the current USD/ZWG interbank rate (Bid, Ask, Avg).</summary>
    [HttpGet("usd-zwg")]
    [ProducesResponseType(typeof(ExchangeRateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ExchangeRateResponse), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetUsdZwg(CancellationToken ct)
    {
        try
        {
            var rate = await _rateService.GetUsdZwgAsync(ct);
            return Ok(new ExchangeRateResponse { Success = true, Rate = rate });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch USD/ZWG rate");
            return StatusCode(StatusCodes.Status502BadGateway,
                new ExchangeRateResponse { Success = false, Error = ex.Message });
        }
    }

    // ── GET /api/rates ────────────────────────────────────────────────────────
    /// <summary>Get all available interbank rates from the RBZ.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(AllRatesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(AllRatesResponse), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        try
        {
            var all = await _rateService.GetAllRatesAsync(ct);
            return Ok(new AllRatesResponse
            {
                Success = true,
                Rates   = all.Values.OrderBy(r => r.Pair == "USD/ZWG" ? 0 : 1).ThenBy(r => r.Pair),
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch all rates");
            return StatusCode(StatusCodes.Status502BadGateway,
                new AllRatesResponse { Success = false, Error = ex.Message });
        }
    }

    // ── GET /api/rates/{pair} ─────────────────────────────────────────────────
    /// <summary>Get a specific currency pair, e.g. GBP/ZWG → gbp-zwg.</summary>
    [HttpGet("{pair}")]
    [ProducesResponseType(typeof(ExchangeRateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ExchangeRateResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ExchangeRateResponse), StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetByPair(string pair, CancellationToken ct)
    {
        // Accept "usd-zwg" or "USD/ZWG" — normalise to "USD/ZWG"
        var normalisedPair = pair.Replace("-", "/").ToUpperInvariant();

        try
        {
            var all = await _rateService.GetAllRatesAsync(ct);

            if (!all.TryGetValue(normalisedPair, out var rate))
                return NotFound(new ExchangeRateResponse
                {
                    Success = false,
                    Error   = $"Pair '{normalisedPair}' not found. " +
                              $"Available: {string.Join(", ", all.Keys)}"
                });

            return Ok(new ExchangeRateResponse { Success = true, Rate = rate });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch rate for {Pair}", normalisedPair);
            return StatusCode(StatusCodes.Status502BadGateway,
                new ExchangeRateResponse { Success = false, Error = ex.Message });
        }
    }

    // ── POST /api/rates/cache/invalidate ─────────────────────────────────────
    /// <summary>Force a cache refresh on the next request. Protect with an API key in production.</summary>
    [HttpPost("cache/invalidate")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult InvalidateCache()
    {
        _rateService.InvalidateCache();
        return Ok(new { message = "Cache invalidated. Next request will fetch fresh data." });
    }
}
