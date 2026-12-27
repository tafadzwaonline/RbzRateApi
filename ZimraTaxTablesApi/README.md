# ZIMRA PAYE Tax Tables API

![.NET Version](https://img.shields.io/badge/.NET-10.0-blue.svg)
![License](https://img.shields.io/badge/license-MIT-green.svg)

A resilient C# ASP.NET Core Web API designed to dynamically scrape and parse the official Pay-As-You-Earn (PAYE) income tax tables for both USD and ZWG currencies directly from the Zimbabwe Revenue Authority (ZIMRA) website. 

It provides structured JSON endpoints and features an elegant dashboard for viewing parsed tax brackets.

---

## 🌟 Key Features

*   **Scraper-First Architecture**: Finds official tax table PDF downloads from the ZIMRA portal ([zimra.co.zw](https://www.zimra.co.zw/)) dynamically.
*   **Dynamic PDF Parsing**: Extract and processes PDF text on-the-fly:
    - Normalizes merged words and irregular spaces using regex engines.
    - Groups bands automatically into **Daily**, **Weekly**, **Fortnightly**, **Monthly**, and **Annual** frequencies by detecting boundary resets where `From = 0`.
    - Safety threshold reverts back to embedded fallback models if parsed bands count falls under 25.
*   **Cache Durability (Persistent Disk Caching)**:
    - Writes the parsed tax table data to `taxtables_cache.json` on disk when a live scrape succeeds.
    - Reloads cached tables from disk on application startup, eliminating unnecessary queries to the ZIMRA portal.
*   **Scraping Failure Alerts**:
    - Backend flags `liveScrapeFailed` as true if ZIMRA is offline or changes PDF formats.
    - Frontend displays a warning alert banner and changes the status badge to a red "Live Update Failed" state.
*   **Synchronized API Authorization**: Secured using the exact same API Key authentication and header as the RBZ Rate API.

---

## 🔒 Authentication

All API endpoints are protected and require a header API Key.

*   **Header Name**: `X-API-Key`
*   **Development Key**: `dev-secret-key-12345` (configured in `appsettings.json`)

If calling the endpoints directly, pass the header:
```bash
curl -H "X-API-Key: dev-secret-key-12345" http://localhost:5090/api/taxtables
```

---

## 🚀 Quick Start

### Prerequisites
*   [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Run Locally

1. Navigate to the project directory:
   ```bash
   cd ZimraTaxTablesApi
   ```

2. Restore dependencies and run:
   ```bash
   dotnet restore
   ```
   ```bash
   dotnet run
   ```

3. Open the UI, Swagger, or API endpoints in your browser:
   *   Dashboard: [http://localhost:5090/index.html](http://localhost:5090/index.html)
   *   Swagger: [http://localhost:5090/swagger](http://localhost:5090/swagger)
   *   API Endpoint: [http://localhost:5090/api/taxtables](http://localhost:5090/api/taxtables)

---

## 🛣️ API Endpoints

### 1. Get All Tax Tables
`GET /api/taxtables`

Retrieves all parsed documents, frequencies, and bands, along with the scraper status.

**Sample Response**
```json
{
  "success": true,
  "documents": [
    {
      "title": "USD PAYE Tax Tables 2026.pdf",
      "url": "https://www.zimra.co.zw/domestic-taxes/tax-tables?download=4523:usd-paye-tax-tables-2026",
      "currency": "USD",
      "parsedAt": "2026-06-23T10:14:19.148Z",
      "taxYear": 2026,
      "source": "ZIMRA Live Scraper",
      "frequencies": {
        "Monthly": [
          { "from": 0, "to": 100, "rate": 0, "deduct": 0 },
          { "from": 100.01, "to": 300, "rate": 20, "deduct": 20 },
          { "from": 300.01, "to": 1000, "rate": 25, "deduct": 35 }
          // ... 6 bands per frequency
        ]
      }
    }
  ],
  "liveScrapeFailed": false
}
```

---

### 2. Get Tax Tables by Currency
`GET /api/taxtables/{currency}`

Gets the document for a specific currency (`USD` or `ZWG`).
*   `GET /api/taxtables/usd`
*   `GET /api/taxtables/zwg`

---

### 3. Force Cache Invalidation
`POST /api/taxtables/cache/invalidate`

Immediately clears memory cache, deletes `taxtables_cache.json` on disk, resets scrape failure status, and triggers a fresh background scraper request.
> 🔒 **Security**: Requires the `X-API-Key` authorization header.

---

## 🛠️ Tech Stack & Dependencies

*   **.NET 10.0 (ASP.NET Core)**
*   `UglyToad.PdfPig` (PDF text extraction)
*   `HtmlAgilityPack` (HTML anchor filtering)
*   `Swashbuckle.AspNetCore` (Swagger OpenAPI)

---

## 📄 License

This project is licensed under the MIT License - see the [LICENSE](LICENSE) file for details.
