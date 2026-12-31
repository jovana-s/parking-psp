# Data model: ER diagrams

The three systems have three separate MySQL databases. Relations between databases are logical (IDs are stored, but there are no foreign keys across databases), and each system changes only its own database.

General conventions: IDs are UUIDs, times are in UTC, amounts are `decimal(18,2)` with a mandatory currency. `PK` is a primary key, `FK` a foreign key, `UK` a unique key. The comment `UK with ...` means a composite unique index.

## Parking database

```mermaid
erDiagram
    users ||--o{ vehicles : "owns"
    users ||--o{ parking_sessions : "starts"
    users ||--|| notification_settings : "configures"
    vehicles ||--o{ parking_sessions : "parked"
    zones ||--o{ parking_sessions : "in zone"
    zones ||--|| zone_rules : "rules"
    zones ||--o{ tariffs : "price list"
    parking_sessions ||--o{ parking_orders : "paid by order"
    parking_sessions ||--o{ session_extensions : "extensions"
    parking_orders ||--o| session_extensions : "for extension"
    parking_sessions ||--o| scheduled_notifications : "notification"
    parking_sessions ||--o{ status_history : "history"

    users {
        uuid id PK
        string email UK
        string password_hash
        string full_name
        datetime created_at
    }
    vehicles {
        uuid id PK
        uuid user_id FK
        string plate "UK with user_id"
    }
    zones {
        uuid id PK
        string code UK
        string name
        string kind "ZONE or LOCATION"
        string currency
        string time_zone_id "billing times are local"
        bool is_active
    }
    zone_rules {
        uuid zone_id PK, FK
        int min_minutes
        int max_minutes
        int step_minutes "allowed steps"
        time billing_start
        time billing_end
        int billing_days "day-of-week mask"
        bool extension_allowed
        int max_extensions
        int max_extension_minutes
    }
    tariffs {
        uuid id PK
        uuid zone_id FK
        int days "day-of-week mask"
        time time_from
        time time_to
        decimal price
        int unit_minutes
        string currency
    }
    parking_sessions {
        uuid id PK
        uuid user_id FK
        uuid vehicle_id FK
        uuid zone_id FK
        string status "PENDING, ACTIVE, EXPIRED, CANCELLED"
        datetime starts_at
        datetime ends_at "current expiry"
        int extensions_count
        int version "optimistic lock"
        uuid open_vehicle_key UK "generated column, one open session per vehicle"
        datetime created_at
    }
    parking_orders {
        uuid id PK
        string merchant_order_id UK
        uuid session_id FK
        string order_type "NEW or EXTENSION"
        decimal amount "price snapshot"
        string currency
        int duration_minutes
        string status "PENDING_PAYMENT, PAID, FAILED, EXPIRED"
        string idempotency_key UK
        string psp_transaction_id UK "logical link to the PSP"
        string payment_url "returned again on a repeated click"
        string global_transaction_id "null until confirmed"
        datetime expires_at "payment deadline"
        datetime paid_at "ACQUIRER_TIMESTAMP"
        datetime next_check_at "for status checks"
        string refund_status "NONE, REQUESTED, COMPLETED, FAILED"
        string refund_idempotency_key UK "null until requested, new for each attempt"
        datetime created_at
    }
    session_extensions {
        uuid id PK
        uuid session_id FK
        uuid order_id FK, UK
        int added_minutes
        datetime ends_at_before
        datetime ends_at_after
        string status "PENDING, APPLIED, REJECTED, REFUNDED"
        datetime initiated_at
        datetime resolved_at
        uuid pending_session_key UK "generated column, one PENDING extension per session"
    }
    notification_settings {
        uuid user_id PK, FK
        int minutes_before "default 5"
        bool email_enabled
        bool in_app_enabled
    }
    scheduled_notifications {
        uuid id PK
        uuid session_id FK, UK
        uuid user_id FK
        datetime notify_at
        datetime session_ends_at
        string status "SCHEDULED, SENT, CANCELLED, FAILED"
        datetime sent_at
        datetime read_at
    }
    inbox_events {
        uuid id PK
        string event_id UK "event ID from the PSP"
        string merchant_order_id "finds the order"
        string psp_transaction_id
        string event_type
        datetime received_at
        datetime processed_at
    }
    status_history {
        bigint id PK
        uuid session_id FK
        string entity_type "ORDER, SESSION, EXTENSION, REFUND"
        uuid entity_id
        string from_status
        string to_status
        string source "PSP_WEBHOOK, STATUS_CHECK, SYSTEM, USER"
        string details
        datetime occurred_at
    }
```

