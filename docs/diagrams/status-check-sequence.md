# Sequence diagram: status checks

Confirmations normally arrive by callback and webhook. Status checks are the fallback when a message is lost or a service is unavailable (special cases 2, 3 and 5). They never guess the outcome: if there is no answer, the state does not change.

## 1. The PSP checks the status with the bank

```mermaid
sequenceDiagram
    autonumber
    participant D as PSP database
    participant S as PSP<br/>background job
    participant B as Bank

    loop Periodically
        S->>D: Takes due AWAITING_PAYMENT transactions<br/>(FOR UPDATE SKIP LOCKED)
        D-->>S: Transactions waiting for an outcome
        S->>B: Status (MERCHANT_ID, STAN, PSP_TIMESTAMP, HMAC)
        B->>B: If the deadline has passed and<br/>the attempt was not used,<br/>marks the payment EXPIRED

        alt Final status
            B-->>S: APPROVED, DECLINED or EXPIRED
            S->>D: Changes the status if it is still AWAITING_PAYMENT,<br/>writes the webhook to the outbox
        else Payment still in progress
            B-->>S: CREATED or IN_PROGRESS
            S->>D: Schedules the next check
        else Bank does not know the STAN, before the deadline
            B-->>S: NOT_FOUND
            S->>D: Schedules the next check
        else Bank does not know the STAN, more than a minute after the deadline
            B-->>S: NOT_FOUND
            S->>D: EXPIRED, writes the webhook to the outbox
        else Bank is unavailable
            S->>D: Schedules the next check with a growing delay
        end
    end
```

`EXPIRED` after `NOT_FOUND` is safe, because the bank rejects every initialization after the deadline. A late init request therefore cannot create a payment. The extra minute covers a small difference between the clocks of the two systems.

Before the deadline the PSP does not repeat a lost initialization by itself, because the driver would never see the new link. The driver can repeat it by choosing the payment method again: the PSP then sends the same `STAN` and `PSP_TIMESTAMP`, so there is still only one payment.

`INITIATED` transactions without a chosen method never reached the bank, so the PSP moves them to `EXPIRED` after the deadline without asking.

## 2. Parking checks the status with the PSP

```mermaid
sequenceDiagram
    autonumber
    participant D as Parking database
    participant P as Parking<br/>background job
    participant S as PSP

    loop Periodically
        P->>D: Finds due PENDING_PAYMENT orders
        D-->>P: Orders without a confirmation
        P->>S: Status (MERCHANT_ORDER_ID, HMAC)

        alt Final status
            S-->>P: SUCCESS, FAILED, ERROR or EXPIRED<br/>with the same data as in the webhook
            P->>D: Same processing as for the webhook
        else Payment still in progress
            S-->>P: INITIATED or AWAITING_PAYMENT
            P->>D: Schedules the next check
        else PSP does not know the order, before the deadline
            S-->>P: NOT_FOUND
            P->>D: Schedules the next check
        else PSP does not know the order, more than a minute after the deadline
            S-->>P: NOT_FOUND
            P->>D: Order EXPIRED, session CANCELLED<br/>or extension REJECTED
        else PSP is unavailable
            P->>D: Schedules the next check with a growing delay
        end
    end
```

The PSP also rejects every initialization after the deadline, so `EXPIRED` is safe here as well. A lost initialization is repeated only by the driver, with the same `Idempotency-Key`. Orders with `refund_status` `REQUESTED` are checked in the same way until the refund is completed or rejected.

`GLOBAL_TRANSACTION_ID` can be used for the check when it is already known, e.g. for refunds. It cannot be used for a lost confirmation, because Parking receives it only with that confirmation.

## What happens when a part of the system fails

| Failure | What the driver sees | How the state is reconciled |
|---|---|---|
| The driver closes the tab after paying | Active session at the next visit | Callback and webhook do not depend on the browser |
| The driver closes the tab before paying | The same payment link until the deadline | After the deadline the bank confirms that nothing was charged: `EXPIRED` |
| The callback from the bank is lost | Payment is being checked | The PSP checks the status with the bank |
| The webhook to Parking is lost | Payment is being checked | The PSP repeats it from the outbox, and Parking also checks with the PSP |
| The bank is unavailable during the payment | Error on the bank page | The PSP repeats the check until the bank answers |
| The PSP is unavailable | Error page or payment is being checked | After the restart the PSP continues the status checks and the webhooks from its database |
| Parking is unavailable | Error page | The webhook waits in the outbox and is delivered later. If the paid time has passed by then, the money is returned |

## No double processing

The callback, the webhook and the status check can report the same outcome at the same time. The status is therefore changed only by a conditional update (`UPDATE ... WHERE status = <expected status>`). The first one changes the state and writes the history, and the others find that there is nothing left to do.
