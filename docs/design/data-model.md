# Data model (main tables)

Detailed view with columns, keys and constraints: [ER diagrams](er-diagrams.md).

Each service has its own MySQL database. The services communicate only through APIs.

## Parking

| Table | Purpose |
|---|---|
| `users` | Users of the parking system |
| `vehicles` | Users' licence plates |
| `zones` | Parking zones and locations |
| `zone_rules` | Min/max duration, billing hours, max number of extensions, extension ban |
| `tariffs` | Price list per zone and time |
| `parking_orders` | Order with a snapshot of the amount and currency (displayed amount = paid amount), payment deadline and payment link |
| `parking_sessions` | Sessions, with a `version` column (optimistic concurrency) |
| `session_extensions` | Extensions linked to the session and the transaction |
| `notification_settings` | Configurable notification time (5 min by default) |
| `scheduled_notifications` | Scheduled notifications, updated when a session is extended |
| `inbox_events` | Idempotent webhook reception |
| `status_history` | Append-only history of status changes of orders, sessions, extensions and refunds |

## PSP

| Table | Purpose |
|---|---|
| `clients` | Clients (merchants), added as seed data |
| `client_api_keys` | Client keys for HMAC signatures (encrypted secret, `key_id` for rotation) |
| `payment_methods` | Catalogue of payment methods (plug-in) |
| `client_payment_methods` | Client's subscription to methods, `active` field (at least one is always active) |
| `transactions` | Transactions |
| `transaction_events` | Append-only history of status changes |
| `bank_requests` | Request to the bank (STAN, PSP_TIMESTAMP), one per transaction |
| `webhook_outbox` | Notifications to clients with retries |
| `data_protection_keys` | Encrypted keys that protect the form on the payment page, shared by all PSP instances |
| `idempotency_keys` | Protection against duplicate submission |
| `refunds` | Refunds |
| `audit_log` | Record of access and events |

## Bank

| Table | Purpose |
|---|---|
| `psp_clients` | PSPs allowed to use the bank (callback and return URL) |
| `psp_client_keys` | PSP keys for HMAC signatures (encrypted secret, `key_id` for rotation) |
| `operators` | Bank administrators and auditors (password and TOTP MFA, account lockout) |
| `customers` | Bank customers (login to the mobile app) |
| `merchants` | Merchants in the bank (the MERCHANT_ID the bank gives to the PSP), linked to their PSP |
| `accounts` | Accounts of the customers and the merchant |
| `cards` | Cards (encrypted PAN, plus a hash for lookup) |
| `payment_requests` | Payment request with a random `payment_id`, deadline and a single attempt |
| `bank_transactions` | Transactions with `global_transaction_id`, approved, declined and refunded |
| `holds` | Reserved funds of approved transactions |
| `qr_payments` | QR payments (IPS content, amount in RSD, payer) |
| `exchange_rates` | Exchange rate cache (QR payments in RSD, accounts in another currency) |
| `refunds` | Transaction reversals |
| `audit_log` | Append-only record of access and administration, each line linked to the previous one by a hash |
| `audit_log_head` | The number and hash of the last line of `audit_log` (a single row) |

## PCI DSS scope decision

PAN and CVV exist only in the bank. Parking and the PSP never see card data, which significantly reduces the PCI scope. The CVV entered in the form is never written to the database or the logs.
