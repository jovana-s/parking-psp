# Model podataka: ER dijagrami

Tri sistema imaju tri odvojene MySQL baze. Veze između baza su logičke (pamte se ID-jevi, ali nema stranih ključeva preko baza), a svaki sistem svoju bazu menja samo sam.

Slike (`docs/diagrams/er-*.svg` i `.png`) generiše skripta `scripts/er_to_graphviz.py` iz Mermaid blokova ispod. Posle izmene modela pokreni je ponovo (potreban je Graphviz).

Opšte konvencije: ID-jevi su UUID, vremena su u UTC, iznosi su `decimal(18,2)` uz obaveznu valutu. `PK` je primarni ključ, `FK` strani ključ, `UK` jedinstveni ključ. Komentar `UK sa ...` znači složeni jedinstveni indeks.

## Parking baza

![ER dijagram: Parking baza](../diagrams/er-parking.svg)

Mermaid izvor (iz njega se generiše slika):

```mermaid
erDiagram
    users ||--o{ vehicles : "poseduje"
    users ||--o{ parking_sessions : "pokreće"
    users ||--|| notification_settings : "podešava"
    vehicles ||--o{ parking_sessions : "parkirano"
    zones ||--o{ parking_sessions : "u zoni"
    zones ||--|| zone_rules : "pravila"
    zones ||--o{ tariffs : "cenovnik"
    parking_sessions ||--o{ parking_orders : "plaćeno nalogom"
    parking_sessions ||--o{ session_extensions : "produženja"
    parking_orders ||--o| session_extensions : "za produženje"
    parking_sessions ||--o| scheduled_notifications : "obaveštenje"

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
        string plate "UK sa user_id"
        string label
    }
    zones {
        uuid id PK
        string code UK
        string name
        string kind "ZONE ili LOCATION"
        string currency
        bool is_active
    }
    zone_rules {
        uuid zone_id PK, FK
        int min_minutes
        int max_minutes
        int step_minutes "dozvoljeni intervali"
        time billing_start
        time billing_end
        string billing_days
        bool extension_allowed
        int max_extensions
        int max_extension_minutes
    }
    tariffs {
        uuid id PK
        uuid zone_id FK
        string days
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
        datetime ends_at "trenutni istek"
        int extensions_count
        int version "optimistic lock"
        uuid open_vehicle_key UK "generisana kolona, jedna otvorena sesija po vozilu"
    }
    parking_orders {
        uuid id PK
        string merchant_order_id UK
        uuid session_id FK
        string order_type "NEW ili EXTENSION"
        decimal amount "snapshot cene"
        string currency
        int duration_minutes
        string status "PENDING_PAYMENT, PAID, FAILED, EXPIRED"
        string idempotency_key UK
        string psp_transaction_id UK "logička veza ka PSP-u"
        string global_transaction_id
        datetime expires_at
        datetime paid_at
        string refund_status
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
        uuid pending_session_key UK "generisana kolona, jedno PENDING produženje po sesiji"
    }
    notification_settings {
        uuid user_id PK, FK
        int minutes_before "podrazumevano 5"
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
        string event_id UK "ID događaja iz PSP-a"
        string psp_transaction_id
        string event_type
        datetime received_at
        datetime processed_at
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

## PSP baza

![ER dijagram: PSP baza](../diagrams/er-psp.svg)

Mermaid izvor (iz njega se generiše slika):

```mermaid
erDiagram
    clients ||--o{ portal_users : "ima"
    clients ||--o{ client_api_keys : "izdati ključevi"
    clients ||--o{ client_payment_methods : "pretplata"
    payment_methods ||--o{ client_payment_methods : "nudi se"
    clients ||--o{ transactions : "kreira"
    payment_methods ||--o{ transactions : "plaćeno metodom"
    transactions ||--o{ transaction_events : "istorija"
    transactions ||--o{ bank_requests : "šalje"
    transactions ||--o{ webhook_outbox : "obaveštava"
    transactions ||--o{ refunds : "refundirano"
    clients ||--o{ idempotency_keys : "šalje"

    clients {
        uuid id PK
        string merchant_id UK "javni ID prodavca"
        string name
        string status
        string success_url
        string failed_url
        string error_url
        string webhook_url
        string webhook_secret_enc "AES-GCM"
    }
    portal_users {
        uuid id PK
        uuid client_id FK "null za super admina"
        string email UK
        string password_hash
        string role "SUPER_ADMIN ili CLIENT"
        bool must_change_password
        string mfa_secret_enc
        bool mfa_enabled
        int failed_attempts
        datetime locked_until
    }
    client_api_keys {
        uuid id PK
        uuid client_id FK
        string key_prefix UK
        string key_hash "čuva se samo hash"
        string status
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
        bool active "uvek bar jedna aktivna"
        string config_enc "šifrovana konfiguracija"
        datetime subscribed_at
    }
    transactions {
        uuid id PK
        uuid client_id FK
        string merchant_order_id "UK sa client_id"
        uuid payment_method_id FK
        decimal amount
        string currency
        string amount_hmac "potpis iznosa"
        string status "INITIATED, AWAITING_PAYMENT, SUCCESS, FAILED, EXPIRED, ERROR, REFUND_PENDING, REFUNDED"
        datetime merchant_timestamp
        datetime psp_timestamp
        string global_transaction_id UK
        datetime acquirer_timestamp
        datetime expires_at
        datetime next_check_at "za proveru statusa"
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
        uuid transaction_id FK
        string bank_merchant_id
        string stan "UK sa bank_merchant_id i psp_timestamp"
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
        decimal amount
        string reason
        string status "REQUESTED, PENDING, COMPLETED, FAILED"
        string idempotency_key UK
        string bank_refund_id
        datetime requested_at
        datetime completed_at
    }
    idempotency_keys {
        uuid id PK
        uuid client_id FK
        string idem_key "UK sa client_id"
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

## Banka baza

![ER dijagram: Banka baza](../diagrams/er-bank.svg)

Mermaid izvor (iz njega se generiše slika):

```mermaid
erDiagram
    customers ||--o{ accounts : "poseduje"
    accounts ||--o{ cards : "ima"
    merchants ||--|| accounts : "prima uplate na"
    merchants ||--o{ payment_requests : "prima zahteve"
    payment_requests ||--o| bank_transactions : "rezultat"
    payment_requests ||--o| qr_payments : "QR za zahtev"
    accounts ||--o{ bank_transactions : "platilac"
    cards |o--o{ bank_transactions : "korišćena kartica"
    bank_transactions ||--|| holds : "rezerviše"
    accounts ||--o{ holds : "rezervacije"
    bank_transactions ||--o| refunds : "poništeno"
    exchange_rates ||--o{ qr_payments : "konverzija"
    customers |o--o{ qr_payments : "platio"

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
        uuid customer_id FK "null za račun prodavca"
        string account_number UK
        string currency
        decimal balance
        decimal reserved "rezervisana sredstva"
        string account_type "CUSTOMER ili MERCHANT"
        int version
    }
    cards {
        uuid id PK
        uuid account_id FK
        binary pan_enc "AES-GCM"
        string pan_hash UK "HMAC za pretragu"
        string last4
        string holder_name
        int expiry_month
        int expiry_year
        string brand
        string status
    }
    merchants {
        uuid id PK
        string merchant_id UK "ID koji banka daje PSP-u"
        string name
        uuid account_id FK, UK
        string hmac_secret_enc
        string status
    }
    payment_requests {
        uuid id PK
        string payment_id UK
        uuid merchant_ref FK
        string stan "UK sa merchant_ref i psp_timestamp"
        datetime psp_timestamp
        decimal amount
        string currency
        string pay_method "CARD ili QR"
        string status "CREATED, IN_PROGRESS, COMPLETED, FAILED, EXPIRED"
        datetime expires_at
        int attempts "najviše 1"
        datetime used_at
    }
    bank_transactions {
        uuid id PK
        string global_transaction_id UK
        uuid payment_request_id FK, UK
        uuid payer_account_id FK
        uuid card_id FK "null za QR"
        decimal amount
        string currency
        string status "APPROVED, DECLINED, REFUNDED"
        string decline_reason
        datetime acquirer_timestamp
    }
    holds {
        uuid id PK
        uuid account_id FK
        uuid bank_transaction_id FK, UK
        decimal amount
        string status "ACTIVE ili RELEASED"
        datetime created_at
        datetime released_at
    }
    qr_payments {
        uuid id PK
        uuid payment_request_id FK, UK
        string ips_payload "IPS NBS sadržaj QR koda"
        decimal amount_rsd
        uuid exchange_rate_id FK
        uuid payer_customer_id FK "null dok se ne plati"
        string status "GENERATED, PAID, EXPIRED"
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
        uuid bank_transaction_id FK, UK
        decimal amount
        string status
        string idempotency_key UK
        datetime created_at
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

## Logičke veze između baza

| Iz | Ka | Veza |
|---|---|---|
| `parking.parking_orders.psp_transaction_id` | `psp.transactions.id` | Isti ID transakcije |
| `parking.parking_orders.merchant_order_id` | `psp.transactions.merchant_order_id` | Prodavčev ID naloga, jedinstven po klijentu |
| `psp.clients.merchant_id` | `psp.client_api_keys` (parking čuva ključ) | Identifikacija i autentifikacija klijenta |
| `psp.bank_requests.bank_payment_id` | `bank.payment_requests.payment_id` | Veza PSP zahteva i bankinog zahteva |
| `psp.bank_requests.bank_merchant_id` + `stan` + `psp_timestamp` | `bank.payment_requests` | Provera statusa kad nema odgovora |
| `psp.transactions.global_transaction_id` | `bank.bank_transactions.global_transaction_id` | Konačan ishod, provera preko PSP-a |

## Ograničenja koja rešavaju specijalne slučajeve

| Ograničenje | Šta sprečava |
|---|---|
| `parking_orders.merchant_order_id` UK, `idempotency_key` UK | Dvostruki klik na dugme za plaćanje (slučaj 4) |
| `psp.idempotency_keys (client_id, idem_key)` UK | Dupla inicijalizacija transakcije istog klijenta |
| `psp.transactions (client_id, merchant_order_id)` UK | Dve transakcije za isti nalog |
| `bank_requests (bank_merchant_id, stan, psp_timestamp)` UK | Dupli zahtev banci, osnova za proveru statusa (slučaj 2) |
| `bank_transactions.payment_request_id` UK, `holds.bank_transaction_id` UK | Dvostruka naplata po istom zahtevu |
| `payment_requests.attempts` najviše 1, prelaz statusa kroz uslovni `UPDATE ... WHERE status = 'CREATED'` | Jedan pokušaj po payment URL-u |
| `accounts`: `UPDATE ... SET reserved = reserved + :iznos WHERE balance - reserved >= :iznos` | Konkurentno plaćanje sa istog računa (slučaj 8) |
| `session_extensions.pending_session_key` UK (generisana kolona) | Dva paralelna produženja iste sesije (slučaj 6) |
| `parking_sessions.version` | Istovremena izmena iste sesije |
| `parking_sessions.open_vehicle_key` UK (generisana kolona) | Dve otvorene sesije za isto vozilo |
| `inbox_events.event_id` UK, `webhook_outbox.event_id` UK | Dupla obrada istog webhook-a (slučaj 5) |

Indeksi za pozadinske poslove (uz `SELECT ... FOR UPDATE SKIP LOCKED`): `transactions (status, next_check_at)`, `webhook_outbox (status, next_attempt_at)`, `scheduled_notifications (status, notify_at)`.

## Napomene

- **Kartični podaci.** PAN se čuva samo u banci: šifrovan (`pan_enc`, AES-GCM) i uz keyed hash (`pan_hash`) za pretragu. Prikazuje se samo maskiran (`last4`).
- **CVV.** CVV se ne čuva nigde. Banka ga proverava izračunavanjem iz PAN-a i roka važenja pomoću tajnog ključa (kao pravi issuer-i), a test kartice se generišu istim algoritmom.
- **Tajne.** `webhook_secret_enc`, `hmac_secret_enc`, `mfa_secret_enc` i `config_enc` su šifrovani, ključevi se čuvaju van baze. API ključevi i lozinke čuvaju se samo kao hash.
- **Audit log.** Append-only, svaki zapis sadrži hash prethodnog (`prev_hash`), što otkriva naknadne izmene.
