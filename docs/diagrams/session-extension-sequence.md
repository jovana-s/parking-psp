# Sequence diagram: session extension

An extension is a new purchase with its own order and its own payment transaction, linked to an existing session.

## 1. Starting an extension

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant S as PSP

    opt Before the session expires
        P-->>U: Notification (vehicle, zone, expiry time)
    end
    U->>P: Wants to extend the session
    P->>P: Checks the session and the zone rules
    P-->>U: Allowed durations, price and new expiry
    U->>P: Pay (duration, displayed price, Idempotency-Key)
    P->>P: Checks everything again<br/>and recalculates the price

    alt Not allowed or the price has changed
        P-->>U: Error or 409 with the new price
    else Another extension is already PENDING
        P-->>U: 409, extension in progress
    else Allowed
        P->>P: In one DB transaction saves<br/>order (EXTENSION, PENDING_PAYMENT)<br/>and extension (PENDING)
        P->>S: Init (new MERCHANT_ORDER_ID, amount,<br/>currency, deadline, HMAC, Idempotency-Key)
        S-->>P: Transaction ID and payment link
        P-->>U: Redirect to the PSP
    end
    Note over U,S: Payment by card or QR code, same as for a new session
```

Checks before the payment is initialized:

- The session belongs to the driver, its status is `ACTIVE` and its time has not run out yet.
- The zone allows extensions, and the session has not reached `max_extensions`.
- The duration follows `step_minutes` and does not exceed `max_extension_minutes`.
- The current expiry is before the end of billing. After that there is nothing to charge, so an extension is not needed.

The price is calculated from the current expiry of the session, not from the moment of the click.

Two parallel requests (special case 6) cannot both succeed. The session row is locked while the extension is checked and saved, so the second request waits and then sees the first extension. The unique index on `pending_session_key` is the last protection: it accepts only one `PENDING` extension per session. A repeated request with the same `Idempotency-Key` is not a conflict and returns the existing payment link.

## 2. Confirmation

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant S as PSP

    S->>P: Webhook (MERCHANT_ORDER_ID, status, amount, currency,<br/>GLOBAL_TRANSACTION_ID, ACQUIRER_TIMESTAMP, HMAC)
    P->>P: Checks signature, duplicate event,<br/>amount and currency

    alt SUCCESS and the extension can be applied
        P->>P: Order PAID, extension APPLIED,<br/>expiry = original expiry + added minutes,<br/>notification rescheduled
        P-->>U: New expiry time
    else SUCCESS, but the extension cannot be applied
        P->>P: Order PAID, extension REJECTED,<br/>refund REQUESTED,<br/>session unchanged
        P-->>U: Extension failed, money is being returned
    else FAILED, ERROR or EXPIRED
        P->>P: Order FAILED or EXPIRED,<br/>extension REJECTED,<br/>session unchanged
        P-->>U: Extension failed, previous time still valid
    end
    P-->>S: 200 OK
```

All changes in one branch are saved in a single database transaction, together with records in `status_history`. The refund continues as described in [refund](refund-sequence.md).

## 3. Special case 7: parking expires during the payment

Example: the session expires at 12:00, and the driver starts a 60-minute extension at 11:55. The payment deadline is 12:05.

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant J as Parking<br/>background job
    participant B as PSP and bank

    U->>P: 11:55 Starts the extension
    P->>P: Extension PENDING,<br/>deadline 12:05
    P-->>U: Redirect to payment
    J->>P: 12:00 Looks for expired sessions
    P-->>J: Session has a PENDING extension, stays open
    U->>B: 12:02 Pays
    B->>B: Charged before the deadline,<br/>ACQUIRER_TIMESTAMP = 12:02
    B->>P: 12:04 Confirmation arrives
    P->>P: 12:02 is within the deadline,<br/>new expiry 13:00 has not passed
    P->>P: Extension APPLIED,<br/>session valid until 13:00
    P-->>U: Session extended until 13:00
```

The rule: **the bank's `ACQUIRER_TIMESTAMP` decides, not the moment the message arrives.** The extension is always counted from the original expiry, so there is no gap and no free time.

| Payment | Confirmation | Result |
|---|---|---|
| 11:58 | 12:03 | Applied, the session is valid until 13:00 |
| 12:02 | 12:04 | Applied, the session is valid until 13:00 |
| 12:02 | 13:10 | The new expiry has already passed: extension `REJECTED`, refund |
| Attempt at 12:06 | - | The bank refuses it because the deadline has passed: extension `REJECTED`, session `EXPIRED` from 12:00 |
| Declined at 11:58 | 11:58 | Extension `REJECTED`, the session is valid until 12:00 |

- If the zone rules change during the payment and no longer allow the extension, the extension is `REJECTED` and the money is returned.
- While the extension is `PENDING`, the vehicle cannot open another session. After 12:00 the application shows that the extension is being checked.
- If the extension is rejected after 12:00, the background job closes the session with its original expiry time.
