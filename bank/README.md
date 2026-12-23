# Bank

Bank simulator: API (.NET 10) and a MySQL database.

## Running

From the `bank/` folder:

```powershell
docker compose up -d bank-db              # 1. database
docker compose up -d --build bank-api     # 2. API
```

- API: http://localhost:5103/health
- OpenAPI: http://localhost:5103/openapi/v1.json
- Database (Workbench): `127.0.0.1:3309`, user and password from `.env`

The passwords are in `bank/.env` (not in Git). The template is `.env.example`.

## Tests

From the root folder of the repository (Docker must be running, because the tests start their own temporary MySQL database):

```powershell
dotnet test ParkingPsp.sln
```
