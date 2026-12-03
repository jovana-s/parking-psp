# Model podataka (glavne tabele)

Detaljan prikaz sa kolonama, ključevima i ograničenjima: [ER dijagrami](er-diagrams.md).

Svaki servis ima sopstvenu MySQL bazu. Servisi međusobno komuniciraju samo preko API-ja.

## Parking

| Tabela | Namena |
|---|---|
| `users` | Korisnici parking sistema |
| `vehicles` | Registarske oznake korisnika |
| `zones` | Parking zone i lokacije |
| `zone_rules` | Min/max trajanje, radno vreme naplate, max broj produženja, zabrana produženja |
| `tariffs` | Cenovnik po zoni i vremenu |
| `parking_orders` | Nalog sa snapshot-om iznosa i valute (iznos prikazan = iznos plaćen) |
| `parking_sessions` | Sesije, sa `version` kolonom (optimistic concurrency) |
| `session_extensions` | Produženja povezana sa sesijom i transakcijom |
| `notification_settings` | Podesivo vreme obaveštenja (podrazumevano 5 min) |
| `scheduled_notifications` | Zakazana obaveštenja, ažuriraju se pri produženju |
| `inbox_events` | Idempotentan prijem webhook-ova |
| `audit_log` | Evidencija pristupa i događaja |

## PSP

| Tabela | Namena |
|---|---|
| `clients` | Klijenti (prodavci), registruje ih super admin |
| `client_api_keys` | API ključevi (čuva se samo hash) |
| `payment_methods` | Katalog metoda plaćanja (plug-in) |
| `client_payment_methods` | Pretplata klijenta na metode, polje `active` (uvek bar jedna aktivna) |
| `transactions` | Transakcije |
| `transaction_events` | Append-only istorija promena statusa |
| `bank_requests` | Zahtevi ka banci (STAN, PSP_TIMESTAMP) |
| `webhook_outbox` | Obaveštenja klijentima sa retry-jem |
| `idempotency_keys` | Zaštita od dvostrukog slanja |
| `refunds` | Refundacije |
| `portal_users` | Prijava super admina i klijenata (TOTP MFA, obavezna promena lozinke pri prvoj prijavi) |
| `audit_log` | Evidencija pristupa i događaja |

## Banka

| Tabela | Namena |
|---|---|
| `customers` | Klijenti banke (prijava u mobilnu aplikaciju) |
| `merchants` | Trgovci u banci (MERCHANT_ID koji banka daje PSP-u, HMAC tajna) |
| `accounts` | Računi kupaca i prodavca |
| `cards` | Kartice (PAN šifrovan, plus hash za pretragu) |
| `payment_requests` | `paymentId`, jednokratni token, TTL, `used` |
| `bank_transactions` | Transakcije sa `globalTransactionId` |
| `holds` | Rezervacije sredstava |
| `qr_payments` | QR plaćanja (IPS sadržaj, iznos u RSD, platilac) |
| `exchange_rates` | Keš kursne liste (QR plaćanje u RSD) |
| `refunds` | Poništavanje transakcija |
| `audit_log` | Evidencija pristupa i događaja |

## PCI DSS odluka o obimu

PAN i CVV postoje samo u banci. Parking i PSP nikad ne vide kartične podatke, što bitno smanjuje PCI obim. CVV unet u formu se nikad ne upisuje u bazu niti u log.
