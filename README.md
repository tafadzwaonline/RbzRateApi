# RBZ & ZIMRA Finance Integrations (Zimbabwe)

![.NET Version](https://img.shields.io/badge/.NET-10.0-blue.svg)
![License](https://img.shields.io/badge/license-MIT-green.svg)

This repository contains two resilient C# ASP.NET Core microservices designed to scrape, cache, and expose official financial information from Zimbabwean authorities (Reserve Bank of Zimbabwe and Zimbabwe Revenue Authority) via clean REST APIs.

---

## 📂 Project Directory Structure

```text
├── README.md                    # Main Repository Landing Page (this file)
├── RbzRateApi/                  # RBZ Exchange Rate API & Dashboard
│   ├── README.md                # RBZ specific documentation & setup
│   └── appsettings.json         # Runs on Port 5050 (Authentication:ApiKey = dev-secret-key-12345)
└── ZimraTaxTablesApi/           # ZIMRA PAYE Tax Tables API & Dashboard
    ├── README.md                # ZIMRA specific documentation & setup
    └── appsettings.json         # Runs on Port 5090 (Authentication:ApiKey = dev-secret-key-12345)
```

---

## 🚀 Projects Overview

| Service | Port | Target Portal | Key Functions | Sub-project README |
| :--- | :---: | :--- | :--- | :---: |
| **RBZ Rate API** | `5050` | [rbz.co.zw](https://www.rbz.co.zw/) | Scrapes live USD/ZWG interbank rates; computes dynamic cross-rates (`GBP/ZWG`, `EUR/ZWG`, etc.); calculates spread buy/sell margins; implements ER-API backup fallback. | [View README](file:///c:/Systems/RBZ/RbzRateApi/README.md) |
| **ZIMRA Tax Tables API** | `5090` | [zimra.co.zw](https://www.zimra.co.zw/) | Scrapes and parses dynamic PAYE income tax tables directly from ZIMRA's PDF documents; implements cache durability (disk caching) and frontend warning alerts. | [View README](file:///c:/Systems/RBZ/ZimraTaxTablesApi/README.md) |

---

## 🔒 Shared API Security & Keys

Both microservices are protected using the exact same API Key authentication mechanism.

*   **HTTP Header**: `X-API-Key`
*   **Development API Key**: `dev-secret-key-12345`

This key is configured inside the `Authentication:ApiKey` property of both `appsettings.json` files. If you integrate these APIs into payroll, billing, or ERP systems, you can secure them using standard headers:

```bash
# Querying RBZ Exchange Rates:
curl -H "X-API-Key: dev-secret-key-12345" http://localhost:5050/api/rates/usd-zwg

# Querying ZIMRA PAYE Tax Tables:
curl -H "X-API-Key: dev-secret-key-12345" http://localhost:5090/api/taxtables
```

---

## 🤖 MCP Servers (ask in plain language)

Each API is also an [MCP](https://modelcontextprotocol.io) server at `/mcp`, protected by the same `X-API-Key` header.

| Server | URL | Tools |
| :--- | :--- | :--- |
| `rbz-rates` | `http://localhost:5050/mcp` | `get_all_rates`, `get_rate`, `convert_currency` |
| `zimra-tax` | `http://localhost:5090/mcp` | `get_tax_tables`, `calculate_paye` |

Start both APIs, then open this folder in an MCP client. Claude Code reads [.mcp.json](.mcp.json) and asks you to approve the servers. Set `RBZ_API_KEY` and `ZIMRA_API_KEY` if you change the development key. Then try:

> I earn USD 1,500 a month. What is my PAYE, and what is that in ZWG at the latest RBZ rate?

`calculate_paye` expects taxable income. It adds the 3% AIDS levy but does not apply NSSA, pension, medical or other credits.

---

## 🎨 Interactive Dashboards

Each service hosts its own modern, single-page dashboard built using high-end glassmorphism styling, responsive controls, and live state indicators:

*   **RBZ Rate Explorer**: View currency cards and calculate interbank exchanges at [http://localhost:5050/index.html](http://localhost:5050/index.html).
*   **ZIMRA Tax Explorer**: Interactively inspect Daily, Weekly, Fortnightly, Monthly, and Annual brackets for USD/ZWG at [http://localhost:5090/index.html](http://localhost:5090/index.html).

---

## 🛠️ Build & Run Globally

Ensure you have the [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) installed.

```bash
# Restore dependencies for the entire solution
dotnet restore

# Run RBZ Rate API (Port 5050)
dotnet run --project RbzRateApi/RbzRateApi.csproj

# Run ZIMRA Tax Tables API (Port 5090)
dotnet run --project ZimraTaxTablesApi/ZimraTaxTablesApi.csproj
```

---

## 📄 License

This repository is licensed under the MIT License - see the LICENSE file in individual projects for details.
