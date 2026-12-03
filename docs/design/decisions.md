# Odluke i obim

## Obim (jednočlani tim)

U obimu: dizajn sistema, model podataka i dijagrami sekvenci, parking sistem, aktiviranje sesije, plaćanje karticom sa validacijom forme, plaćanje QR kodom (IPS NBS, kurs u RSD, mobilna aplikacija banke), produženje sesije, obaveštenja o isteku, svih 8 specijalnih slučajeva, test opterećenja (prvi scenario), PCI DSS za plaćanje putem banke.

Van obima: PayPal, kripto plaćanje, PSP dashboard (portal), test scenariji 2, 3 i 4.

## Tehnološke odluke

| Oblast | Izbor |
|---|---|
| Backend | .NET 10 Web API (Parking, PSP, Bank) |
| Frontend | React + Vite |
| Mobilna aplikacija | Expo (React Native), skeniranje QR koda kamerom |
| Baze | MySQL 8, jedna po servisu, Pomelo EF Core |
| Okruženje | Docker Compose, nginx reverse proxy sa HTTPS-om |
| Obaveštenja | U aplikaciji plus email (Mailpit za demo) |
| Testovi opterećenja | k6 |

## Dodatno uz obavezni obim (odluka: radimo)

- Refundacija istim načinom plaćanja (traži je tekst zadatka, i koristi je pravilo za slučaj 7).
- Dve PSP instance iza nginx-a (zahtev za minimum 2 računara, i uverljiviji test opterećenja).
- PSP administracija kroz API plus minimalan UI: registracija klijenata od strane super admina (obavezna promena lozinke pri prvoj prijavi), deaktivacija metoda uz uslov da ostaje bar jedna aktivna.

## Za proveru sa profesorom

- Da li se refundacija i dve PSP instance priznaju kao deo obima.
- Da li je za PSP administraciju dovoljan API sa minimalnim UI-jem.
- Šta se računa kao "minimum 2 računara": dva fizička računara ili cloud VM, ili su dovoljna dva Docker kontejnera na jednoj mašini. Zahtev stoji u opštim svojstvima aplikacije, a visoka dostupnost nije izdvojena u listi za jednočlani tim.

## Otvorena pitanja

- HTTPS za mobilnu aplikaciju na lokalnoj mreži: mkcert CA instaliran na telefon ili tunel.

## Odluke za parking sistem

1. Početak sesije je trenutak potvrde plaćanja (`ACQUIRER_TIMESTAMP`), a ne trenutak klika.
2. Pokretanje van radnog vremena naplate se odbija uz poruku. Vreme posle kraja naplate unutar sesije se ne naplaćuje.
3. Ako se tarifa promeni između prikaza cene i kreiranja naloga, server vraća 409 sa novom cenom i traži ponovnu potvrdu. Cena iz klijenta se nikad ne prihvata.
4. Obaveštenje o isteku se ne šalje ako je trajanje kraće od vremena upozorenja (podrazumevano 5 min).
5. Efektivni status sesije se računa iz `ends_at`, a pozadinski posao samo upisuje `EXPIRED` radi izveštaja.

## Razvoj po aplikacijama

- Aplikacije se razvijaju i podižu jedna po jedna: parking, zatim PSP, banka i mobilna aplikacija. Svaka ima svoj `docker-compose.yml` u svom folderu.
- Kasnije ih zajednički `docker-compose.yml` u korenu uključuje (`include`) i dodaje nginx sa HTTPS-om. Do tada se servisi izlažu samo na `127.0.0.1` preko HTTP-a (samo za razvoj).
- Host portovi: parking (baza 3307, API 5101, UI 3101), PSP (3308, 5102, 3102), banka (3309, 5103, 3103).
- Aplikacije se u bazi prijavljuju sopstvenim korisnikom (npr. `parking_app`), a ne `root`-om (najmanje privilegije).

## MySQL provajder za EF Core

Pomelo.EntityFrameworkCore.MySql nema izdanje za EF Core 10, pa koristimo `Microting.EntityFrameworkCore.MySql` 10.x (fork koji prati .NET izdanja). Ako Pomelo objavi EF Core 10 izdanje, može se zameniti.

## Conventions

- Everything in the project is written in English: source code, identifiers, comments, log messages, API error messages, UI texts, configuration and commit messages. Documentation is moved to English as well.
- Conversation with the assistant stays in Serbian.
- Database naming: snake_case for tables and columns. Enums are stored as UPPER_SNAKE text.
