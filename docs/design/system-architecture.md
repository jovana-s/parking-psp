# Dizajn sistema

## Pregled

![Arhitektura sistema](../diagrams/system-architecture.svg)

Isti dijagram u Mermaid formatu (uređuje se kao tekst):

```mermaid
flowchart TB
    browser[Browser korisnika]
    phone[Mobilna aplikacija banke - Expo]
    nginx[nginx: TLS, load balancer, rutiranje]

    subgraph PARKING[Parking sistem - prodavac]
        pui[Parking UI - React]
        papi[Parking API + scheduler]
        pdb[(Parking DB - MySQL)]
        pui --> papi --> pdb
    end

    subgraph PSP[PSP - posrednik]
        sui[PSP UI - izbor placanja, admin]
        s1[PSP API instanca 1]
        s2[PSP API instanca 2]
        sdb[(PSP DB - MySQL)]
        sui --> s1
        s1 --> sdb
        s2 --> sdb
    end

    subgraph BANK[Banka - simulator]
        bui[Bank UI - kartica, QR kod]
        bapi[Bank API]
        bdb[(Bank DB - MySQL)]
        bui --> bapi --> bdb
    end

    mail[Mailpit - SMTP]
    fx[Kursna lista - eksterni API]

    browser --> nginx
    phone --> nginx
    nginx --> PARKING
    nginx --> PSP
    nginx --> BANK
    PARKING -->|zahtevi| PSP
    PSP -.->|webhook| PARKING
    PSP -->|zahtevi| BANK
    BANK -.->|callback| PSP
    PARKING --> mail
    BANK --> fx
```

Puna linija je zahtev, isprekidana je webhook ili callback.

## Komponente

| Komponenta | Tehnologija | Odgovornost |
|---|---|---|
| Parking UI | React + Vite | Zone, vozila, pokretanje sesije, pregled aktivnih sesija, istorija |
| Parking API | .NET 10 | Pravila zona, obračun cene, nalozi, sesije, produženja, prijem webhook-a, scheduler obaveštenja |
| PSP UI | React + Vite | Izbor načina plaćanja, stranica statusa, minimalan admin (klijenti, metode plaćanja) |
| PSP API (2 instance) | .NET 10 | Klijenti i API ključevi, transakcije, plugin za metode plaćanja, outbox webhook-ova, provera statusa kod banke, refundacije |
| Bank UI | React + Vite | Kartična forma i prikaz QR koda |
| Bank API | .NET 10 | Računi, kartice, jednokratni payment URL, rezervacija sredstava, IPS QR generator i validator, konverzija u RSD, callback ka PSP-u |
| Mobilna aplikacija | Expo (React Native) | Prijava klijenta banke, skeniranje QR koda kamerom, plaćanje sa računa ulogovanog korisnika |
| nginx | nginx | TLS, rutiranje po hostu, load balancing PSP instanci, failover |
| Mailpit | Mailpit | SMTP server za demonstraciju email obaveštenja |
| Kursna lista | Eksterni API | Kurs za konverziju u RSD (keširan u bazi banke) |

## Komunikacija

| Od | Ka | Poruka | Zaštita |
|---|---|---|---|
| Parking | PSP | Inicijalizacija transakcije, provera statusa, refundacija | HTTPS, API ključ, HMAC potpis, `Idempotency-Key` |
| PSP | Parking | Webhook o statusu (kroz outbox, uz retry) | HTTPS, HMAC potpis |
| PSP | Banka | Init plaćanja (PAYMENT_URL i PAYMENT_ID), provera statusa po STAN-u | HTTPS, HMAC potpis |
| Banka | PSP | Callback o statusu (STAN, GLOBAL_TRANSACTION_ID, ACQUIRER_TIMESTAMP) | HTTPS, HMAC potpis |
| Mobilna app | Banka | Prijava, čitanje QR podataka, potvrda plaćanja | HTTPS, JWT |
| Parking | Mailpit | Email obaveštenja o isteku | SMTP |
| Banka | Kursna lista | Dohvat kursa | HTTPS |

Svaki sistem je zaseban origin (npr. `parking.localhost`, `psp.localhost`, `bank.localhost`), sa sopstvenom bazom. Sistemi komuniciraju isključivo preko API-ja (loosely coupled).

## Principi

- **Stateless PSP instance.** Sve stanje je u bazi. Dve instance rade iza nginx-a, a ispad jedne se prekriva (`proxy_next_upstream`).
- **Pozadinski poslovi bez dupliranja.** Outbox webhook-ova, provera statusa i istek transakcija uzimaju posao preko `SELECT ... FOR UPDATE SKIP LOCKED`, pa dve instance ne obrađuju isti zapis.
- **Šifrovan saobraćaj do samog servisa.** TLS ne staje na nginx-u, već se nastavlja do servisa. Time nema nešifrovanog saobraćaja ni kad su servisi na različitim čvorovima.
- **Kartični podaci samo u banci.** Parking i PSP nikad ne vide PAN i CVV.
- **Plugin za metode plaćanja.** PSP ima interfejs metode plaćanja. Kartica i QR su dva plugina, a novi se dodaje bez izmene jezgra.

## Raspodela po čvorovima

Specifikacija traži da se sistem pokrene na minimum 2 računara ili u cloud-u. Plan:

| Čvor | Sadržaj |
|---|---|
| Čvor A | nginx, parking (UI, API, DB), banka (UI, API, DB), PSP instanca 1, PSP DB |
| Čvor B | PSP instanca 2 (i po potrebi Mailpit) |

Za razvoj se sve pokreće jednim Docker Compose fajlom na jednom računaru. Za demonstraciju se Compose deli u dva fajla, po jedan za svaki čvor (drugi računar ili jeftin cloud VM).

## Poznata ograničenja

- nginx i baze (po jedna instanca) su jedinstvene tačke otkaza. Replikacija baza i redundantan nginx nisu u obimu rada.
- Visoka dostupnost se odnosi na sloj PSP aplikacije, odnosno na ispad jedne instance.

## Otvorena pitanja

- Da li dva Docker čvora na jednoj mašini ispunjavaju zahtev "2 računara", ili profesor traži fizički odvojene mašine ili cloud (vidi `decisions.md`).
- HTTPS za mobilnu aplikaciju na lokalnoj mreži: mkcert CA instaliran na telefon ili tunel.
