# ZolKan (זול כאן)

Build a shopping list and see which supermarket in Bat Yam is cheapest **for the whole basket**, not
for one product. Israeli law requires the large chains to publish every price, every day. ZolKan
imports those files and compares them.

**Live site:** https://zolkan-118344583764.europe-west3.run.app

![A basket compared across six stores](docs/screenshot.jpg)

The interface is in Hebrew. A basket needs no account: it has one link for viewing and another for editing.

## How it works

```
Shufersal's site ──┐
                   ├─> Importer ──> PostgreSQL ──> API ──> web app
Cerberus portal ───┘   (daily job)
```

| Part | What it does |
|---|---|
| `src/ZolKan.Importer` | Downloads, checks and loads the price files. One adapter per website layout. |
| `src/ZolKan.Core` | Entities, barcode rules and the basket comparison. |
| `src/ZolKan.Api` | ASP.NET Core 10 minimal API. Also serves the built web app. |
| `web` | React 19 and TypeScript, with plain CSS. |

## Decisions worth knowing

- **Missing items count first.** Stores are ranked by how many items they lack, then by price.
  Otherwise a store that sells half the list would always look cheapest.
- **A bad file never replaces good prices.** Each store loads in one transaction. A file that is cut
  off, belongs to another store, or has lost over half its items is refused, and the last good prices
  stay with their date.
- **Running the import twice changes nothing.** Files already loaded are skipped, and only prices that
  really changed are added to the history.
- **Matching is by barcode only.** Feeds drop leading zeros and mix in shop-only numbers, so barcodes
  are padded, checked by their check digit, and dropped if they fall in a range reserved for shops.
- **The edit link is a secret.** Links keep it after the `#`, so browsers do not send it when opening
  the page, and the database stores only its hash.

## Measured

On one development PC, with the files of 23 December 2026 for 6 stores in 3 chains:

| | |
|---|---|
| Rows read | 50,390 |
| Prices kept | 47,281 for 26,991 products |
| Products sold by all three chains | 2,955 |
| Full import, including downloads | 21 seconds |
| Database size | 33 MB |
| Name lookup, before and after making Postgres use the trigram index | 37 ms, 0.07 ms |

## Run it

You need .NET 10, Node 22 with pnpm, and Docker.

```bash
docker compose up -d --wait
export ConnectionStrings__Db="Host=127.0.0.1;Port=5434;Database=zolkan;Username=zolkan;Password=zolkan_dev_password"
# PowerShell: $env:ConnectionStrings__Db = "..."

dotnet tool install -g dotnet-ef
dotnet build
dotnet ef database update --project src/ZolKan.Api
dotnet run --project src/ZolKan.Importer         # downloads today's real prices
dotnet run --project src/ZolKan.Api --launch-profile http

cd web && pnpm install && pnpm dev               # http://localhost:5190
```

Tests: `dotnet test` (needs the database running) and `pnpm test` in `web`. The test files are
trimmed copies of real feeds, including one that is cut off halfway.

The `Dockerfile` builds one image for both jobs. It serves the site by default, and
`docker run ... zolkan importer/ZolKan.Importer.dll` runs the import.

## Deploy

The live site runs on Google Cloud Run with a Neon database, both in Frankfurt. GitHub Actions applies
new migrations and imports prices every morning (`.github/workflows/import.yml`).

```bash
IMAGE=europe-west3-docker.pkg.dev/zolkan-app/app/zolkan:$(git rev-parse --short HEAD)
docker build -t $IMAGE . && docker push $IMAGE
gcloud run services update zolkan --project zolkan-app --region europe-west3 --image $IMAGE
```

If a change adds a migration, run the import workflow before updating the site. If the database
address changes, run `scripts/set-database.ps1`, then update the site again so it reads the new one.

## Limits

- Promotions are not included yet, so a store with a good deal can look dearer than it is.
- Produce, meat and other weighed goods are left out: each chain numbers them its own way.
- The price on the shelf is the one that counts.
