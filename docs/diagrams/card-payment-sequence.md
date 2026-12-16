# Sequence diagram: card payment

Participants: the driver (browser), the parking system (merchant), the PSP and the bank (acquirer). Payment confirmation and the driver's return are two separate flows: the session is activated only by the confirmation sent directly between the servers.

## 1. Initialization and payment

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant S as PSP
    participant B as Bank

    U->>P: Chooses zone, vehicle and duration
    P-->>U: Price and zone rules
    U->>P: Pay (displayed price, Idempotency-Key)
    P->>P: Checks the rules and calculates the price again

    alt Price has changed
        P-->>U: 409 with the new price, flow stops
    else Price is the same
        P->>P: Saves order (PENDING_PAYMENT)<br/>and session (PENDING),<br/>locks amount and deadline
        P->>S: Init (MERCHANT_ID, MERCHANT_ORDER_ID, amount,<br/>currency, deadline, HMAC, Idempotency-Key)
        S->>S: Verifies the signature,<br/>saves the transaction (INITIATED)
        S-->>P: Transaction ID and payment link
        P-->>U: Redirect to the PSP
    end

    U->>S: Opens the link
    S-->>U: Active payment methods
    U->>S: Chooses card
    S->>S: Locks the method,<br/>saves STAN (AWAITING_PAYMENT)
    S->>B: Init (MERCHANT_ID, amount, currency,<br/>STAN, PSP_TIMESTAMP, deadline, HMAC)
    B->>B: Authenticates the PSP,<br/>checks the merchant
    B-->>S: PAYMENT_URL and PAYMENT_ID
    S-->>U: Redirect to PAYMENT_URL

    U->>B: Opens the form
    B-->>U: Form with a read-only amount and card logos
    loop Until the data is filled in correctly
        U->>B: PAN, CVV, MM/YY, name
        B-->>U: Format error (Luhn, date), attempt not used
    end
    U->>B: Correctly filled data
    B->>B: Uses the only attempt,<br/>checks card and deadline,<br/>reserves funds atomically
    Note over B: The outcome is APPROVED or DECLINED<br/>and never changes
```

The `MERCHANT_ID` that Parking sends to the PSP and the `MERCHANT_ID` that the PSP sends to the bank are different identifiers.

## 2. Payment confirmation (server to server)

```mermaid
sequenceDiagram
    autonumber
    participant P as Parking
    participant S as PSP
    participant B as Bank

    B->>S: Callback (status, STAN, GLOBAL_TRANSACTION_ID,<br/>ACQUIRER_TIMESTAMP, HMAC)
    S->>S: In one DB transaction updates the status<br/>and writes the webhook to the outbox
    S-->>B: 200 OK
    S->>P: Webhook (MERCHANT_ORDER_ID, status, amount, currency,<br/>GLOBAL_TRANSACTION_ID, ACQUIRER_TIMESTAMP, HMAC)
    P->>P: Checks signature, duplicate event,<br/>amount and currency

    alt SUCCESS and the paid time is still running
        P->>P: Order PAID, session ACTIVE<br/>from ACQUIRER_TIMESTAMP,<br/>schedules the notification
    else SUCCESS, but the paid time has passed
        P->>P: Order PAID,<br/>session CANCELLED,<br/>saves a refund request
    else FAILED or ERROR
        P->>P: Order FAILED, session CANCELLED
    else EXPIRED
        P->>P: Order EXPIRED, session CANCELLED
    end
    P-->>S: 200 OK
    Note over P,S: Without a 200 response the PSP resends the webhook from the outbox
```

If the callback or the webhook does not arrive, the same outcome is obtained by a [status check](status-check-sequence.md):

- The PSP asks the bank by `MERCHANT_ID` + `STAN` + `PSP_TIMESTAMP`.
- Parking asks the PSP by `MERCHANT_ORDER_ID`. `GLOBAL_TRANSACTION_ID` can be used only if it is already known, because Parking receives it only with the confirmation.

## 3. Return of the driver (informative)

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant S as PSP
    participant B as Bank

    B-->>U: Redirect to the pre-registered PSP return URL
    U->>S: Return page
    opt The PSP has no final outcome yet
        S->>B: Status check
        B-->>S: Transaction status
    end
    S-->>U: Redirect to SUCCESS_URL, FAILED_URL or ERROR_URL
    U->>P: Order status page
    P->>P: Reads the status from its own database
    alt Confirmation has arrived
        P-->>U: Session is active or payment failed
    else Confirmation has not arrived yet
        P-->>U: Payment is being checked, page refreshes
    end
```

If the PSP has no outcome even after the check, it shows the driver a waiting page and repeats the check.

## Key properties of the flow

- **The redirect changes nothing.** The driver can close the tab at any moment after paying, and the session is still activated.
- **One order, one charge.** A repeated click returns the same payment link. The method is locked when chosen, so two valid bank links cannot exist at the same time.
- **One attempt.** A format error does not use up the attempt. A declined card ends the order, and the driver starts a new one.
- **One deadline.** Parking sets it and passes it through the whole chain, and the bank does not charge after it.
- **The amount cannot change.** It is locked on the order, signed in every message and checked again when the confirmation is received.
- **PAN and CVV exist only in the bank.** Parking and the PSP never see them.
