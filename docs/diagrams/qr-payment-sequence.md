# Sequence diagram: QR code payment

The flow differs from the [card payment](card-payment-sequence.md) only in what happens in the bank: instead of a card form, the bank shows a QR code, and the customer pays with the bank's mobile app. Order creation, the payment link and the redirect to the PSP are the same.

The driver and the customer are usually the same person, using a browser for parking and a phone for the bank.

## 1. Creating the QR code

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver (browser)
    participant S as PSP
    participant B as Bank
    participant X as Exchange rates

    Note over U,S: The order is created and the driver is on the PSP page
    U->>S: Chooses QR code
    S->>S: Locks the method,<br/>saves STAN (AWAITING_PAYMENT)
    S->>B: Init for QR (MERCHANT_ID, amount, currency,<br/>STAN, PSP_TIMESTAMP, deadline, HMAC)
    B->>B: Authenticates the PSP,<br/>checks the merchant
    opt Amount is not in RSD
        B->>X: Current rate (if not in the cache)
        X-->>B: Rate
        B->>B: Converts to RSD,<br/>saves the rate used
    end
    B->>B: Creates a payment reference,<br/>generates and validates<br/>the IPS content
    B-->>S: PAYMENT_URL and PAYMENT_ID
    S-->>U: Redirect to PAYMENT_URL
    U->>B: Opens the page
    B-->>U: QR code, amount in RSD, remaining time
```

The RSD amount is fixed when the QR code is created and does not follow later rate changes. The bank uses the NBS middle rate, reads it at most once an hour and can use the last saved one for 24 hours. If no such rate is available, the bank rejects the initialization and the transaction ends as `ERROR`, with nothing charged.

## 2. Scanning and paying

```mermaid
sequenceDiagram
    autonumber
    actor C as Customer (phone)
    participant M as Mobile app
    participant B as Bank

    C->>M: Username and password
    M->>B: Login
    B-->>M: JWT
    C->>M: Scans the QR code
    M->>B: Scanned text (JWT)
    B->>B: Validates the IPS format,<br/>finds the payment by reference,<br/>compares account and amount,<br/>checks status and deadline
    alt Code is invalid, expired or already paid
        B-->>M: Error, attempt not used
        M-->>C: Message
    else Code is valid
        B-->>M: Payee, amount, purpose and the customer's account
        M-->>C: Payment details
        C->>M: Confirms
        M->>B: Payment confirmation (JWT)
        B->>B: Uses the only attempt,<br/>checks the deadline,<br/>reserves funds atomically<br/>on the customer's account
        B-->>M: APPROVED or DECLINED
        M-->>C: Result
    end
```

- The payer is always the logged-in customer. The app never sends an account that does not belong to them, and the bank checks the ownership.
- The bank charges the amount stored with the payment request, not the amount from the scanned text. A modified QR code is rejected.
- If two people scan the same code, only the first confirmation uses the attempt. The second one gets the message that the payment is already completed.

## 3. Confirmation and return

```mermaid
sequenceDiagram
    autonumber
    actor U as Driver (browser)
    participant P as Parking
    participant S as PSP
    participant B as Bank

    par Confirmation between the servers
        alt Callback arrives
            B->>S: Callback (status, STAN, GLOBAL_TRANSACTION_ID,<br/>ACQUIRER_TIMESTAMP, HMAC)
        else Callback is lost
            S->>B: Periodic status check
            B-->>S: Final status
        end
        S->>P: Webhook (outbox, retries)
        P->>P: Activates the session<br/>or closes the order
    and QR code page
        loop Until the outcome is final
            U->>B: Is the payment completed?
            B-->>U: Not yet
        end
        B-->>U: Redirect to the PSP return URL
        U->>S: Return page
        S-->>U: Redirect to SUCCESS_URL, FAILED_URL or ERROR_URL
    end
```

The handling of the confirmation in Parking is the same as for the card. The periodic check is described in [status checks](status-check-sequence.md).

## Content of the QR code

The code follows the NBS IPS QR recommendations: `TAG:value` pairs separated by `|`, UTF-8, without empty tags and without a separator at the end.

| Tag | Required | Meaning | Rule |
|---|---|---|---|
| `K` | yes | Code type | `PR` |
| `V` | yes | Version | `01` |
| `C` | yes | Character set | `1` (UTF-8) |
| `R` | yes | Payee's account | Exactly 18 digits, without dashes |
| `N` | yes | Payee's name | Up to 70 characters, at most 3 lines |
| `I` | yes | Currency and amount | `RSD` and the amount with a decimal comma, 5 to 18 characters |
| `SF` | yes | Payment code | 3 digits, first digit 1 or 2 |
| `S` | no | Purpose | Up to 35 characters, one line. Not used by the bank, but accepted in a scanned code |
| `RO` | no | Model and reference number | Up to 25 characters, first two digits are the model |

Example (fictitious account):

```text
K:PR|V:01|C:1|R:999000000000001218|N:Online Parking|I:RSD110,00|SF:221|RO:97702026000000000042
```

`RO` is optional in the recommendations but required in this system, because it links the code to the payment request. `PAYMENT_ID` is too long for this field, so the bank creates a separate short reference with a check number by model 97. The reference is not a secret: knowing it is not enough to pay, because the payment requires a logged-in customer.

The codes `PT` and `EK`, used for instant payments at a merchant's point of sale, require a contract with an acquiring bank, so the simulator uses `PR`.

Sources: [NBS recommendations for the content of the NBS IPS QR code](https://ips.nbs.rs/PDF/pdfPreporukeValidacija.pdf), [NBS generator and validator API guidelines](https://ips.nbs.rs/PDF/Smernice_Generator_Validator_cirilica_feb2023.pdf). The [public NBS validator](https://nbs.rs/QRcode/api/qr/v1/validate) accepted the codes generated by the bank.
