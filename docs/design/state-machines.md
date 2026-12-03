# Mašine stanja

Svaki prelaz stanja upisuje se u append-only tabelu događaja (`transaction_events`), što daje trag svih promena statusa.

## PSP transakcija

```mermaid
stateDiagram-v2
    [*] --> INITIATED
    INITIATED --> AWAITING_PAYMENT
    INITIATED --> EXPIRED
    INITIATED --> CANCELLED
    AWAITING_PAYMENT --> SUCCESS
    AWAITING_PAYMENT --> FAILED
    AWAITING_PAYMENT --> EXPIRED
    AWAITING_PAYMENT --> ERROR
    SUCCESS --> REFUND_PENDING
    REFUND_PENDING --> REFUNDED
```

## Parking nalog

```mermaid
stateDiagram-v2
    [*] --> PENDING_PAYMENT
    PENDING_PAYMENT --> PAID
    PENDING_PAYMENT --> FAILED
    PENDING_PAYMENT --> EXPIRED
```

## Parking sesija

```mermaid
stateDiagram-v2
    [*] --> PENDING
    PENDING --> ACTIVE
    PENDING --> CANCELLED
    ACTIVE --> EXPIRED
```

Sesija postaje `ACTIVE` isključivo nakon potvrđenog plaćanja (`SUCCESS` iz PSP-a), nikad na osnovu redirecta.

## Produženje sesije

```mermaid
stateDiagram-v2
    [*] --> PENDING
    PENDING --> APPLIED
    PENDING --> REJECTED
    PENDING --> REFUNDED
```

Po sesiji sme postojati najviše jedno produženje u stanju `PENDING`.
