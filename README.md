# Parking PSP

Online parking system + Payment Service Provider (PSP) + bank simulator.
Course project: Electronic Payment Systems, MSc in Software Engineering and Information Technologies 2026/2027 (one-person team).

## Repository structure

| Folder | Content |
|---|---|
| `parking/` | Parking system (API + UI): zones, vehicles, sessions, extensions, notifications |
| `psp/` | Payment Service Provider (API with payment pages) |
| `bank/` | Bank simulator: `api/` (card form page, QR IPS NBS, accounts, reservation of funds) and `mobile/` (customer's mobile app, Expo, QR code scanning) |
| `nginx/` | Reverse proxy and HTTPS configuration (certificates are not in Git) |
| `loadtests/` | Load tests (Locust) |
| `scripts/` | Helper scripts |
| `docs/` | Specification, design, diagrams |

The three main parts are `parking/`, `psp/` and `bank/`. In each of them the backend is in `api/`, and the client application (where there is one) is in `ui/` or `mobile/`.

`ParkingPsp.sln` in the root opens all .NET projects together.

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
