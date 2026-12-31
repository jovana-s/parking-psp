# Creates the HTTPS certificates of the three systems in nginx/certs, signed by a local certificate authority (CA).
# The CA may sign only names under "localhost", and its key is deleted at the end, so trusting it on this computer is safe.
# Usage: .\create-certificates.ps1

$ErrorActionPreference = 'Stop'
$folder = Join-Path $PSScriptRoot 'certs'
New-Item -ItemType Directory -Force $folder | Out-Null

function Invoke-InContainer([string[]]$arguments, [string]$program = 'openssl') {
    # openssl reports its progress as errors, which would stop this script. The exit code tells the truth.
    $ErrorActionPreference = 'Continue'
    $output = docker run --rm -v "${folder}:/certs" -w /certs --entrypoint $program alpine/openssl @arguments 2>&1
    if ($LASTEXITCODE -ne 0) { throw "$program failed: $output" }
}

$key = '-newkey', 'ec', '-pkeyopt', 'ec_paramgen_curve:P-256', '-nodes', '-days', '365'

Invoke-InContainer (@('req', '-x509') + $key + @(
    '-keyout', 'ca.key', '-out', 'ca.pem', '-subj', '/CN=Parking PSP local CA',
    '-addext', 'basicConstraints=critical,CA:TRUE,pathlen:0', '-addext', 'keyUsage=critical,keyCertSign',
    '-addext', 'nameConstraints=critical,permitted;DNS:localhost'))

foreach ($system in 'parking', 'psp', 'bank') {
    New-Item -ItemType Directory -Force (Join-Path $folder $system) | Out-Null
    Invoke-InContainer (@('req', '-x509', '-CA', 'ca.pem', '-CAkey', 'ca.key') + $key + @(
        '-keyout', "$system/key.pem", '-out', "$system/cert.pem", '-subj', "/CN=$system.localhost",
        '-addext', "subjectAltName=DNS:$system.localhost", '-addext', 'basicConstraints=critical,CA:FALSE',
        '-addext', 'keyUsage=critical,digitalSignature', '-addext', 'extendedKeyUsage=serverAuth'))
}

# The services do not run as root, so they could not read the keys as openssl leaves them.
Invoke-InContainer @('644', 'parking/key.pem', 'psp/key.pem', 'bank/key.pem') -program 'chmod'
Remove-Item (Join-Path $folder 'ca.key')
Write-Host 'Certificates created in nginx/certs, valid for one year.'
