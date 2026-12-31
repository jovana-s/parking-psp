# Parking PSP

Online parking system + Payment Service Provider (PSP) + bank simulator.
Course project: Electronic Payment Systems, MSc in Software Engineering and Information Technologies 2026/2027 (one-person team).

## Repository structure

| Folder | Content |
|---|---|
| `parking/` | Parking system (API + UI): zones, vehicles, sessions, extensions, notifications |
| `psp/` | Payment Service Provider (API with payment pages) |
| `bank/` | Bank simulator: `api/` (card form page, QR IPS NBS, accounts, reservation of funds) and `mobile/` (customer's mobile app, Expo, QR code scanning) |
| `docker-compose.yml`, `prepare.ps1` | The whole system over HTTPS, started from zero by one script |
| `nginx/` | Reverse proxy and HTTPS configuration (certificates are not in Git) |
| `loadtests/` | Load tests (Locust) |
| `scripts/` | Helper scripts |
| `docs/` | Specification, design, diagrams |

The three main parts are `parking/`, `psp/` and `bank/`. In each of them the backend is in `api/`, and the client application (where there is one) is in `ui/` or `mobile/`.

`ParkingPsp.sln` in the root opens all .NET projects together.

## Run the whole system

Docker Desktop, the .NET 10 SDK and `dotnet-ef` are required. From this folder:

1. Prepare everything: certificates, secrets, databases, registrations and test users. This takes a few minutes and **deletes the data of the previous run**, but not the development databases.

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\prepare.ps1 -Drivers 5
   ```

2. Once, so that the browser trusts the certificates (Windows asks for a confirmation):

   ```powershell
   certutil -user -addstore Root nginx\certs\ca.pem
   ```

   This certificate authority can sign only names under `localhost`, and its key is deleted as soon as the certificates are made.

3. Open https://parking.localhost. The test drivers, their passwords and cards are in `loadtests/data/drivers.csv`, and the script prints the sign-in for the [mobile app](bank/README.md#mobile-app).

| Address | System |
|---|---|
| https://parking.localhost | Parking |
| https://psp.localhost | PSP, two instances |
| https://bank.localhost | Bank |

`docker compose stop` stops the system and keeps the data, and `docker compose up -d` starts it again. To see the payments survive the loss of a PSP instance, run `docker compose kill psp-api-1`; `docker compose logs -f nginx` shows which instance answers.

For development each system runs on its own, over HTTP: see [parking](parking/README.md), [psp](psp/README.md) and [bank](bank/README.md).

## Documentation

- [System design](docs/design/system-architecture.md)
- [State machines](docs/design/state-machines.md)
- [ER diagrams (data model)](docs/design/er-diagrams.md)
- [Data model](docs/design/data-model.md)
- [Special cases](docs/design/special-cases.md)
- Sequence diagrams:
  - [Card payment](docs/diagrams/card-payment-sequence.md)
  - [QR code payment](docs/diagrams/qr-payment-sequence.md)
  - [Session extension](docs/diagrams/session-extension-sequence.md)
  - [Refund](docs/diagrams/refund-sequence.md)
  - [Status checks](docs/diagrams/status-check-sequence.md)

The diagrams are in Mermaid format and are rendered directly on GitHub and GitLab.

## Technologies

.NET 10, React + Vite, React Native (Expo), MySQL 8, Docker Compose, nginx (HTTPS).
