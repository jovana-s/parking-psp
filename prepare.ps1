# Starts the whole system from zero, for a demonstration or a load test: certificates, databases, registrations, and test
# users. DELETES the data of the previous run. Everything belongs to the Compose project "parking-psp" (docker-compose.yml);
# the development databases are not touched.
# Usage: .\prepare.ps1 -Drivers 50

param([ValidateRange(1, 5000)][int]$Drivers = 50)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$envFile = Join-Path $PSScriptRoot '.env'
$dataFolder = Join-Path $PSScriptRoot 'loadtests\data'
$settings = [ordered]@{}

# Windows PowerShell does not stop when a program fails, so the exit code is checked here.
function Assert-Success([string]$step) {
    if ($LASTEXITCODE -ne 0) { throw "$step failed (exit code $LASTEXITCODE)." }
}

function New-Key {
    $bytes = New-Object byte[] 32
    [System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    [Convert]::ToBase64String($bytes)
}

function Save-Settings {
    # Without a byte order mark, which Docker Compose would read as a part of the first name.
    [IO.File]::WriteAllLines($envFile, [string[]]($settings.GetEnumerator() | ForEach-Object { "$($_.Key)=$($_.Value)" }))
}

# Runs a command of the bank or the PSP in a temporary container and returns its JSON answers.
function Invoke-SystemCommand([string]$service, [string[]]$arguments) {
    $output = docker compose run --rm --no-deps -T $service @arguments --json
    Assert-Success "$service $($arguments[0])"
    $output | Where-Object { $_ -like '{*' } | ForEach-Object { $_ | ConvertFrom-Json }
}

function Invoke-Sql([string]$service, [string]$database, [string]$sql) {
    # Through the standard input, because a command line cannot hold thousands of rows.
    $sql | docker compose exec -T -e "MYSQL_PWD=$($settings.DB_PASSWORD)" $service mysql -uroot $database
    Assert-Success "SQL in $service"
}

# The user a system signs in with: it reads, adds and changes rows, but cannot delete them, change tables or manage users.
# In the append-only tables it cannot change rows either, so the history stays as it was written.
function New-DatabaseUser([string]$database, [string]$password, [string[]]$appendOnly) {
    # The first line of the output is the column name.
    $tables = Invoke-Sql "$database-db" $database 'SHOW TABLES;' | Select-Object -Skip 1 | Where-Object { $_ -notlike '__*' }
    foreach ($table in $appendOnly) {
        if ($tables -notcontains $table) { throw "The $database database has no table $table." }
    }

    $sql = @("CREATE USER 'app'@'%' IDENTIFIED BY '$password';")
    $sql += foreach ($table in $tables) {
        $rights = if ($appendOnly -contains $table) { 'SELECT, INSERT' } else { 'SELECT, INSERT, UPDATE' }
        "GRANT $rights ON $database.$table TO 'app'@'%';"
    }
    Invoke-Sql "$database-db" $database ($sql -join "`n")
}

function Update-Database([string]$system, [string]$connection, [string[]]$arguments) {
    Push-Location (Join-Path $PSScriptRoot "$system\api")
    try {
        dotnet ef database update --connection $connection @arguments
        Assert-Success "Migrations of $system"
    }
    finally { Pop-Location }
}

# From the nginx container, which trusts the local CA. Windows may not trust it yet.
function Wait-Healthy([string]$address) {
    foreach ($attempt in 1..60) {
        docker compose exec -T nginx curl --silent --fail --output /dev/null --max-time 5 --cacert /certs/ca.pem "https://$address/health"
        if ($LASTEXITCODE -eq 0) { return }
        Start-Sleep -Seconds 1
    }
    throw "$address did not become healthy."
}

Write-Host '1/6 Certificates, new secrets and empty databases'
# Only for the administrator (root): migrations, test data and looking into the databases.
$settings.DB_PASSWORD = [guid]::NewGuid().ToString('N')
$settings.PARKING_DB_PASSWORD = [guid]::NewGuid().ToString('N')
$settings.PSP_DB_PASSWORD = [guid]::NewGuid().ToString('N')
$settings.BANK_DB_PASSWORD = [guid]::NewGuid().ToString('N')
$settings.PARKING_JWT_SECRET = New-Key
$settings.PSP_ENCRYPTION_KEY = New-Key
$settings.BANK_ENCRYPTION_KEY = New-Key
$settings.BANK_PAN_HASH_KEY = New-Key
$settings.BANK_CVV_KEY = New-Key
$settings.BANK_JWT_SECRET = New-Key
Save-Settings
docker compose --profile loadtest down --volumes
Assert-Success 'Removing the previous environment'
if (-not (Test-Path (Join-Path $PSScriptRoot 'nginx\certs\bank\key.pem'))) { & (Join-Path $PSScriptRoot 'nginx\create-certificates.ps1') }
docker compose build --quiet
Assert-Success 'Building the images'
docker compose up --detach --wait parking-db psp-db bank-db
Assert-Success 'Starting the databases'

Write-Host '2/6 Migrations and database users'
$connection = "Server=127.0.0.1;Port={0};Database={1};User=root;Password=$($settings.DB_PASSWORD);"
Update-Database 'parking' ($connection -f 3407, 'parking') @('--project', 'src/Parking.Api')
Update-Database 'psp' ($connection -f 3408, 'psp') @('--project', 'src/Psp.Api', '--context', 'PspDbContext')
Update-Database 'psp' ($connection -f 3408, 'psp') @(
    '--project', 'src/Psp.BankIntegration', '--startup-project', 'src/Psp.Api', '--context', 'BankDbContext')
Update-Database 'bank' ($connection -f 3409, 'bank') @('--project', 'src/Bank.Api')
New-DatabaseUser 'parking' $settings.PARKING_DB_PASSWORD @('status_history')
New-DatabaseUser 'psp' $settings.PSP_DB_PASSWORD @('transaction_events')
New-DatabaseUser 'bank' $settings.BANK_DB_PASSWORD @('audit_log')

Write-Host '3/6 Registrations: the PSP and the merchant in the bank, then the merchant in the PSP'
$psp = Invoke-SystemCommand 'bank-api' @(
    'register-psp', '--psp-id', 'PSP-001', '--name', 'Test PSP',
    '--callback-url', 'https://psp.localhost/bank/callbacks', '--return-url', 'https://psp.localhost/payments/return')
$settings.PSP_BANK_KEY_ID = $psp.key_id
$settings.PSP_BANK_SECRET = $psp.key_secret
$settings.PSP_BANK_CALLBACK_SECRET = $psp.callback_secret

Invoke-SystemCommand 'bank-api' @(
    'register-merchant', '--merchant-id', 'BANK-MERCH-001', '--name', 'Online parking',
    '--psp-id', 'PSP-001', '--currency', 'RSD') | Out-Null

$merchant = Invoke-SystemCommand 'psp-api-1' @(
    'register-merchant', '--merchant-id', 'PARKING-001', '--name', 'Online parking',
    '--success-url', 'https://parking.localhost/payments/success', '--failed-url', 'https://parking.localhost/payments/failed',
    '--error-url', 'https://parking.localhost/payments/error', '--webhook-url', 'https://parking.localhost/psp/webhooks',
    '--payment-method', 'CARD:bankMerchantId=BANK-MERCH-001', '--payment-method', 'QR_IPS:bankMerchantId=BANK-MERCH-001')
$settings.PARKING_PSP_KEY_ID = $merchant.api_key_id
$settings.PARKING_PSP_SECRET = $merchant.api_key_secret
$settings.PARKING_PSP_WEBHOOK_SECRET = $merchant.webhook_secret
Save-Settings

Write-Host '4/6 Starting the systems'
docker compose up --detach
Assert-Success 'Starting the systems'
Wait-Healthy 'parking.localhost/api'
Wait-Healthy 'psp.localhost'
Wait-Healthy 'bank.localhost'

Write-Host '5/6 Zones that charge all day, so parking can be bought at any time'
Invoke-Sql 'parking-db' 'parking' ("UPDATE zone_rules SET billing_start = '00:00:00', billing_end = '23:59:00', billing_days = 127; " +
    "UPDATE tariffs SET time_from = '00:00:00' WHERE time_from = '07:00:00'; " +
    "UPDATE tariffs SET time_to = '23:59:00' WHERE time_to = '21:00:00';")

Write-Host "6/6 Test users: $Drivers drivers, each with a vehicle, an account and a card, and a customer of the mobile app"
# The first driver registers like anyone else. The others are copies with the same password, written straight to the
# database: hashing a password is slow on purpose, so thousands of registrations would take many minutes.
$password = 'Load-test-driver-1'
@{ email = 'driver1@example.test'; password = $password; fullName = 'Load Test Driver' } | ConvertTo-Json |
    docker compose exec -T nginx curl --silent --show-error --fail --output /dev/null --cacert /certs/ca.pem `
        --header 'Content-Type: application/json' --data-binary '@-' https://parking.localhost/api/auth/register
Assert-Success 'Registering the first driver'

$rows = foreach ($number in 1..$Drivers) {
    [pscustomobject]@{ email = "driver$number@example.test"; password = $password; user_id = [guid]::NewGuid(); vehicle_id = [guid]::NewGuid(); plate = 'LT{0:D5}' -f $number }
}
$sql = @("SET @hash = (SELECT password_hash FROM users WHERE email = 'driver1@example.test');", 'START TRANSACTION;')
foreach ($row in $rows | Select-Object -Skip 1) {
    $sql += "INSERT INTO users (id, email, password_hash, full_name, created_at) VALUES ('$($row.user_id)', '$($row.email)', @hash, 'Load Test Driver', UTC_TIMESTAMP(6));"
    $sql += "INSERT INTO notification_settings (user_id, minutes_before, email_enabled, in_app_enabled) VALUES ('$($row.user_id)', 5, 1, 1);"
}
foreach ($row in $rows) {
    $sql += "INSERT INTO vehicles (id, user_id, plate) SELECT '$($row.vehicle_id)', id, '$($row.plate)' FROM users WHERE email = '$($row.email)';"
}
Invoke-Sql 'parking-db' 'parking' (($sql + 'COMMIT;') -join "`n")

$expiry = (Get-Date).AddYears(3).ToString('MM/yy', [Globalization.CultureInfo]::InvariantCulture)
$cards = @(Invoke-SystemCommand 'bank-api' @(
    'issue-cards', '--count', $Drivers, '--currency', 'RSD', '--balance', '10000',
    '--holder-name', 'Load Test Driver', '--brand', 'VISA', '--expiry', $expiry))
if ($cards.Count -ne $Drivers) { throw "The bank issued $($cards.Count) cards instead of $Drivers." }

New-Item -ItemType Directory -Force $dataFolder | Out-Null
$(for ($i = 0; $i -lt $Drivers; $i++) {
    [pscustomobject]@{
        email = $rows[$i].email; password = $rows[$i].password; vehicle_id = $rows[$i].vehicle_id
        pan = $cards[$i].card_number; holder_name = $cards[$i].holder_name; expiry = $cards[$i].expiry; cvv = $cards[$i].cvv
    }
}) | Export-Csv (Join-Path $dataFolder 'drivers.csv') -NoTypeInformation -Encoding UTF8

$customerPassword = 'Mobile-customer-1'
$account = Invoke-SystemCommand 'bank-api' @('open-account', '--currency', 'RSD', '--balance', '10000')
Invoke-SystemCommand 'bank-api' @(
    'register-customer', '--username', 'ana', '--full-name', 'Ana Anic', '--password', $customerPassword,
    '--account-number', $account.account_number) | Out-Null

Write-Host "Ready: https://parking.localhost"
Write-Host "Test drivers and their cards: loadtests/data/drivers.csv. Mobile app: ana / $customerPassword"
