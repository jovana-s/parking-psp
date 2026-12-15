# Parking PSP

Online parking sistem + Payment Service Provider (PSP) + simulator banke.
Projektni zadatak: Sistemi elektronskog plaćanja, MAS Softversko inženjerstvo i informacione tehnologije 2026/2027 (jednočlani tim).

## Struktura repozitorijuma

| Folder | Sadržaj |
|---|---|
| `parking/` | Parking sistem (API + UI): zone, vozila, sesije, produženja, obaveštenja |
| `psp/` | Payment Service Provider (API, 2 instance + admin UI) |
| `bank/` | Simulator banke: `api/` (kartična forma, QR IPS NBS, računi, rezervacija sredstava) i `mobile/` (mobilna aplikacija kupca, Expo, skeniranje QR koda) |
| `nginx/` | Reverse proxy i HTTPS konfiguracija (sertifikati nisu u gitu) |
| `loadtests/` | Testovi opterećenja (k6) |
| `scripts/` | Skripte za proveru gubitka transakcija i duplih naplata |
| `docs/` | Specifikacija, dizajn, dijagrami |

Tri glavne celine su `parking/`, `psp/` i `bank/`. Unutar svake je backend u `api/`, a klijentska aplikacija (gde postoji) u `ui/` ili `mobile/`.

## Dokumentacija

- [Odluke i obim](docs/design/decisions.md)
- [Dizajn sistema](docs/design/system-architecture.md)
- [Mašine stanja](docs/design/state-machines.md)
- [ER dijagrami (model podataka)](docs/design/er-diagrams.md)
- [Model podataka](docs/design/data-model.md)
- [Specijalni slučajevi](docs/design/special-cases.md)
- [Dijagram sekvenci: plaćanje karticom](docs/diagrams/card-payment-sequence.md)

Dijagrami su u Mermaid formatu i renderuju se direktno na GitHub-u i GitLab-u.

## Tehnologije

.NET 10, React + Vite, React Native (Expo), MySQL 8, Docker Compose, nginx (HTTPS).
