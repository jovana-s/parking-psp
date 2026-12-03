# Specijalni slučajevi: plan rešenja

| # | Slučaj | Mehanizam |
|---|---|---|
| 1 | Promena iznosa tokom plaćanja | Iznos potpisan HMAC-om i snimljen uz transakciju, banka ne prima iznos od klijenta, forma ga prikazuje kao nepromenljiv |
| 2 | Servisi nedostupni tokom plaćanja | PSP periodično proverava status kod banke (MERCHANT_ID + STAN + PSP_TIMESTAMP), parking proverava status preko GLOBAL_TRANSACTION_ID, webhook ide kroz outbox sa retry-jem |
| 3 | Korisnik odustane (zatvori tab, nestane internet) | Payment URL ističe, nedovršene transakcije prelaze u `EXPIRED`, ako je banka ipak naplatila, reconciliation vodi do `SUCCESS` i aktivacije |
| 4 | Dvostruko plaćanje (dupli klik) | `Idempotency-Key`, jedinstven `MERCHANT_ORDER_ID`, jednokratan payment URL |
| 5 | Kašnjenje potvrde | Webhook plus pull provera statusa, redirect je samo informativan |
| 6 | Istovremeno produženje | Optimistic concurrency (`version`) i najviše jedno `PENDING` produženje po sesiji |
| 7 | Istek parkinga tokom plaćanja produženja | Pravilo ispod |
| 8 | Konkurentno plaćanje sa istog računa | Atomska rezervacija u banci (`UPDATE ... WHERE balance >= iznos`) |

## Pravilo za slučaj 7

Odlučuju trenutak inicijalizacije i bankin `ACQUIRER_TIMESTAMP`, a ne trenutak kad poruka stigne:

1. Produženje se inicijalizuje samo dok je sesija `ACTIVE`. Time se zaključava jedno `PENDING` produženje po sesiji.
2. Ako je `ACQUIRER_TIMESTAMP` unutar roka plaćanja (TTL, npr. 10 min od inicijalizacije), produženje važi i računa se od originalnog isteka, bez rupe.
3. Ako je timestamp van TTL-a, ili pravila zone u međuvremenu ne dozvoljavaju produženje, plaćanje se automatski refundira istim načinom plaćanja, a sesija ostaje nepromenjena.
