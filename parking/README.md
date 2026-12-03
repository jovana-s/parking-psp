# Parking

Parking sistem (prodavac): API (.NET 10), UI (React + Vite) i MySQL baza.

## Pokretanje

Iz foldera `parking/`:

```powershell
docker compose up -d parking-db        # 1. baza
docker compose up -d --build parking-api   # 2. API
docker compose up -d --build parking-ui    # 3. UI
```

- API: http://localhost:5101/health
- OpenAPI: http://localhost:5101/openapi/v1.json
- UI: http://localhost:3101
- Baza (Workbench): `127.0.0.1:3307`, korisnik i lozinka iz `.env`

Lozinke su u `parking/.env` (nije u gitu). Šablon je `.env.example`.
