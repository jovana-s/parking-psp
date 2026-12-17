// Serbian (Latin) texts of the UI. Keys are in English; another language is a file with the same keys.
export default {
  app: {
    title: 'Online parking',
  },
  nav: {
    zones: 'Zone',
    vehicles: 'Vozila',
    newSession: 'Novo parkiranje',
    sessions: 'Moje sesije',
    logout: 'Odjava',
  },
  common: {
    loading: 'Učitavanje...',
  },
  fields: {
    fullName: 'Ime i prezime',
    email: 'Email',
    password: 'Lozinka',
    repeatPassword: 'Ponovite lozinku',
  },
  login: {
    title: 'Prijava',
    submit: 'Prijavi se',
    noAccount: 'Nemate nalog?',
    toRegister: 'Registrujte se',
  },
  register: {
    title: 'Registracija',
    submit: 'Napravi nalog',
    passwordHint: 'Najmanje {min} znakova.',
    passwordsDiffer: 'Lozinke se ne poklapaju.',
    haveAccount: 'Već imate nalog?',
    toLogin: 'Prijavite se',
  },
  zones: {
    title: 'Parking zone',
  },
  vehicles: {
    title: 'Moja vozila',
  },
  newSession: {
    title: 'Novo parkiranje',
  },
  sessions: {
    title: 'Moje sesije',
  },
  notFound: {
    title: 'Stranica ne postoji',
    back: 'Nazad na početnu',
  },
  // Messages for the error codes returned by the API.
  errors: {
    email_invalid: 'Unesite ispravnu email adresu.',
    password_length: 'Lozinka mora imati između 12 i 128 znakova.',
    full_name_invalid: 'Unesite ime i prezime.',
    email_taken: 'Nalog sa ovom email adresom već postoji.',
    invalid_credentials: 'Pogrešan email ili lozinka.',
    account_not_found: 'Nalog više ne postoji.',
    plate_invalid: 'Unesite registarsku oznaku od 2 do 12 slova i cifara.',
    plate_taken: 'Ovu registarsku oznaku ste već dodali.',
    zone_not_found: 'Parking zona ne postoji.',
    vehicle_not_found: 'Vozilo ne postoji.',
    duration_not_allowed: 'Izabrano trajanje nije dozvoljeno u ovoj zoni.',
    outside_billing_hours: 'Parking se u ovoj zoni sada ne naplaćuje.',
    price_changed: 'Cena se promenila. Proverite novu cenu i potvrdite ponovo.',
    vehicle_has_open_session: 'Ovo vozilo već ima aktivno parkiranje ili plaćanje u toku.',
    payment_unavailable: 'Plaćanje trenutno nije dostupno. Pokušajte ponovo.',
    idempotency_key_invalid: 'Zahtev nije ispravan. Osvežite stranicu i pokušajte ponovo.',
    idempotency_key_reused: 'Zahtev nije ispravan. Osvežite stranicu i pokušajte ponovo.',
    network: 'Server nije dostupan. Proverite vezu i pokušajte ponovo.',
    unknown: 'Došlo je do greške. Pokušajte ponovo.',
  },
}
