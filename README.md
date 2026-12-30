# Asset Care

Keeps the machines of a plant running: fault reports by QR code, work orders, planned service, spare parts and downtime. One installation serves many companies, and each one only ever sees its own data. In English and Bangla.

![Overview with two machines down, next jobs and cost by month](docs/overview.webp)

## What it does

- **Equipment.** Machines by location with papers, photos, meters, age and book value. Every machine gets a QR label to print and hang up. A lost label can be replaced, and the old one stops working at once.
- **Fault reports.** Anybody scans the label, writes a sentence and adds a photo, without an account. A manager makes it a job or answers why not.
- **Work orders.** Priority, technician, due date, checklists with measured values and limits, time, parts, bills, photos, and the history of every step.
- **Planned service.** By date, by running hours, or whichever comes first. The job appears in good time and never twice.
- **Spare parts.** Stock that moves with the jobs, average prices, minimum levels, counts.
- **Reports.** Availability, time between breakdowns, time to repair, causes, cost by month and by machine, and which machine costs more than it is worth. Tables download as CSV.
- **On the phone.** Technicians start, check, measure and finish jobs without a network. Everything is sent later, in order and only once.
- **As a service.** Sign-up with a 14-day trial, plans with limits, invitations by link, roles, an activity list nobody can edit, API keys, and a console for whoever runs the service.

| Bangla, dark | On the phone |
|---|---|
| ![](docs/overview-bangla-dark.webp) | <img src="docs/phone.webp" width="220"> |

## Try it

You need [Docker](https://www.docker.com/products/docker-desktop/).

```
git clone https://github.com/tahasinx/asset-care
cd asset-care
docker compose up --build
```

Open http://localhost:8080 and choose a role on the sign-in page. The demo starts afresh each time.

Without Docker, with .NET 10 and Node 22, the demo runs in memory:

```
cd web
npm install
npm run build
cd ..
dotnet run --project src/AssetCare.Api --urls http://localhost:5080
```

## Run it for real

Put this in a file named `.env` next to `docker-compose.yml`, with your own values, and start it the same way:

```
DEMO=false
DATABASE_PASSWORD=...
APP_PASSWORD=...
PLATFORM_EMAIL=you@example.com
PLATFORM_PASSWORD=...
```

The first start creates the tables, a limited database account for the app, and your own account for the service console. Companies then sign up themselves. Put a proxy with HTTPS in front, set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true` on the app so that limits count each visitor and not the proxy, and back up the `database` volume.

What is left to you on purpose: there is no card payment. A company asks for a plan, and you switch it on in the console. There is no email either. Invitations are links to pass on.

## How companies are kept apart

1. Every query in the app is narrowed to one company, in one place (`CareContext`).
2. PostgreSQL checks again with row-level security. The app signs in with an account that cannot switch it off, and a connection that does not say which company it works for sees nothing.
3. The company is part of every foreign key, so a job can never point at another company's machine.
4. The people who run the service see how many machines a company has, and none of them.

Tests cover each of these, the database ones with plain SQL that bypasses the app.

## API

Companies on the Business plan create keys in their settings.

| | |
|---|---|
| `GET /api/v1/assets` | Machines with state and meter |
| `GET /api/v1/work?show=open` | Jobs: `open`, `done` or `cancelled` |
| `POST /api/v1/assets/{code}/meter` | `{"value": 40210, "at": "2027-01-05T08:00:00Z"}` |
| `POST /api/v1/assets/{code}/faults` | `{"text": "Vibration high", "stopsMachine": false}` |

Send the key as `Authorization: Bearer ac_...`. A key allows 300 calls a minute.

## How it is built

| | |
|---|---|
| `src/AssetCare.Domain` | The rules: schedules, meters, work steps, reliability, stock, plans. No dependencies. |
| `src/AssetCare.Api` | ASP.NET Core API, the services, and storage in memory for the demo |
| `src/AssetCare.Postgres` | Entity Framework Core, migrations, row-level security |
| `src/AssetCare.Host` | The app on PostgreSQL |
| `web` | React, TypeScript and Vite. Installs as an app and keeps jobs in IndexedDB. |

Changes are saved together or not at all. Each row carries a version, so two people changing the same thing at once cannot overwrite each other: the second try starts over with fresh data.

```
dotnet test tests/AssetCare.Domain.Tests
dotnet test tests/AssetCare.Api.Tests
dotnet test tests/AssetCare.Postgres.Tests    # needs the database from docker compose
cd web && npm test && npx playwright install chromium && npm run e2e
```

## Licence

Copyright (c) 2026 Tahasin Islam. All rights reserved. See [LICENSE](LICENSE).
