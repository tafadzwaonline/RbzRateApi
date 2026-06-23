using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using ZimraTaxTablesApi.Attributes;
using ZimraTaxTablesApi.Models;
using ZimraTaxTablesApi.Services;

namespace ZimraTaxTablesApi.Controllers;

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
[ApiKey]
public sealed class TaxTablesController : ControllerBase
{
    private readonly IZimraScraperService _scraperService;
    private readonly ILogger<TaxTablesController> _logger;

    public TaxTablesController(IZimraScraperService scraperService, ILogger<TaxTablesController> logger)
    {
        _scraperService = scraperService;
        _logger = logger;
    }

    // ── GET /api/taxtables ──────────────────────────────────────────────────
    /// <summary>Get all parsed PAYE tax table documents from ZIMRA.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<TaxTableDocument>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetAll(CancellationToken ct)
    {
        try
        {
            var docs = await _scraperService.GetTaxTablesAsync(ct);
            return Ok(new { success = true, documents = docs, liveScrapeFailed = _scraperService.IsLastScrapeFailed });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve tax table documents.");
            return StatusCode(StatusCodes.Status502BadGateway, new { success = false, error = ex.Message });
        }
    }

    // ── GET /api/taxtables/{currency} ───────────────────────────────────────
    /// <summary>Get PAYE tax tables for a specific currency (USD or ZWG).</summary>
    [HttpGet("{currency}")]
    [ProducesResponseType(typeof(TaxTableDocument), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<IActionResult> GetByCurrency(string currency, CancellationToken ct)
    {
        try
        {
            var doc = await _scraperService.GetByCurrencyAsync(currency, ct);
            return Ok(new { success = true, document = doc, liveScrapeFailed = _scraperService.IsLastScrapeFailed });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { success = false, error = ex.Message });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to retrieve tax table document for {Currency}", currency);
            return StatusCode(StatusCodes.Status502BadGateway, new { success = false, error = ex.Message });
        }
    }

    // ── POST /api/taxtables/cache/invalidate ────────────────────────────────
    /// <summary>Invalidate cache to force a fresh scraping check on next request.</summary>
    [HttpPost("cache/invalidate")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public IActionResult InvalidateCache()
    {
        _scraperService.InvalidateCache();
        return Ok(new { success = true, message = "Zimra tax tables cache invalidated successfully." });
    }
}
