# ZolKan (זול כאן)

Build a shopping list and see which supermarket in Bat Yam is cheapest **for the whole basket**, not
for one product. Israeli law requires the large chains to publish every price and promotion, every day.
ZolKan imports those files and compares them.

**Live site:** https://zolkan-118344583764.europe-west3.run.app

![A basket compared across the stores](docs/screenshot.jpg)

The interface is in Hebrew. A basket needs no account: it has one link for viewing and another for editing.

## How it works

```
Shufersal's site ──┐
Cerberus portal ───┼─> Importer ──> PostgreSQL ──> API ──> web app
Laib catalog ──────┘   (daily job)
```

| Part | What it does |
|---|---|
| `src/ZolKan.Importer` | Downloads, checks and loads the price and promotion files. One adapter per website layout. Also finds product photos. |
| `src/ZolKan.Core` | Entities, barcode rules, promotions and the basket comparison. |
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
- **Only promotions the shopper will get are counted.** Coupons and minimum purchases are left out, and
  club prices count only for clubs the shopper ticks, so a total is never lower than what they pay.
  The choice stays in the browser and is not part of a shared basket. Each unit counts towards one promotion,
  and mixed bundles ("any 4 of these for 22") work across products.
- **Search forgives spelling.** Punctuation is ignored, and a word the products hardly use is swapped
  for a common one spelled almost the same. The product names themselves are the dictionary.
- **Photos are copied, not linked.** Open Food Facts can take over 20 seconds to answer, so a weekly job
  copies each photo once, politely, and the site serves the copy. Browsers then keep it.
- **Matching is by barcode only.** Feeds drop leading zeros and mix in shop-only numbers, so barcodes
  are padded, checked by their check digit, and dropped if they fall in a range reserved for shops.
- **The edit link is a secret.** Links keep it after the `#`, so browsers do not send it when opening
  the page, and the database stores only its hash.

## Measured

On one development PC, with the files of 23 December 2026 for 7 stores in 4 chains:

| | |
|---|---|
| Rows read | 60,016 |
| Prices kept | 55,819 for 29,151 products |
| Products sold by all four chains | 2,324 |
| Promotions kept, of those published | 7,567 of 13,081 |
| Products with a photo | 7,455 |
| Full import with downloads, for the first 6 stores | 21 seconds |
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
dotnet run --project src/ZolKan.Importer         # downloads today's real prices and promotions
dotnet run --project src/ZolKan.Importer photos  # optional: product photos, reads over 1 GB
dotnet run --project src/ZolKan.Api --launch-profile http

cd web && pnpm install && pnpm dev               # http://localhost:5190
```

Tests: `dotnet test` (needs the database running) and `pnpm test` in `web`. The test files are
trimmed copies of real feeds, including one that is cut off halfway.

The `Dockerfile` builds one image for both jobs. It serves the site by default, and
`docker run ... zolkan importer/ZolKan.Importer.dll` runs the import.

## Deploy

The site runs on Google Cloud Run in Frankfurt, next to its Neon database. The import runs every
morning at 06:17 as a Cloud Run job in Tel Aviv, because Victory's site does not answer GitHub's
servers. A GitHub workflow checks each day that the live prices are fresh.

```bash
IMAGE=europe-west3-docker.pkg.dev/zolkan-app/app/zolkan:$(git rev-parse --short HEAD)
docker build -t $IMAGE . && docker push $IMAGE
gcloud run jobs update import --project zolkan-app --region me-west1 --image $IMAGE
gcloud run services update zolkan --project zolkan-app --region europe-west3 --image $IMAGE
```

If a change adds a migration, run the "Migrate live database" workflow first. If the database address
changes, run `scripts/set-database.ps1`, then update the site again so it reads the new one.

## Limits

- Percentage and "1+1" promotions are not counted yet.
- About a quarter of the products have a photo.
- Produce, meat and other weighed goods are left out: each chain numbers them its own way.
- The price on the shelf is the one that counts.

## Credits

Product photos come from [Open Food Facts](https://openfoodfacts.org) and its sister projects, under
[CC BY-SA 3.0](https://creativecommons.org/licenses/by-sa/3.0/). A weekly GitHub workflow keeps them up to date.
