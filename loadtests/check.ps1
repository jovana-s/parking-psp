# Compares every payment in the three databases after a load test: no payment lost, charged twice or with a different amount.
# Run it when all drivers have finished. Ends with exit code 1 if anything is wrong.
# Usage: .\check.ps1

$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$password = ((Get-Content '.env' | Where-Object { $_ -like 'DB_PASSWORD=*' }) -split '=', 2)[1]
$problems = New-Object System.Collections.Generic.List[string]

function Get-Rows([string]$database, [string]$sql) {
    $output = $sql | docker compose exec -T -e "MYSQL_PWD=$password" "$database-db" mysql -uroot $database --batch
    if ($LASTEXITCODE -ne 0) { throw "The $database database could not be read." }
    $output | ConvertFrom-Csv -Delimiter "`t"
}

# The successful payments of one system, by GLOBAL_TRANSACTION_ID, which all three systems store.
function Get-Payments([string]$database, [string]$sql) {
    $payments = @{}
    foreach ($row in @(Get-Rows $database $sql)) {
        if ($payments.ContainsKey($row.id)) { $problems.Add("${database}: payment $($row.id) is there twice") }
        $payments[$row.id] = "$($row.amount) $($row.currency)"
    }
    $payments
}

# Every row the query returns is a problem.
function Assert-None([string]$database, [string]$problem, [string]$sql) {
    $rows = @(Get-Rows $database $sql)
    if ($rows.Count -gt 0) { $problems.Add("${database}: $problem ($($rows.Count))") }
}

$bank = Get-Payments 'bank' "SELECT t.global_transaction_id AS id, h.amount, a.currency FROM holds h
    JOIN bank_transactions t ON t.id = h.bank_transaction_id JOIN accounts a ON a.id = h.account_id WHERE h.status = 'ACTIVE';"
$psp = Get-Payments 'psp' "SELECT global_transaction_id AS id, amount, currency FROM transactions WHERE status = 'SUCCESS';"
$parking = Get-Payments 'parking' "SELECT global_transaction_id AS id, amount, currency FROM parking_orders WHERE status = 'PAID';"

# The same payments with the same amounts everywhere. The bank holds the money, so the others are compared with it.
foreach ($other in @{ name = 'psp'; payments = $psp }, @{ name = 'parking'; payments = $parking }) {
    foreach ($id in $bank.Keys) {
        if (-not $other.payments.ContainsKey($id)) { $problems.Add("$($other.name): payment $id is missing, but the bank holds $($bank[$id])") }
        elseif ($other.payments[$id] -ne $bank[$id]) { $problems.Add("$($other.name): payment $id has $($other.payments[$id]), the bank holds $($bank[$id])") }
    }
    foreach ($id in $other.payments.Keys) {
        if (-not $bank.ContainsKey($id)) { $problems.Add("$($other.name): payment $id is successful, but the bank holds no money for it") }
    }
}

Assert-None 'bank' 'accounts whose reserved amount is not the sum of their holds' "SELECT a.id FROM accounts a
    LEFT JOIN holds h ON h.account_id = a.id AND h.status = 'ACTIVE' GROUP BY a.id, a.reserved HAVING a.reserved <> COALESCE(SUM(h.amount), 0);"
Assert-None 'bank' 'accounts with more reserved than they have' 'SELECT id FROM accounts WHERE reserved > balance;'
Assert-None 'psp' 'webhooks not delivered' "SELECT id FROM webhook_outbox WHERE status <> 'DELIVERED';"
Assert-None 'psp' 'transactions without an outcome' "SELECT id FROM transactions WHERE status IN ('INITIATED', 'AWAITING_PAYMENT');"
Assert-None 'parking' 'orders without an outcome' "SELECT id FROM parking_orders WHERE status = 'PENDING_PAYMENT';"
Assert-None 'parking' 'paid orders without an active session' "SELECT o.id FROM parking_orders o
    JOIN parking_sessions s ON s.id = o.session_id WHERE o.status = 'PAID' AND s.status NOT IN ('ACTIVE', 'EXPIRED');"
Assert-None 'parking' 'active sessions without a paid order' "SELECT s.id FROM parking_sessions s
    WHERE s.status = 'ACTIVE' AND NOT EXISTS (SELECT 1 FROM parking_orders o WHERE o.session_id = s.id AND o.status = 'PAID');"

Write-Host "Successful payments: bank $($bank.Count), PSP $($psp.Count), Parking $($parking.Count)"
if ($bank.Count -eq 0) { $problems.Add('there are no payments to compare') }
if ($problems.Count -gt 0) {
    $problems | Select-Object -First 20 | ForEach-Object { Write-Host "  PROBLEM $_" }
    Write-Host "Failed: $($problems.Count) problem(s)."
    exit 1
}
Write-Host 'OK: every payment is the same in all three systems.'
