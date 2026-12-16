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

- **Stateless PSP.** All state is in the database, so another PSP instance can be added behind nginx without changing the code.
- **Background jobs without duplication.** The webhook outbox, status checks and transaction expiry take work through `SELECT ... FOR UPDATE SKIP LOCKED`, so a record is never processed twice at the same time, even if another instance is added.
- **Encrypted traffic all the way to the service.** For Parking and the PSP, nginx terminates TLS and opens a new TLS connection to the service, so there is no unencrypted traffic even when the services are on different nodes.
- **Card data only in the bank.** Parking and the PSP never see the PAN and CVV. Neither does nginx: traffic for the bank is forwarded by host name (SNI) without decryption, and TLS ends in the bank itself.
- **Payment method plug-ins.** The PSP has a payment method interface. Card and QR are two plug-ins, and a new one is added without changing the core.

## Distribution across nodes

The specification requires the system to run on at least 2 computers or in the cloud. Plan:

| Node | Content |
|---|---|
| Node A | nginx, parking (UI, API, DB), Mailpit |
| Node B | PSP (API, DB), bank (API, DB) |

For development everything runs from a single Docker Compose file on one computer. For the demonstration, Compose is split into two files, one per node (a second computer or an inexpensive cloud VM).

## Known limitations

- Every component runs as a single instance, so each of them is a single point of failure. High availability and database replication are out of scope.

## Open questions

- With TLS passthrough the bank sees the address of nginx instead of the driver's. Limiting attempts by IP address in the bank requires the PROXY protocol or another way of passing the original address.
- Whether two Docker nodes on one machine satisfy the "2 computers" requirement, or the professor expects physically separate machines or the cloud.
- HTTPS for the mobile app on the local network: an mkcert CA installed on the phone, or a tunnel.
