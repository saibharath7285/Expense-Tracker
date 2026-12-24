###### ExpenseTracker

Full-stack expense tracking application with an AI assistant powered by Gemini, an MCP tool server, and RAG vector search.

###### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- Node.js & npm (for Angular 22)
- SQL Server LocalDB (default local mode) **or** PostgreSQL with `pgvector`
- A Google Gemini API key

###### Quick Start (Local Development)

###### 1. Clone the Repository

```bash
git clone <repo-url>
cd Expense-Tracker
```

###### 2. Set Up the Database

**Option A — SQL Server LocalDB (default)**
1. Run the table scripts in `Database/Tables/`.
2. Run all stored procedure scripts in `Database/StoredProcedures/`.

**Option B — PostgreSQL + `pgvector`**
1. Run `Database/Postgres/init.sql` against your database.
2. Set `Database:Provider` to `"Postgres"` and configure `ConnectionStrings:PostgresConnection` in user secrets (or environment variables).

###### 3. Configure Secrets (`dotnet user-secrets`)

Never commit connection strings or API keys. Set them locally using .NET User Secrets:

**ExpenseTracker.API**
```bash
dotnet user-secrets --project ExpenseTracker.API set "ConnectionStrings:AdventureWorksConnection" "<your-localdb-connection-string>"
dotnet user-secrets --project ExpenseTracker.API set "Gemini:ApiKey" "<your-gemini-api-key>"
dotnet user-secrets --project ExpenseTracker.API set "Mcp:ApiKey" "<optional-shared-secret>"
```

**ExpenseTracker.McpServer**
```bash
dotnet user-secrets --project ExpenseTracker.McpServer set "ConnectionStrings:AdventureWorksConnection" "<your-localdb-connection-string>"
dotnet user-secrets --project ExpenseTracker.McpServer set "Gemini:ApiKey" "<your-gemini-api-key>"
dotnet user-secrets --project ExpenseTracker.McpServer set "Mcp:ApiKey" "<same-shared-secret-if-set>"
```

> If using PostgreSQL, set `Database:Provider` to `"Postgres"` and `ConnectionStrings:PostgresConnection` on both projects instead.

###### 4. Run All Three Services

Open three terminals:

**Terminal 1 — MCP Server** (`http://localhost:5005`)
```bash
dotnet run --project ExpenseTracker.McpServer
```

**Terminal 2 — Web API** (`http://localhost:5173` / `https://localhost:7118`)
```bash
dotnet run --project ExpenseTracker.API
```

**Terminal 3 — Angular Frontend**
```bash
cd ExpenseTracker.Web/ClientApp
npm install
npm start
```

###### 5. Health Checks & Key Endpoints

- **API health:** `GET http://localhost:5173/health`
- **MCP health:** `GET http://localhost:5005/health`
- **Expenses API:** `/api/expensetracker/*`
- **AI Copilot chat:** `POST /api/copilot/chat`
- **MCP endpoint:** `POST http://localhost:5005/mcp` (requires `X-Mcp-Api-Key` when `Mcp:ApiKey` is set)
- **Dev-only MCP tool tester:** `POST /api/mcp/tools` (returns `404` outside Development)

###### Running Tests

**.NET tests:**
```bash
dotnet test -c Release
```

**Angular tests:**
```bash
cd ExpenseTracker.Web/ClientApp
npm test -- --watch=false
```

###### Security Notes

- Keep all secrets in `dotnet user-secrets` locally and environment variables/secret managers in production.
- GitHub Actions runs **CodeQL** (`.github/workflows/codeql.yml`) for both C# and JavaScript/TypeScript on `main` and `develop`.
- **Dependency graph**, **Dependabot alerts**, and **Secret Protection** are enabled on the repository.
