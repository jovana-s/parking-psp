# Sequence diagram: refund

A refund is started automatically when the payment succeeded but the service was not provided:

- the confirmation of a new session arrived after the paid time had already passed,
- a paid extension could not be applied.

The whole amount is always returned, through the same payment method. Partial refunds are not supported.

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver
    participant P as Parking
    participant S as PSP
    participant B as Bank

    Note over P: Order PAID, refund_status REQUESTED
    P-->>U: Money is being returned
    P->>S: Refund (MERCHANT_ORDER_ID, amount,<br/>reason, HMAC, Idempotency-Key)
    S->>S: Checks signature, owner, amount<br/>and status SUCCESS
    S->>S: Saves the refund,<br/>transaction REFUND_PENDING
    S-->>P: 202 Accepted
    S->>B: Refund (GLOBAL_TRANSACTION_ID, amount,<br/>HMAC, Idempotency-Key)
    B->>B: Checks the PSP and the transaction

    alt Refund is accepted
        B->>B: In one DB transaction releases the hold,<br/>decreases reserved funds<br/>and marks the transaction REFUNDED
        B-->>S: COMPLETED
        S->>S: Refund COMPLETED,<br/>transaction REFUNDED,<br/>webhook in the outbox
        S->>P: Refund webhook (COMPLETED, HMAC)
        P->>P: refund_status COMPLETED,<br/>extension REFUNDED if there is one
        P-->>S: 200 OK
        P-->>U: Money has been returned
    else Refund is rejected
        B-->>S: REJECTED with a reason
        S->>S: Refund FAILED,<br/>transaction back to SUCCESS,<br/>webhook in the outbox
        S->>P: Refund webhook (FAILED, HMAC)
        P->>P: refund_status FAILED
        P-->>S: 200 OK
    end
```

## Same payment method

The bank reserves funds on the payer's account, and the reservation completes the purchase. A refund therefore releases that same reservation:

| Method | Where the money returns |
|---|---|
| Card | To the account linked to the card that was used |
| QR code | To the account of the customer who confirmed the payment in the mobile app |

Exactly the reserved amount is released, in the currency of the account. If the payment was converted, the rate is not calculated again, so the customer does not lose or gain on the exchange rate.

## Protection and failures

- **No double refund.** The bank accepts one refund per transaction (unique `bank_transaction_id`), and a repeated request with the same `Idempotency-Key` returns the refund that was already made.
- **The bank or the PSP is unavailable.** The state does not change. The request is repeated with the same `Idempotency-Key`: Parking repeats it every minute, and the PSP with a growing delay.
- **The webhook is lost.** Parking repeats its refund request every minute until the refund ends. The PSP recognizes the `Idempotency-Key`, starts nothing new and answers with the current status.
- **The refund is rejected.** The bank saves only accepted refunds and records a rejection in the audit log, so a rejection does not block a later attempt. Parking keeps `FAILED` and can start a new attempt with a new `Idempotency-Key`. The order stays `PAID`, so it is visible that the money has not been returned.
