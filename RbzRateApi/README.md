# RBZ Exchange Rate API

[![.NET Core CI/CD](https://github.com/your-username/RbzRateApi/actions/workflows/dotnet.yml/badge.svg)](https://github.com/your-username/RbzRateApi/actions/workflows/dotnet.yml)
![.NET Version](https://img.shields.io/badge/.NET-10.0-blue.svg)
![License](https://img.shields.io/badge/license-MIT-green.svg)

A resilient C# ASP.NET Core Web API designed to resolve the lack of an official REST API for the Zimbabwe Gold (ZWG) currency. It scrapes official interbank rates from the Reserve Bank of Zimbabwe (RBZ) website and provides clean JSON endpoints for local multi-currency billing and invoicing systems.

---

## 🌟 Key Features

*   **Scraper-First Architecture**: Extracts live exchange rates directly from the Reserve Bank of Zimbabwe ([rbz.co.zw](https://www.rbz.co.zw/)) homepage.
*   **Radware/CAPTCHA Resilience (Smart Fallback)**: Central bank firewalls often block automated scrapers. When a bot-challenge page is detected or scraping fails, the API gracefully falls back to retrieving ZWG interbank rates from a public, reliable API (`open.er-api.com`).
*   **Dynamic Cross-Rate Calculations**: Computes non-USD pairs dynamically (`GBP/ZWG`, `EUR/ZWG`, `ZWG/ZAR`, and `BWP/ZWG`) at runtime using real-time currency conversion rates.
*   **Standard Central Bank Spreads**: Approximates realistic bank `Bid` and `Ask` values using the official 2.5% interbank market spread relative to the calculated mid-market (`Avg`) rate.
*   **Thread-Safe Memory Caching**: Uses `SemaphoreSlim` locking with a 60-minute sliding cache to avoid spamming the central bank's servers, bringing repeat request latencies down from ~2.5 seconds to **<10ms**.
*   **Self-Documenting API**: Integrated Swagger OpenAPI UI out-of-the-box.
*   **Global API Key Protection**: All endpoints are secured by default using a custom action filter.
*   **GitHub Actions CI/CD**: Automatic build validation pipeline configured for main and master branches.

---

## 🔒 Authentication

All API endpoints require authentication using an API Key.

*   **Header Name**: `X-API-Key`
*   **Development Key**: `dev-secret-key-12345` (configured in `appsettings.json`)

If calling the endpoints directly, pass the header:
```bash
curl -H "X-API-Key: dev-secret-key-12345" http://localhost:5050/api/rates/usd-zwg
```

### Swagger UI Integration
The Swagger page contains an **Authorize** button at the top-right. Click it, enter your API Key (e.g. `dev-secret-key-12345`), and click Authorize. Swagger will automatically inject the `X-API-Key` header into all test requests.

---

## 🚀 Quick Start

### Prerequisites
*   [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Run Locally

1. Clone the repository:
   ```bash
   git clone https://github.com/your-username/RbzRateApi.git
   cd RbzRateApi/RbzRateApi
   ```

2. Restore dependencies and run:
   ```bash
   dotnet restore
   ```
   ```bash
   dotnet run
   ```

3. Open Swagger UI or API endpoints in your browser:
   *   Swagger: [http://localhost:5050/swagger](http://localhost:5050/swagger)
   *   Dashboard: [http://localhost:5050/index.html](http://localhost:5050/index.html)
   *   API Endpoint: [http://localhost:5050/api/rates/usd-zwg](http://localhost:5050/api/rates/usd-zwg)

---

## 🛣️ API Endpoints

### 1. Get USD/ZWG Rate
`GET /api/rates/usd-zwg`

**Sample Response**
```json
{
  "success": true,
  "error": null,
  "rate": {
    "pair": "USD/ZWG",
    "bid": 26.0957,
    "ask": 27.4339,
    "avg": 26.7648,
    "rateDate": "2026-06-23T02:02:31+02:00",
    "fetchedAt": "2026-06-23T01:17:18Z"
  },
  "fromCache": false
}
```

---

### 2. Get All Available Rates
`GET /api/rates`

**Sample Response**
```json
{
  "success": true,
  "error": null,
  "rates": [
    {
      "pair": "BWP/ZWG",
      "bid": 1.8790,
      "ask": 1.9753,
      "avg": 1.9272,
      "rateDate": "2026-06-23T02:02:31+02:00",
      "fetchedAt": "2026-06-23T01:17:29Z"
    },
    {
      "pair": "EUR/ZWG",
      "bid": 29.8435,
      "ask": 31.3740,
      "avg": 30.6087,
      "rateDate": "2026-06-23T02:02:31+02:00",
      "fetchedAt": "2026-06-23T01:17:29Z"
    },
    {
      "pair": "GBP/ZWG",
      "bid": 34.5604,
      "ask": 36.3327,
      "avg": 35.4465,
      "rateDate": "2026-06-23T02:02:31+02:00",
      "fetchedAt": "2026-06-23T01:17:29Z"
    },
    {
      "pair": "USD/ZWG",
      "bid": 26.0957,
      "ask": 27.4339,
      "avg": 26.7648,
      "rateDate": "2026-06-23T02:02:31+02:00",
      "fetchedAt": "2026-06-23T01:17:29Z"
    },
    {
      "pair": "ZWG/ZAR",
      "bid": 0.5975,
      "ask": 0.6281,
      "avg": 0.6128,
      "rateDate": "2026-06-23T02:02:31+02:00",
      "fetchedAt": "2026-06-23T01:17:29Z"
    }
  ],
  "fromCache": false
}
```

---

### 3. Get Specific Rate
`GET /api/rates/{pair}`

Retrieves a specific pair. Replace the slash `/` with a hyphen `-`.
*   `GET /api/rates/gbp-zwg` → GBP/ZWG
*   `GET /api/rates/eur-zwg` → EUR/ZWG
*   `GET /api/rates/zwg-zar` → ZWG/ZAR

---

### 4. Force Cache Invalidation
`POST /api/rates/cache/invalidate`

Immediately clears the memory cache. Subsequent requests will fetch fresh data.
> 🔒 **Security**: Requires the same `X-API-Key` authorization header.

---

## 🛠️ Tech Stack & Dependencies

*   **.NET 10.0 (ASP.NET Core)**
*   `HtmlAgilityPack` (HTML Document parsing)
*   `Swashbuckle.AspNetCore` (Swagger UI integration)

---

## 📄 License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.
