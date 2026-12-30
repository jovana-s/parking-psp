# Prepares a clean environment for the load test: databases, registrations, and drivers with a vehicle and a card.
# Everything belongs to the Compose project "loadtests"; the development databases are not touched.
# Usage: .\prepare.ps1 -Drivers 50

param([ValidateRange(1, 5000)][int]$Drivers = 50)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$repository = Split-Path $PSScriptRoot -Parent
$envFile = Join-Path $PSScriptRoot '.env'
$dataFolder = Join-Path $PSScriptRoot 'data'
$parkingUrl = 'http://127.0.0.1:5201'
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

function Update-Database([string]$system, [string]$connection, [string[]]$arguments) {
    Push-Location (Join-Path $repository "$system\api")
    try {
        dotnet ef database update --connection $connection @arguments
        Assert-Success "Migrations of $system"
    }
    finally { Pop-Location }
}

function Wait-Healthy([string]$name, [int]$port) {
    foreach ($attempt in 1..60) {
        try { Invoke-RestMethod "http://127.0.0.1:$port/health" -TimeoutSec 5 | Out-Null; return }
        catch { Start-Sleep -Seconds 1 }
    }
    throw "$name did not become healthy."
}

function Send-Json([string]$path, $body, $session) {
    Invoke-RestMethod "$parkingUrl$path" -Method Post -ContentType 'application/json' -Body ($body | ConvertTo-Json) -WebSession $session
}

Write-Host '1/6 New secrets and empty databases'
$settings.DB_PASSWORD = [guid]::NewGuid().ToString('N')
$settings.PARKING_JWT_SECRET = New-Key
$settings.PSP_ENCRYPTION_KEY = New-Key
$settings.BANK_ENCRYPTION_KEY = New-Key
$settings.BANK_PAN_HASH_KEY = New-Key
$settings.BANK_CVV_KEY = New-Key
$settings.BANK_JWT_SECRET = New-Key
Save-Settings
docker compose down --volumes
Assert-Success 'Removing the previous load test environment'
docker compose build --quiet
Assert-Success 'Building the images'
docker compose up --detach --wait parking-db psp-db bank-db
Assert-Success 'Starting the databases'

Write-Host '2/6 Migrations'
$connection = "Server=127.0.0.1;Port={0};Database={1};User=root;Password=$($settings.DB_PASSWORD);"
Update-Database 'parking' ($connection -f 3407, 'parking') @('--project', 'src/Parking.Api')
Update-Database 'psp' ($connection -f 3408, 'psp') @('--project', 'src/Psp.Api', '--context', 'PspDbContext')
Update-Database 'psp' ($connection -f 3408, 'psp') @(
    '--project', 'src/Psp.BankIntegration', '--startup-project', 'src/Psp.Api', '--context', 'BankDbContext')
Update-Database 'bank' ($connection -f 3409, 'bank') @('--project', 'src/Bank.Api')

Write-Host '3/6 Registrations: the PSP and the merchant in the bank, then the merchant in the PSP'
$psp = Invoke-SystemCommand 'bank-api' @(
    'register-psp', '--psp-id', 'PSP-001', '--name', 'Load test PSP',
    '--callback-url', 'http://psp-api:8080/bank/callbacks', '--return-url', 'http://psp-api:8080/payments/return')
$settings.PSP_BANK_KEY_ID = $psp.key_id
$settings.PSP_BANK_SECRET = $psp.key_secret
$settings.PSP_BANK_CALLBACK_SECRET = $psp.callback_secret

Invoke-SystemCommand 'bank-api' @(
    'register-merchant', '--merchant-id', 'BANK-MERCH-001', '--name', 'Online parking',
    '--psp-id', 'PSP-001', '--currency', 'RSD') | Out-Null

# The simulated drivers do not open the result page, so its address only has to be valid.
$merchant = Invoke-SystemCommand 'psp-api' @(
    'register-merchant', '--merchant-id', 'PARKING-001', '--name', 'Online parking',
    '--success-url', 'http://parking.test/payments/success', '--failed-url', 'http://parking.test/payments/failed',
    '--error-url', 'http://parking.test/payments/error', '--webhook-url', 'http://parking-api:8080/psp/webhooks',
    '--payment-method', 'CARD:bankMerchantId=BANK-MERCH-001')
$settings.PARKING_PSP_KEY_ID = $merchant.api_key_id
$settings.PARKING_PSP_SECRET = $merchant.api_key_secret
$settings.PARKING_PSP_WEBHOOK_SECRET = $merchant.webhook_secret
Save-Settings

Write-Host '4/6 Starting the systems'
docker compose up --detach parking-api psp-api bank-api
Assert-Success 'Starting the systems'
Wait-Healthy 'parking-api' 5201
Wait-Healthy 'psp-api' 5202
Wait-Healthy 'bank-api' 5203

Write-Host '5/6 Zones that charge all day, so the test does not depend on the time'
Invoke-Sql 'parking-db' 'parking' ("UPDATE zone_rules SET billing_start = '00:00:00', billing_end = '23:59:00', billing_days = 127; " +
    "UPDATE tariffs SET time_from = '00:00:00' WHERE time_from = '07:00:00'; " +
    "UPDATE tariffs SET time_to = '23:59:00' WHERE time_to = '21:00:00';")

Write-Host "6/6 $Drivers drivers, each with a vehicle, an account and a card"
# The first driver registers like anyone else. The others are copies with the same password, written straight to the
# database: hashing a password is slow on purpose, so thousands of registrations would take many minutes.
$password = 'Load-test-driver-1'
$session = New-Object Microsoft.PowerShell.Commands.WebRequestSession
Send-Json '/auth/register' @{ email = 'driver1@example.test'; password = $password; fullName = 'Load Test Driver' } $session | Out-Null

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

Write-Host "Ready. Test drivers: $Drivers, in loadtests/data/drivers.csv"
