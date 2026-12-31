# System design

## Overview

```mermaid
flowchart TB
    browser[User's browser]
    phone[Bank mobile app - Expo]
    nginx[nginx: TLS, routing; TLS passthrough for the bank]

    subgraph PARKING[Parking system - merchant]
        pui[Parking UI - React]
        papi[Parking API + scheduler]
        pdb[(Parking DB - MySQL)]
        pui --> papi --> pdb
    end

    subgraph PSP[PSP - intermediary]
        sapi[PSP API + pages]
        sdb[(PSP DB - MySQL)]
        sapi --> sdb
    end

    subgraph BANK[Bank - simulator]
        bapi[Bank API + pages: card form, QR code]
        bdb[(Bank DB - MySQL)]
        bapi --> bdb
    end

    mail[Mailpit - SMTP]
    fx[Exchange rates - external API]

    browser --> nginx
    phone --> nginx
    nginx --> PARKING
    nginx --> PSP
    nginx --> BANK
    PARKING -->|requests| PSP
    PSP -.->|webhook| PARKING
    PSP -->|requests| BANK
    BANK -.->|callback| PSP
    PARKING --> mail
    BANK --> fx
```

A solid line is a request, a dashed line is a webhook or a callback. Arrows between the systems show who calls whom: physically, every such call goes through nginx to the host name of the target system.

## Components

| Component | Technology | Responsibility |
|---|---|---|
| Parking UI | React + Vite | Web application adapted to phones: zones, vehicles, starting a session, active sessions, history |
| Parking API | .NET 10 | Zone rules, price calculation, orders, sessions, extensions, webhook reception, notification scheduler |
| PSP API | .NET 10 | Server-rendered pages (payment method choice, waiting page), clients and API keys, transactions, payment method plug-ins, webhook outbox, status check with the bank, refunds |
| Bank API | .NET 10 | Server-rendered pages (card form, QR code display), accounts, cards, single-use payment URL, reservation of funds, IPS QR generator and validator, conversion to RSD, callback to the PSP |
| Mobile app | Expo (React Native) | Bank customer login, QR code scanning with the camera, payment from the logged-in user's account |
| nginx | nginx | Routing by host. Terminates and re-encrypts TLS for Parking and the PSP, passes TLS through unopened for the bank |
| Mailpit | Mailpit | SMTP server for demonstrating email notifications |
| Exchange rates | External API | Rate for conversion to RSD (cached in the bank database) |

## Communication

| From | To | Message | Protection |
|---|---|---|---|
| Parking | PSP | Transaction initialization, status check, refund | HTTPS, HMAC signature with the client's key (`MERCHANT_ID`, `key_id`), `Idempotency-Key` |
| PSP | Parking | Status webhook (through an outbox, with retries) | HTTPS, HMAC signature |
| PSP | Bank | Payment init (PAYMENT_URL and PAYMENT_ID), status check by MERCHANT_ID + STAN + PSP_TIMESTAMP, refund | HTTPS, HMAC signature with the PSP's key (PSP ID, `key_id`) |
| Bank | PSP | Status callback (STAN, GLOBAL_TRANSACTION_ID, ACQUIRER_TIMESTAMP) | HTTPS, HMAC signature |
| Mobile app | Bank | Login, reading QR data, payment confirmation | HTTPS, JWT |
| Parking | Mailpit | Expiry notification emails | SMTP |
| Bank | Exchange rates | Fetching the rate | HTTPS |

The secret itself is never sent: the HMAC signature takes the role of the `MERCHANT_PASSWORD / API_KEY` parameter from the specification.

Each system is a separate origin (e.g. `parking.localhost`, `psp.localhost`, `bank.localhost`) with its own database. The systems communicate only through APIs (loosely coupled).

## Principles

- **Stateless PSP.** All state is in the database, including the keys that protect the form on the payment page, so another PSP instance can be added behind nginx without changing the code.
- **Background jobs without duplication.** The webhook outbox, status checks and transaction expiry take work through `SELECT ... FOR UPDATE SKIP LOCKED`, so a record is never processed twice at the same time, even if another instance is added.
- **Encrypted traffic all the way to the service.** For Parking and the PSP, nginx terminates TLS and opens a new TLS connection to the service, so there is no unencrypted traffic even when the services are on different nodes.
- **Card data only in the bank.** Parking and the PSP never see the PAN and CVV. Neither does nginx: traffic for the bank is forwarded by host name (SNI) without decryption, and TLS ends in the bank itself.
- **Payment method plug-ins.** The PSP has a payment method interface. Card and QR are two plug-ins, and a new one is added without changing the core.

## Running environments

| Environment | What runs | Purpose |
|---|---|---|
| Development | Each system on its own (`parking/`, `psp/`, `bank/`), over HTTP, reachable only from the same computer | Writing and debugging code |
| Whole system | `docker-compose.yml` in the root: all three systems behind nginx, over HTTPS, the PSP in two instances | Demonstration and load tests |

The certificates are signed by a local certificate authority that can sign only names under `localhost`; its key is deleted right after signing.

**Database users.** In the whole system every service signs in to its own database as `app`, with its own password. That user can read, add and change rows, but cannot delete them, change tables or manage users. In `status_history` (Parking), `transaction_events` (PSP) and `audit_log` (bank) it can only read and add, so the history cannot be rewritten through the application. `root` is used only by an administrator: migrations, test data and looking into the databases. In development the service user also runs the migrations, so it has all rights on its own database.

**When a PSP instance stops,** nginx notices that it does not accept the connection and gives the request to the other one. A request that was already sent is not repeated, so nothing is done twice: the payment is finished by the status check instead. The stopped instance gets requests again when it returns.

## Known limitations

- The audit log is in the bank's own database, with a second copy in the log of the container. Whoever has both the database administrator's password and the master key could write a new valid chain, and only the second copy would show it. A real bank sends the log to a separate server at once, reviews it daily and keeps it for at least 12 months.
- The audit log records the address of nginx, not of the client (see the open question below).
- Only the PSP runs in two instances. nginx, Parking, the bank and the databases are single points of failure.
- During development the phone reaches the bank through the Expo server, and that first step inside the local network is HTTP.

## Open questions

- With TLS passthrough the bank sees the address of nginx instead of the driver's. Limiting attempts by IP address in the bank requires the PROXY protocol or another way of passing the original address.
