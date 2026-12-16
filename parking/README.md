# Parking

Parking system (merchant): API (.NET 10), UI (React + Vite) and a MySQL database.

## Running

From the `parking/` folder:

```powershell
docker compose up -d parking-db        # 1. database
docker compose up -d --build parking-api   # 2. API
docker compose up -d --build parking-ui    # 3. UI
```

- API: http://localhost:5101/health
- OpenAPI: http://localhost:5101/openapi/v1.json
- UI: http://localhost:3101
- Database (Workbench): `127.0.0.1:3307`, user and password from `.env`

The passwords are in `parking/.env` (not in Git). The template is `.env.example`.

## Tests

From the root folder of the repository (Docker must be running, because the tests start their own temporary MySQL database):

```powershell
dotnet test ParkingPsp.sln
```
