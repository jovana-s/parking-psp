# Bank

Bank simulator: API (.NET 10), a MySQL database and a mobile app for customers (Expo).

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

## Mobile app

The customer signs in, scans the QR code from the payment page and confirms the payment.

1. Install **Expo Go** (SDK 58) on the phone. The phone and the computer must be on the same Wi-Fi network. On an iPhone, Expo Go and the computer (`npx expo login`) must also be signed in to the same Expo account.
2. Start the bank API, as above or from Visual Studio.
3. Register a customer, from the `bank/api/` folder. The account must be in RSD:

   ```powershell
   dotnet run --project src/Bank.Api -- open-account --currency RSD --balance 10000
   dotnet run --project src/Bank.Api -- register-customer --username ana --full-name "Ana Anic" --password "at least 12 characters" --account-number "from the previous command"
   ```

4. Start the app, from the `bank/mobile/` folder, and scan the code from the terminal with Expo Go (Android) or the camera (iPhone):

   ```powershell
   npm install
   npm start
   ```

The phone does not call the bank directly: the Expo server passes the calls on (`metro.config.js`), so the bank stays closed to the network. For a bank at another address set `EXPO_PUBLIC_BANK_URL`.

To use the bank of the [whole system](../README.md#run-the-whole-system) instead, start the app with:

```powershell
$env:BANK = 'https'; npm start
```

`npm run check` bundles the app without a phone.

## Audit log

Sign-ins, rejected PSP requests, refused refunds and all commands are recorded in the `audit_log` table. This command, from the `bank/api/` folder, checks that nobody changed it:

```powershell
dotnet run --project src/Bank.Api -- verify-audit-log
```

## Tests

From the root folder of the repository (Docker must be running, because the tests start their own temporary MySQL database):

```powershell
dotnet test ParkingPsp.sln
```
