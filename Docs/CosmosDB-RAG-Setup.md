# Azure Cosmos DB RAG Setup Guide

This guide explains how to configure ExpenseTracker's RAG (Retrieval-Augmented Generation) to use Azure Cosmos DB for NoSQL instead of the local SQL Server database.

## Why Cosmos DB?

| Feature | SQL Server LocalDB | Azure Cosmos DB |
|---------|-------------------|-----------------|
| **Deployment** | Local only | Cloud (global distribution) |
| **Scaling** | Manual | Automatic |
| **Vector Search** | SQL Server 2025+ required | Built-in (GA) |
| **Free Tier** | N/A | 1000 RU/s + 25 GB storage |
| **Multi-region** | No | Yes |
| **High Availability** | Manual | Built-in SLA |

## Prerequisites

1. **Azure Subscription** - [Create a free account](https://azure.microsoft.com/free/)
2. **Azure Cosmos DB Account** - NoSQL API
3. **Ollama** running locally for embeddings

## Step 1: Create Azure Cosmos DB Account (Free Tier)

### Option A: Azure Portal

1. Go to [Azure Portal](https://portal.azure.com)
2. Click **Create a resource** → **Azure Cosmos DB**
3. Select **Azure Cosmos DB for NoSQL**
4. Configure:
   - **Resource Group:** Create new or select existing
   - **Account Name:** Unique name (e.g., `expensetracker-cosmos-yourname`)
   - **Location:** Choose closest region
   - **Capacity mode:** Provisioned throughput
   - **Apply Free Tier Discount:** Yes (if available)
5. Click **Review + Create**, then **Create**

### Option B: Azure CLI

```bash
# Create resource group
az group create --name ExpenseTracker --location eastus

# Create Cosmos DB account with free tier
az cosmosdb create \
  --name expensetracker-cosmos \
  --resource-group ExpenseTracker \
  --enable-free-tier true
```

## Step 2: Get Connection Details

From the Azure Portal:

1. Navigate to your Cosmos DB account
2. Go to **Keys** under Settings
3. Copy:
   - **URI** (Endpoint) - e.g., `https://expensetracker-cosmos.documents.azure.com:443/`
   - **PRIMARY KEY** (Key)

## Step 3: Configure ExpenseTracker

Edit `ExpenseTracker.McpServer/appsettings.json`:

```json
{
  "Cosmos": {
    "Endpoint": "https://your-account.documents.azure.com:443/",
    "Key": "your-primary-key-here",
    "DatabaseId": "ExpenseTracker",
    "ContainerId": "knowledge"
  }
}
```

**Security Note:** For production, store the key in:
- Azure Key Vault
- Environment variable: `COSMOS_KEY`
- User secrets (development): `dotnet user-secrets set "Cosmos:Key" "your-key"`

## Step 4: Create Container with Vector Policy

**IMPORTANT:** Azure Cosmos DB requires vector policies to be set at container creation time. Existing containers cannot add vector policies.

### Option A: Azure Portal (Recommended)

1. Go to **Data Explorer** in your Cosmos DB account
2. Click **New Container**
3. Configure:
   - **Database id:** `ExpenseTracker` (create new)
   - **Container id:** `knowledge`
   - **Partition key:** `/source`
4. Expand **Vector embedding policy** and add:
   - **Path:** `/embedding`
   - **Data type:** `float32`
   - **Dimensions:** `768`
   - **Distance function:** `cosine`
5. Expand **Vector index** and add:
   - **Path:** `/embedding`
   - **Index type:** `quantizedFlat`
6. Click **OK** to create

### Option B: Azure CLI

Create policy files first:

**embedding-policy.json:**
```json
{
  "vectorEmbeddings": [
    {
      "path": "/embedding",
      "dataType": "float32",
      "dimensions": 768,
      "distanceFunction": "cosine"
    }
  ]
}
```

**indexing-policy.json:**
```json
{
  "automatic": true,
  "indexingMode": "consistent",
  "includedPaths": [{"path": "/*"}],
  "vectorIndexes": [
    {
      "path": "/embedding",
      "type": "quantizedFlat"
    }
  ]
}
```

Then create the container:

```bash
az cosmosdb sql container create \
  --account-name expensetracker-cosmos \
  --resource-group ExpenseTracker \
  --database-name ExpenseTracker \
  --name knowledge \
  --partition-key-path '/source' \
  --vector-embedding-policy @embedding-policy.json \
  --idx-policy @indexing-policy.json
```

### Run Setup Utility

```bash
dotnet run --project ExpenseTracker.McpServer -- --setup-cosmos
```

This will verify your configuration and display setup instructions.

## Step 5: Run the MCP Server

```bash
dotnet run --project ExpenseTracker.McpServer
```

The server will:
1. Connect to Cosmos DB (or fall back to SQL Server if not configured)
2. Load knowledge documents from `Knowledge/` folder
3. Generate embeddings via Ollama (`embeddinggemma` model)
4. Store chunks with vectors in Cosmos DB
5. Serve vector similarity queries via `search_knowledge` MCP tool

## How It Works

```
User Question → MCP Server → Ollama (Embedding) → Cosmos DB (Vector Search) → Knowledge Match → AI Response
```

1. **Embedding Generation**: Questions are converted to 768-dimensional vectors using Ollama's `embeddinggemma` model
2. **Vector Storage**: Knowledge chunks are stored in Cosmos DB with their embeddings
3. **Similarity Search**: `VectorDistance()` function finds the most similar knowledge chunks
4. **RAG Response**: Matched content is injected into the AI context for accurate answers

## Free Tier Limits

Azure Cosmos DB free tier provides:
- **1000 RU/s** throughput per account
- **25 GB** storage
- Up to **25 containers** in a shared throughput database

**Estimated Usage for ExpenseTracker RAG:**
- ~10-20 knowledge chunks (~50KB)
- ~50-100 reads per chat session
- Well within free tier limits for development/testing

## Troubleshooting

### "Cosmos DB account not found"
- Verify the endpoint URL is correct
- Check your Azure subscription and resource group

### "Unauthorized"
- Verify the primary key is correct
- Check if IP firewall is blocking your connection

### "Container not found"
- Create the container via Azure Portal with vector policies

### "Vector search not working"
- Ensure the container was created with vector embedding policy from the start
- Existing containers cannot add vector policies - must delete and recreate

### Fallback to SQL Server
If Cosmos DB is not configured (empty `Endpoint` or `Key`), the system automatically falls back to SQL Server LocalDB with its VECTOR(768) support.

## Cost Estimation

With free tier enabled:
- **Development/Testing:** $0/month (within free tier)
- **Production:** ~$0.10-0.25/hour for 400 RU/s autoscale

Monitor costs in Azure Portal → Cost Management + Billing.