## PSP database

```mermaid
erDiagram
    clients ||--o{ client_api_keys : "issued keys"
    clients ||--o{ client_payment_methods : "subscription"
    payment_methods ||--o{ client_payment_methods : "offered"
    clients ||--o{ transactions : "creates"
    payment_methods |o--o{ transactions : "paid by method"
    transactions ||--o{ transaction_events : "history"
    transactions ||--o| bank_requests : "sends"
    transactions ||--o{ webhook_outbox : "notifies"
    transactions ||--o{ refunds : "refunded"
    clients ||--o{ idempotency_keys : "sends"

    clients {
        uuid id PK
        string merchant_id UK "merchant's public ID"
        string name
        string status
        string success_url
        string failed_url
        string error_url
        string webhook_url
        string webhook_secret_enc "AES-GCM"
    }
    client_api_keys {
        uuid id PK
        uuid client_id FK
        string key_id UK "sent in X-Key-Id"
        string secret_enc "AES-GCM, needed to verify HMAC"
        string status "ACTIVE or REVOKED"
        datetime created_at
        datetime expires_at
        datetime last_used_at
    }
    payment_methods {
        uuid id PK
        string code UK "CARD, QR_IPS"
        string plugin_key
        string display_name
        bool enabled
    }
    client_payment_methods {
        uuid client_id PK, FK
        uuid payment_method_id PK, FK
        bool active "at least one always active"
        string config_enc "encrypted configuration"
        datetime subscribed_at
    }
    transactions {
        uuid id PK
        uuid client_id FK
        string merchant_order_id "UK with client_id"
        uuid payment_method_id FK "null until chosen, then locked"
        decimal amount
        string currency
        string amount_hmac "amount signature"
        string status "INITIATED, AWAITING_PAYMENT, SUCCESS, FAILED, EXPIRED, ERROR, REFUND_PENDING, REFUNDED"
        datetime merchant_timestamp
        datetime psp_timestamp
        string global_transaction_id UK "null until confirmed"
        datetime acquirer_timestamp
        datetime expires_at "payment deadline"
        datetime next_check_at "for status checks"
        int version
    }
    transaction_events {
        bigint id PK
        uuid transaction_id FK
        string from_status
        string to_status
        string source "BANK_CALLBACK, RECONCILER, SYSTEM, USER"
        string details
        datetime occurred_at
    }
    bank_requests {
        uuid id PK
        uuid transaction_id FK, UK "one bank payment per transaction"
        string bank_merchant_id
        string stan "UK with bank_merchant_id and psp_timestamp"
        datetime psp_timestamp
        string bank_payment_id
        string payment_url
        string status
        int attempts
    }
    webhook_outbox {
        uuid id PK
        uuid transaction_id FK
        uuid client_id FK
        string event_type
        string event_id UK
        string payload
        string signature
        string status "PENDING, DELIVERED, FAILED"
        int attempts
        datetime next_attempt_at
        datetime delivered_at
    }
    refunds {
        uuid id PK
        uuid transaction_id FK
        uuid idempotency_key UK "set by the merchant"
        decimal amount
        string currency
        string reason
        string status "PENDING, COMPLETED, FAILED"
        string failure_reason
        datetime requested_at
        datetime completed_at
        datetime next_attempt_at "null once finished"
    }
    idempotency_keys {
        uuid id PK
        uuid client_id FK
        string idem_key "UK with client_id"
        string request_hash
        int response_status
        string response_body
        uuid transaction_id
        datetime expires_at
    }
    audit_log {
        bigint id PK
        datetime occurred_at
        string actor
        string action
        string entity
        string details
        string prev_hash
        string hash
    }
```

## Bank database

