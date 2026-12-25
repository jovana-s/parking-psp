# Load tests

Simulated drivers buy parking by card at the same time, through all three systems.

The systems run in a separate Compose project (`loadtests`) with their own databases, so the development data is not touched.

## Prepare

Docker Desktop, the .NET 10 SDK and `dotnet-ef` are required. From this folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\prepare.ps1 -Drivers 50
```

The script always starts from empty databases: **it deletes the data of the previous load test**. It then:

1. creates new secrets (`.env`) and starts the databases,
2. applies the migrations,
3. registers the PSP and the merchant in the bank, and the merchant in the PSP,
4. starts the three systems,
5. makes the zones charge all day, so the test does not depend on the time,
6. creates the drivers, each with a vehicle, an account (10,000 RSD) and a card, and saves them to `data/drivers.csv`.

`.env` and `data/` are not in Git.

| | API | Database |
|---|---|---|
| Parking | http://localhost:5201 | 3407 |
| PSP | http://localhost:5202 | 3408 |
| Bank | http://localhost:5203 | 3409 |

## Run

```powershell
docker compose up -d locust
```

Open http://localhost:8089, enter the number of drivers and how many start per second, and press Start. Every driver logs in, waits until all the others are logged in too, and then all buy parking once, at the same time:

Parking (session) → PSP (choose card) → bank (pay) → back through the PSP → Parking (outcome).

The report has one row per step and `11 Whole purchase` for all steps together. A step with an unexpected answer is shown as a failure with its error code. The simulated drivers are described in `locustfile.py`.

The first purchases after a start are slow, so warm the systems up first: prepare 20 drivers more than the test needs, run 20 drivers, press Stop, then start the real test.

Start at most 25 drivers per second ("Ramp up"). Checking a password takes a lot of processor time on purpose, so hundreds of logins in the same second time out. This does not make the test easier: the purchases still start together.

A vehicle can have only one open session, so run `prepare.ps1` again before the next test.

## Check the money

When all drivers have finished:

```powershell
powershell -ExecutionPolicy Bypass -File .\check.ps1
```

The report of Locust shows only the answers. This script compares every payment in the three databases by `GLOBAL_TRANSACTION_ID`: none may be lost, charged twice or have a different amount. It also checks that the reserved money of every account is the sum of its holds, that no payment is left without an outcome, and that every paid order has its session.

## Stop

```powershell
docker compose stop
```
