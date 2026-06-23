# RBZ Exchange Rate API

ASP.NET Core 8 Web API — scrapes live interbank exchange rates from the Reserve Bank of Zimbabwe ([rbz.co.zw](https://www.rbz.co.zw/)) and exposes them as a clean JSON API.

## Setup

```bash
cd RbzRateApi
dotnet restore
dotnet run
```

Swagger UI: http://localhost:5050/swagger

---

## Endpoints

### `GET /api/rates/usd-zwg`
Returns the current USD/ZWG rate.

**Response**
```json
{
  "success": true,
  "error": null,
  "rate": {
    "pair": "USD/ZWG",
    "bid": 26.0957,
    "ask": 27.4339,
    "avg": 26.7648,
    "rateDate": "2026-06-22T00:00:00",
    "fetchedAt": "2026-06-23T07:14:00Z"
  },
  "fromCache": false
}
```

---

### `GET /api/rates`
Returns all available interbank pairs.

---

### `GET /api/rates/{pair}`
Returns a specific pair. Use `-` in place of `/`.

- `GET /api/rates/gbp-zwg` → GBP/ZWG
- `GET /api/rates/eur-zwg` → EUR/ZWG
- `GET /api/rates/zwg-zar` → ZWG/ZAR

---

### `POST /api/rates/cache/invalidate`
Forces a cache refresh on the next request.  
> Secure this with an API key or admin policy before exposing publicly.

---

## Caching

Rates are cached in-memory for **60 minutes**. RBZ updates once per business day so this is intentionally aggressive. Adjust `CacheMinutes` in `RbzRateService.cs` if needed.

## Dependencies

| Package | Purpose |
|---|---|
| `HtmlAgilityPack` | HTML parsing / tag stripping |
| `Swashbuckle.AspNetCore` | Swagger / OpenAPI UI |

## Notes

- RBZ has no public API — rates are scraped from the homepage HTML.
- A browser `User-Agent` header is required; the default HttpClient UA returns 403.
- For production, add rate limiting (`AspNetCoreRateLimit`) and secure the cache invalidation endpoint.