```mermaid
erDiagram
    psp_clients ||--o{ psp_client_keys : "issued keys"
    psp_clients ||--o{ merchants : "represents"
    customers |o--o{ accounts : "owns"
    accounts ||--o{ cards : "has"
    merchants |o--|| accounts : "receives payments on"
    merchants ||--o{ payment_requests : "receives requests"
    payment_requests ||--o| bank_transactions : "result"
    payment_requests ||--o| qr_payments : "QR for request"
    accounts |o--o{ bank_transactions : "payer"
    cards |o--o{ bank_transactions : "card used"
    bank_transactions ||--o| holds : "reserves"
    accounts ||--o{ holds : "reservations"
    bank_transactions ||--o| refunds : "reversed"
    exchange_rates |o--o{ qr_payments : "conversion"
    exchange_rates |o--o{ bank_transactions : "conversion"
    customers |o--o{ qr_payments : "paid by"

    psp_clients {
        uuid id PK
        string psp_id UK "ID the bank gives to the PSP"
        string name
        string callback_url
        string return_url "where the driver is sent back"
        string callback_secret_enc "AES-GCM, signs callbacks"
        string status
    }
    psp_client_keys {
        uuid id PK
        uuid psp_client_id FK
        string key_id UK "sent in X-Key-Id"
        string secret_enc "AES-GCM, needed to verify HMAC"
        string status "ACTIVE or REVOKED"
        datetime created_at
        datetime expires_at
        datetime last_used_at
    }
    operators {
        uuid id PK
        string username UK
        string password_hash
        string role "ADMIN or AUDITOR"
        string mfa_secret_enc "TOTP"
        bool mfa_enabled
        int failed_attempts
        datetime locked_until
        datetime last_login_at
    }
    customers {
        uuid id PK
        string username UK
        string password_hash
        string full_name
        int failed_attempts
        datetime locked_until
    }
    accounts {
        uuid id PK
        uuid customer_id FK "null for the merchant's account"
        string account_number UK
        string currency
        decimal balance
        decimal reserved "reserved funds"
        string account_type "CUSTOMER or MERCHANT"
        int version
    }
    cards {
        uuid id PK
        uuid account_id FK
        binary pan_enc "AES-GCM"
        string pan_hash UK "HMAC for lookup"
        string last4
        string holder_name
        int expiry_month
        int expiry_year
        string brand
        string status
    }
    merchants {
        uuid id PK
        uuid psp_client_id FK
        string merchant_id UK "different from the MERCHANT_ID in the PSP"
        string name
        uuid account_id FK, UK
        string status
    }
    payment_requests {
        uuid id PK
        string payment_id UK "random, at least 128 bits, part of PAYMENT_URL"
        uuid merchant_ref FK
        string stan "UK with merchant_ref and psp_timestamp"
        datetime psp_timestamp
        decimal amount
        string currency
        string pay_method "CARD or QR"
        string status "CREATED, IN_PROGRESS, COMPLETED, FAILED, EXPIRED"
        datetime expires_at "payment deadline"
        int attempts "at most 1"
        datetime used_at
    }
    bank_transactions {
        uuid id PK
        string global_transaction_id UK
        uuid payment_request_id FK, UK
        uuid payer_account_id FK "null if the card is unknown"
        uuid card_id FK "null for QR or an unknown card"
        uuid exchange_rate_id FK "null without conversion"
        decimal amount
        string currency
        string status "APPROVED, DECLINED, REFUNDED"
        string decline_reason
        datetime acquirer_timestamp
    }
    holds {
        uuid id PK
        uuid account_id FK
        uuid bank_transaction_id FK, UK "only for approved transactions"
        decimal amount "in the account currency"
        string status "ACTIVE or RELEASED"
        datetime created_at
        datetime released_at
    }
    qr_payments {
        uuid id PK
        uuid payment_request_id FK, UK
        string payment_reference UK "reference in the RO tag, model 97"
        string ips_payload "IPS NBS content of the QR code"
        decimal amount_rsd
        uuid exchange_rate_id FK "null if already in RSD"
        uuid payer_customer_id FK "null until paid"
        string status "GENERATED, PAID, DECLINED, EXPIRED"
        datetime expires_at
        datetime paid_at
    }
    exchange_rates {
        uuid id PK
        string base_currency
        string quote_currency
        decimal rate
        string source
        datetime fetched_at
    }
    refunds {
        uuid id PK
        uuid bank_transaction_id FK, UK "only accepted refunds are saved"
        decimal amount
        string currency
        string reason
        uuid idempotency_key UK
        datetime completed_at
    }
    audit_log {
        bigint id PK "1, 2, 3... without gaps"
        datetime occurred_at
        string actor "who"
        string action "what"
        string target "to what"
        bool succeeded
        string origin "from where"
        string details "e.g. reason of a refusal"
        string previous_hash
        string hash "HMAC of the line and previous_hash"
    }
    audit_log_head {
        int id PK "always 1"
        bigint last_entry_id
        string last_hash
    }
```

## Logical relations between databases

