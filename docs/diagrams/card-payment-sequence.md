# Dijagram sekvenci: plaćanje karticom

Učesnici: korisnik, parking sistem (prodavac), PSP, banka (acquirer).

```mermaid
sequenceDiagram
    autonumber
    actor U as Korisnik
    participant P as Parking
    participant S as PSP
    participant B as Banka

    U->>P: Bira zonu, vozilo i trajanje
    P->>P: Obračun cene, kreira nalog (PENDING_PAYMENT)
    P->>S: POST /transactions (API ključ, HMAC, Idempotency-Key)
    S-->>P: transactionId i PSP payment URL
    P-->>U: Redirect na PSP
    U->>S: Bira plaćanje karticom
    S->>B: Init (MERCHANT_ID, iznos, valuta, STAN, PSP_TIMESTAMP, HMAC)
    B-->>S: PAYMENT_URL i PAYMENT_ID
    S-->>U: Redirect na banku
    U->>B: PAN, CVV, rok važenja, ime (samo kod banke)
    B->>B: Luhn, rok važenja, atomski hold sredstava
    B->>S: Status, STAN, GLOBAL_TRANSACTION_ID, ACQUIRER_TIMESTAMP
    S->>P: Webhook statusa (outbox, retry)
    P->>P: Idempotentno aktivira sesiju (ACTIVE)
    B-->>U: Redirect nazad (samo informativno)
    U->>P: Otvara stranicu statusa
    P-->>U: Status iz baze

    Note over S,B: Fallback: PSP periodično pita banku (MERCHANT_ID + STAN + PSP_TIMESTAMP)
    Note over P,S: Fallback: parking proverava status preko GLOBAL_TRANSACTION_ID
```

## Ključne osobine toka

- Redirect korisnika je samo informativan. Sesiju aktivira potvrđen webhook, a stranica statusa čita stanje iz baze.
- Idempotentnost: `Idempotency-Key` pri inicijalizaciji, jednokratni `PAYMENT_URL` kod banke, `inbox_events` u parkingu.
- Iznos je potpisan (HMAC), vezan za transakciju i ne može se menjati nakon inicijalizacije.
- PAN i CVV postoje samo kod banke. Parking i PSP ih nikad ne vide.
- Webhook ide kroz outbox tabelu uz retry, pa se potvrda ne gubi ako je parking privremeno nedostupan.
