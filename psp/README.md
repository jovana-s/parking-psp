# PSP

Payment Service Provider: API (.NET 10) with server-rendered payment pages and a MySQL database.

## Running

From the `psp/` folder:

```powershell
docker compose up -d psp-db              # 1. database
docker compose up -d --build psp-api     # 2. API
```

- API: http://localhost:5102/health
- OpenAPI: http://localhost:5102/openapi/v1.json
- Database (Workbench): `127.0.0.1:3308`, user and password from `.env`

The passwords are in `psp/.env` (not in Git). The template is `.env.example`.

## Tests

From the root folder of the repository (Docker must be running, because the tests start their own temporary MySQL database):

```powershell
dotnet test ParkingPsp.sln
```