| From | To | Relation |
|---|---|---|
| `parking.parking_orders.psp_transaction_id` | `psp.transactions.id` | Same transaction ID |
| `parking.parking_orders.merchant_order_id` | `psp.transactions.merchant_order_id` | Merchant's order ID, unique per client |
| Parking configuration (`MERCHANT_ID`, key ID and secret) | `psp.clients.merchant_id`, `psp.client_api_keys.key_id` | Client identification and authentication |
| PSP configuration (PSP ID, key ID and secret) | `bank.psp_clients.psp_id`, `bank.psp_client_keys.key_id` | PSP identification and authentication |
| `psp.bank_requests.bank_merchant_id` | `bank.merchants.merchant_id` | Merchant known to the bank |
| `parking.inbox_events.event_id` | `psp.webhook_outbox.event_id` | Same webhook event |
| `psp.bank_requests.bank_payment_id` | `bank.payment_requests.payment_id` | Links the PSP request and the bank request |
| `psp.bank_requests.bank_merchant_id` + `stan` + `psp_timestamp` | `bank.payment_requests` | Status check when there is no response |
| `psp.transactions.global_transaction_id` | `bank.bank_transactions.global_transaction_id` | Final outcome, checked through the PSP |

## Constraints that solve special cases

| Constraint | What it prevents |
|---|---|
| `parking_orders.merchant_order_id` UK, `idempotency_key` UK | Double click on the payment button (case 4) |
| `psp.idempotency_keys (client_id, idem_key)` UK | Duplicate transaction initialization by the same client |
| `psp.transactions (client_id, merchant_order_id)` UK | Two transactions for the same order |
| `bank_requests (bank_merchant_id, stan, psp_timestamp)` UK | Duplicate request to the bank, basis for the status check (case 2) |
| `bank_requests.transaction_id` UK, payment method locked by a conditional `UPDATE ... WHERE status = 'INITIATED'` | Two valid bank links for the same transaction, e.g. card and QR (case 4) |
| `bank_transactions.payment_request_id` UK, `holds.bank_transaction_id` UK | Double charge for the same request |
| `payment_requests.attempts` at most 1, status transition through a conditional `UPDATE ... WHERE status = 'CREATED'` | More than one attempt per payment URL |
| `accounts`: `UPDATE ... SET reserved = reserved + :amount WHERE balance - reserved >= :amount` | Overdraft by concurrent payments from the same account (case 8). The merchant's account row is not updated, so payments to the same merchant do not wait for each other |
| `psp.refunds.idempotency_key` UK | Two refunds from one repeated request |
| `bank.refunds.bank_transaction_id` UK, `idempotency_key` UK | Returning the money twice for the same transaction |
| `session_extensions.pending_session_key` UK (generated column) | Two parallel extensions of the same session (case 6) |
| `parking_sessions.version` | Concurrent modification of the same session |
| `parking_sessions.open_vehicle_key` UK (generated column) | Two open sessions for the same vehicle |
| `inbox_events.event_id` UK, `webhook_outbox.event_id` UK | Processing the same webhook twice (case 5) |

Indexes for background jobs (with `SELECT ... FOR UPDATE SKIP LOCKED`): `transactions (next_check_at)`, `parking_orders (status, next_check_at)`, `webhook_outbox (status, next_attempt_at)`, `scheduled_notifications (status, notify_at)`.

## Notes

- **Card data.** The PAN is stored only in the bank: encrypted (`pan_enc`, AES-GCM) and with a keyed hash (`pan_hash`) for lookup. It is displayed only masked (`last4`).
- **CVV.** The CVV is not stored anywhere. The bank verifies it by computing it from the PAN and the expiry date with a secret key (as real issuers do), and test cards are generated with the same algorithm.
- **Secrets.** All `*_enc` columns are encrypted with AES-GCM, and the encryption keys are kept outside the database. Secrets used for HMAC cannot be stored as a hash, because the original value is needed to verify a signature. Passwords are stored only as hashes.
- **Key rotation.** A client can have two active keys at the same time (`key_id` tells which one was used), so a key can be replaced without downtime.
- **Status history and audit log.** `status_history` and `transaction_events` record state transitions in the same database transaction as the change itself. The audit log records access and security events.
- **Audit log (bank).** Append-only, and the database user of the service cannot change its lines. Each line contains the hash of the previous one, so a line that is changed, removed or inserted later breaks the chain. The hash is an HMAC with a key that is not in the database, so the chain cannot be computed again after a change. `audit_log_head` remembers the last line: it shows lines missing at the end, and its lock makes simultaneous events wait for each other. The log contains access and administration (sign-ins, rejected PSP requests, refused refunds, commands), and payments have their own tables, so payments never wait for this lock.
