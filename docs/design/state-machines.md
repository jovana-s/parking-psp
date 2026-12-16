# State machines

Every state transition is recorded permanently: in `transaction_events` in the PSP and in `status_history` in Parking. Records are only added, never changed.

## PSP transaction

```mermaid
stateDiagram-v2
    [*] --> INITIATED
    INITIATED --> AWAITING_PAYMENT: method chosen
    INITIATED --> EXPIRED: deadline passed, no method chosen
    AWAITING_PAYMENT --> SUCCESS: approved by the bank
    AWAITING_PAYMENT --> FAILED: declined by the bank
    AWAITING_PAYMENT --> ERROR: technical error, not charged
    AWAITING_PAYMENT --> EXPIRED: bank confirmed no charge
    SUCCESS --> REFUND_PENDING: refund requested
    REFUND_PENDING --> REFUNDED: funds returned by the bank
    REFUND_PENDING --> SUCCESS: refund rejected
```

- `FAILED`, `ERROR`, `EXPIRED` and `REFUNDED` are final states.
- `AWAITING_PAYMENT` moves to `EXPIRED` **only when the bank confirms** that nothing was charged for that `STAN`. Passing the deadline only triggers the check. If the bank is unavailable, the transaction stays in `AWAITING_PAYMENT` and the check is repeated.
- An expired transaction therefore cannot succeed later: after the deadline the bank rejects both the initialization and the charge.
- If the bank does not answer the initialization, the PSP repeats the request with the same `STAN` and `PSP_TIMESTAMP`, so no second payment is created.

## Parking order

```mermaid
stateDiagram-v2
    [*] --> PENDING_PAYMENT
    PENDING_PAYMENT --> PAID: PSP SUCCESS
    PENDING_PAYMENT --> FAILED: PSP FAILED or ERROR
    PENDING_PAYMENT --> EXPIRED: expiry confirmed by the PSP
```

Here too, passing the deadline does not change the state by itself but triggers a check with the PSP. The order also moves to `EXPIRED` when, after the deadline, the PSP confirms that no transaction with that `MERCHANT_ORDER_ID` exists.

The order stays `PAID` even when the money is returned. The refund is tracked by the `refund_status` field:

```mermaid
stateDiagram-v2
    [*] --> NONE
    NONE --> REQUESTED: paid, but service not provided
    REQUESTED --> COMPLETED: refund confirmed by the PSP
    REQUESTED --> FAILED: refund rejected
    FAILED --> REQUESTED: retry
```

## Parking session

```mermaid
stateDiagram-v2
    [*] --> PENDING
    PENDING --> ACTIVE: paid and time still running
    PENDING --> CANCELLED: not paid or time has passed
    ACTIVE --> EXPIRED: time ran out, no PENDING extension
```

- A session becomes `ACTIVE` only after a confirmed payment (`SUCCESS` from the PSP), never because of a redirect.
- If the confirmation arrives when the paid time has already passed, the session moves to `CANCELLED` and a refund is started.
- While an extension is waiting for its outcome, the session is not closed. This prevents the same vehicle from opening another session before the extension is resolved.

## Session extension

```mermaid
stateDiagram-v2
    [*] --> PENDING
    PENDING --> APPLIED: paid and can be applied
    PENDING --> REJECTED: not paid or cannot be applied
    REJECTED --> REFUNDED: money returned
```

- A session can have at most one extension in the `PENDING` state.
- If an extension is paid but cannot be applied, it moves to `REJECTED` immediately and releases the session, while the refund continues independently. It moves to `REFUNDED` only if it was paid.
