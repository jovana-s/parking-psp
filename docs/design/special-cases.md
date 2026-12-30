# Special cases: solution plan

| # | Case | Mechanism |
|---|---|---|
| 1 | Amount changed during payment | The amount is locked on the order and signed with HMAC, the bank does not accept an amount from the driver, the form shows it as read-only, and Parking compares it with the order again when the confirmation arrives |
| 2 | Services unavailable during payment | The PSP periodically checks the status with the bank (MERCHANT_ID + STAN + PSP_TIMESTAMP), Parking checks the status with the PSP by MERCHANT_ORDER_ID (GLOBAL_TRANSACTION_ID only if already known), the webhook goes through an outbox with retries |
| 3 | The user abandons the payment (closes the tab, loses the connection) | Until the deadline the driver can continue the payment with the same link. After the deadline the PSP asks the bank: if the bank has charged, the transaction moves to `SUCCESS` and the session is activated; it moves to `EXPIRED` only when the bank confirms that nothing was charged |
| 4 | Double payment (double click) | `Idempotency-Key`, unique `MERCHANT_ORDER_ID`, payment method locked when chosen, single-use payment URL |
| 5 | Delayed confirmation | Webhook plus pull status check, the redirect is only informative. If the paid time passed before the confirmation, the money is returned |
| 6 | Concurrent extension | The session row is locked while an extension is checked and saved, at most one `PENDING` extension per session (unique index), optimistic concurrency (`version`) |
| 7 | Parking expires while the extension is being paid | See the rule below |
| 8 | Concurrent payments from the same account | Atomic reservation in the bank (`UPDATE ... WHERE balance - reserved >= amount`) |

Related diagrams: [card payment](../diagrams/card-payment-sequence.md) (cases 1, 4), [status checks](../diagrams/status-check-sequence.md) (cases 2, 3, 5), [session extension](../diagrams/session-extension-sequence.md) (cases 6, 7), [refund](../diagrams/refund-sequence.md) (cases 5, 7), [QR code payment](../diagrams/qr-payment-sequence.md) (cases 1, 8).

## Rule for case 7

The moment of initialization and the bank's `ACQUIRER_TIMESTAMP` decide, not the moment the message arrives:

1. An extension can be initialized only while the session is `ACTIVE`. This locks a single `PENDING` extension per session, and the session stays open until it is resolved, even if its time runs out in the meantime.
2. If `ACQUIRER_TIMESTAMP` is within the payment deadline (10 min after initialization, no later than the end of billing) and the new expiry has not passed yet, the extension is valid and is counted from the original expiry, without a gap.
3. If the timestamp is past the deadline, the new expiry has already passed, or the zone rules no longer allow the extension, the payment is automatically refunded through the same payment method and the session stays unchanged.
