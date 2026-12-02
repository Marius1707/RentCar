# Shared helpers for the end-to-end scripts in tests/e2e (dot-source it: . "$PSScriptRoot\E2E.Common.ps1").
# No secrets here: the connection string and the admin password are read from the User Secrets of RentCar.Api.
# Test data is recognisable: companies named "E2E Rent ...", e-mails ending in "@e2e.md". Clear-E2EData deletes it.

$ErrorActionPreference = "Stop"

$script:RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$script:ApiProject = Join-Path $script:RepoRoot "src\RentCar.Api"
$script:OutDir = Join-Path $PSScriptRoot "out"
$script:Dotnet = if ($env:RENTCAR_DOTNET) { $env:RENTCAR_DOTNET } else { Join-Path $env:USERPROFILE ".dotnet\dotnet.exe" }
$script:Failures = 0
$script:StepNo = 0

New-Item -ItemType Directory -Force $script:OutDir | Out-Null

# ---------------- Output and checks ----------------

function Write-Step([string]$Text) { $script:StepNo++; Write-Host ("{0,2}. {1}" -f $script:StepNo, $Text) }

function Assert-That([bool]$Condition, [string]$Text) {
    if ($Condition) { Write-Host "    OK   $Text" } else { Write-Host "    FAIL $Text"; $script:Failures++ }
}

function Expect($Result, [int]$Status, [string]$What) {
    if ($Result.Status -ne $Status) {
        $script:Failures++
        Write-Host "    FAIL $What -> HTTP $($Result.Status) (expected $Status): $($Result.Text)"
        throw "Stopping: $What"
    }
    Write-Host "    OK   $What (HTTP $Status)"
    return $Result.Body
}

function Wait-Until([scriptblock]$Probe, [string]$What, [int]$Seconds = 30) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $value = & $Probe
        if ($value) { Write-Host "    OK   $What"; return $value }
        Start-Sleep -Milliseconds 500
    }
    $script:Failures++
    Write-Host "    FAIL $What (timeout ${Seconds}s)"
    throw "Stopping: $What"
}

function Complete-E2E([string]$Name) {
    Write-Host ""
    if ($script:Failures -eq 0) { Write-Host "$Name PASSED"; return 0 }
    Write-Host "$Name FAILED: $($script:Failures) check(s)"; return 1
}

# ---------------- HTTP ----------------

# Returns @{ Status; Body; Text } and never throws on 4xx / 5xx.
function Invoke-Api([string]$Method, [string]$Path, $Body = $null, [string]$Token = $null) {
    $headers = @{ "User-Agent" = "RentCar-E2E/1.0" }
    if ($Token) { $headers["Authorization"] = "Bearer $Token" }
    $params = @{ Method = $Method; Uri = "$($script:BaseUrl)$Path"; Headers = $headers; UseBasicParsing = $true }
    if ($null -ne $Body) {
        $params["Body"] = [System.Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Depth 10))
        $params["ContentType"] = "application/json; charset=utf-8"
    }
    try {
        $r = Invoke-WebRequest @params
        $content = if ($r.Content) { $r.Content | ConvertFrom-Json } else { $null }
        return @{ Status = [int]$r.StatusCode; Body = $content; Text = $r.Content }
    } catch [System.Net.WebException] {
        $resp = $_.Exception.Response
        if ($null -eq $resp) { throw }
        $text = (New-Object System.IO.StreamReader($resp.GetResponseStream())).ReadToEnd()
        $json = $null; try { $json = $text | ConvertFrom-Json } catch { }
        return @{ Status = [int]$resp.StatusCode; Body = $json; Text = $text }
    }
}

# ---------------- Two-factor authentication (TOTP, RFC 6238) ----------------

function ConvertFrom-Base32([string]$Text) {
    $alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
    $bytes = New-Object System.Collections.Generic.List[byte]
    $buffer = 0; $bits = 0
    foreach ($c in $Text.Trim().TrimEnd('=').ToUpperInvariant().ToCharArray()) {
        $buffer = ($buffer -shl 5) -bor $alphabet.IndexOf($c); $bits += 5
        if ($bits -ge 8) { $bytes.Add([byte](($buffer -shr ($bits - 8)) -band 0xFF)); $bits -= 8 }
        $buffer = $buffer -band 0xFFFF
    }
    return $bytes.ToArray()
}

function Get-TotpStep { [long][math]::Floor(([DateTimeOffset]::UtcNow.ToUnixTimeSeconds()) / 30) }

function Get-TotpCode([string]$Secret, [long]$Step = (Get-TotpStep)) {
    $counter = [BitConverter]::GetBytes([long]$Step); [Array]::Reverse($counter)
    $hmac = New-Object System.Security.Cryptography.HMACSHA1 -ArgumentList (, (ConvertFrom-Base32 $Secret))
    $hash = $hmac.ComputeHash($counter)
    $offset = $hash[19] -band 0x0F
    $binary = (([int]$hash[$offset] -band 0x7F) -shl 24) -bor ([int]$hash[$offset + 1] -shl 16) -bor ([int]$hash[$offset + 2] -shl 8) -bor [int]$hash[$offset + 3]
    return ($binary % 1000000).ToString("D6")
}

# Sends the code of the current time step; a step already used (replay protection, e.g. the same admin signed in by the previous
# script a few seconds ago) is answered 401 - then waits for the next 30 s step and tries again.
function Send-TotpStep([string]$Path, [string]$TwoFactorToken, [string]$Secret, [string]$What) {
    for ($try = 1; $try -le 3; $try++) {
        $r = Invoke-Api POST $Path @{ twoFactorToken = $TwoFactorToken; code = (Get-TotpCode $Secret) }
        if ($r.Status -eq 200) { Write-Host "    OK   $What (HTTP 200)"; return $r.Body }
        if ($r.Status -ne 401 -or $try -eq 3) { return (Expect $r 200 $What) }
        $wait = 31 - ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds() % 30)
        Write-Host "    ..   code of this 30 s step already used; waiting $wait s for the next one"
        Start-Sleep -Seconds $wait
    }
}

# Signs a staff user in: password, then the 2FA step. Admin / Operator without 2FA get the forced setup: the secret from the
# response is "added to the authenticator" (kept by the script) and the first code completes it. Returns @{ Token; Secret }.
function Connect-E2EStaff([string]$Email, [string]$Password, [string]$Secret = $null, [string]$What = $Email) {
    $login = Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $Email; password = $Password }) 200 "$What login (password)"
    if ($login.accessToken) { return @{ Token = $login.accessToken; Secret = $Secret } }
    if ($login.twoFactorSetupRequired) {
        $Secret = $login.twoFactorSetup.secret
        $done = Send-TotpStep "/api/identity/auth/login/2fa/setup" $login.twoFactorToken $Secret "$What 2FA setup (first authenticator code)"
        return @{ Token = $done.accessToken; Secret = $Secret; RecoveryCodes = $done.recoveryCodes }
    }
    if (-not $Secret) { throw "$What has two-factor authentication on, but the script does not know its secret." }
    $done = Send-TotpStep "/api/identity/auth/login/2fa" $login.twoFactorToken $Secret "$What 2FA code"
    return @{ Token = $done.accessToken; Secret = $Secret }
}

# The Development admin: password and TOTP secret from User Secrets (Identity:Seed:AdminPassword / AdminTotpSecret).
function Connect-E2EAdmin {
    (Connect-E2EStaff "admin@rentcar.local" (Get-UserSecret "Identity:Seed:AdminPassword") (Get-UserSecret "Identity:Seed:AdminTotpSecret") "admin").Token
}

function Save-ApiFile([string]$Path, [string]$Token, [string]$File) {
    Invoke-WebRequest -UseBasicParsing -Uri "$($script:BaseUrl)$Path" -Headers @{ Authorization = "Bearer $Token" } -OutFile $File
}

function Format-Utc([DateTime]$Value) { $Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ") }

# ---------------- Secrets and database ----------------

function Get-UserSecret([string]$Key) {
    $prefix = "$Key = "
    $line = & $script:Dotnet user-secrets list --project $script:ApiProject | Where-Object { $_.StartsWith($prefix) } | Select-Object -First 1
    if (-not $line) { throw "User secret '$Key' is not set (dotnet user-secrets set ... --project src/RentCar.Api)." }
    return $line.Substring($prefix.Length)
}

function Get-PsqlPath {
    if ($env:RENTCAR_PSQL) { return $env:RENTCAR_PSQL }
    $onPath = Get-Command psql.exe -ErrorAction SilentlyContinue
    if ($onPath) { return $onPath.Source }
    # Next to the PostgreSQL Windows service (e.g. D:\PostgreSQL\bin\pg_ctl.exe).
    $service = Get-CimInstance Win32_Service | Where-Object { $_.Name -like "postgresql*" } | Select-Object -First 1
    if ($service -and $service.PathName -match '^"?([^"]+\\bin)\\pg_ctl\.exe') { return (Join-Path $Matches[1] "psql.exe") }
    throw "psql.exe not found; set RENTCAR_PSQL to its path."
}

# Runs SQL against the RentCar database; returns the rows as "col|col" strings. The password only lives in PGPASSWORD for the call.
function Invoke-Psql([string]$Sql) {
    $cs = @{}
    foreach ($part in (Get-UserSecret "ConnectionStrings:RentCar").Split(';')) {
        if ($part -match '^\s*([^=]+)=(.*)$') { $cs[$Matches[1].Trim().ToLowerInvariant()] = $Matches[2].Trim() }
    }
    $port = if ($cs["port"]) { $cs["port"] } else { "5432" }
    $sqlFile = Join-Path $script:OutDir "query.sql"
    [System.IO.File]::WriteAllText($sqlFile, $Sql, (New-Object System.Text.UTF8Encoding($false)))
    $env:PGPASSWORD = $cs["password"]
    try {
        $rows = & (Get-PsqlPath) -h $cs["host"] -p $port -U $cs["username"] -d $cs["database"] -v ON_ERROR_STOP=1 -X -q -t -A -F "|" -f $sqlFile
        if ($LASTEXITCODE -ne 0) { throw "psql failed (exit code $LASTEXITCODE)." }
        return @($rows | Where-Object { $_ -ne "" })
    } finally {
        Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
        Remove-Item $sqlFile -ErrorAction SilentlyContinue
    }
}

# ---------------- Cleanup of the test data ----------------

# Deletes everything the E2E scripts created, in every module schema, in one transaction, plus the drawn-signature files.
# Prints how many rows were deleted per table.
# Patterns: the test data by default; Clear-DemoData.ps1 passes the demo seed's ("% Demo SRL", "%@demo.rentcar.md").
function Clear-E2EData([string]$CompanyPattern = "E2E Rent %", [string]$EmailPattern = "%@e2e.md") {
    Write-Host "Cleanup: companies '$CompanyPattern', users '$EmailPattern'"
    $sql = @'
BEGIN;
CREATE TEMP TABLE e2e_partners ON COMMIT DROP AS SELECT "Id" FROM partners.partners WHERE "Name" LIKE 'E2E Rent %';
CREATE TEMP TABLE e2e_users ON COMMIT DROP AS
    SELECT "Id" FROM identity.users WHERE "Email" LIKE '%@e2e.md' OR "PartnerId" IN (SELECT "Id" FROM e2e_partners)
        OR "Id" IN (SELECT "CustomerId" FROM booking.bookings WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners)); -- also clients anonymised by an erasure
CREATE TEMP TABLE e2e_bookings ON COMMIT DROP AS
    SELECT "Id" FROM booking.bookings
    WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "CustomerId" IN (SELECT "Id" FROM e2e_users);
CREATE TEMP TABLE e2e_vehicles ON COMMIT DROP AS SELECT "Id" FROM fleet.vehicles WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners);
CREATE TEMP TABLE e2e_contracts ON COMMIT DROP AS
    SELECT "Id" FROM contracts.contracts
    WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners);
CREATE TEMP TABLE e2e_inspections ON COMMIT DROP AS
    SELECT "Id" FROM inspections.inspections
    WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "BookingId" IN (SELECT "Id" FROM e2e_bookings);
CREATE TEMP TABLE e2e_ids ON COMMIT DROP AS
    SELECT "Id"::text AS id FROM e2e_partners UNION SELECT "Id"::text FROM e2e_users
    UNION SELECT "Id"::text FROM e2e_bookings UNION SELECT "Id"::text FROM e2e_vehicles UNION SELECT "Id"::text FROM e2e_inspections;

SELECT 'file|' || "ImageKey" FROM contracts.signatures WHERE "ContractId" IN (SELECT "Id" FROM e2e_contracts) AND "ImageKey" IS NOT NULL;
SELECT 'file|' || "ImageKey" FROM contracts.document_signatures WHERE "DocumentId" IN (SELECT "Id" FROM e2e_inspections) AND "ImageKey" IS NOT NULL;
SELECT 'file|' || jsonb_array_elements_text("Photos") FROM inspections.damages WHERE "InspectionId" IN (SELECT "Id" FROM e2e_inspections);

CREATE TEMP TABLE e2e_notification_log ON COMMIT DROP AS
    SELECT "Id", "Channel", "ProviderReference", "Attachments" FROM notifications.notification_log
    WHERE "RecipientUserId" IN (SELECT "Id" FROM e2e_users) OR "Destination" ILIKE '%@e2e.md' OR "Body" LIKE '%E2E %' OR "Subject" LIKE '%E2E %'
        OR "Subject" ~ '\mE2E ?[0-9]' OR "Body" ~ '\mE2E ?[0-9]'; -- alerts about test vehicles sent to every admin (plate "E2E6011", also of vehicles already deleted)
SELECT 'file|' || (jsonb_array_elements("Attachments") ->> 'storageKey') FROM e2e_notification_log;
SELECT 'mail|' || substring("ProviderReference" from 8) FROM e2e_notification_log WHERE "ProviderReference" LIKE 'pickup:%';
SELECT 'sms|' || regexp_replace("ProviderReference", '^(orange:.*/|moldcell:)', '') FROM e2e_notification_log WHERE "Channel" = 'Sms' AND "ProviderReference" IS NOT NULL;
WITH d AS (DELETE FROM notifications.in_app_notifications WHERE "UserId" IN (SELECT "Id" FROM e2e_users) OR "LogId" IN (SELECT "Id" FROM e2e_notification_log) RETURNING 1) SELECT 'notifications.in_app_notifications|' || count(*) FROM d;
WITH d AS (DELETE FROM notifications.preferences WHERE "UserId" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'notifications.preferences|' || count(*) FROM d;
WITH d AS (DELETE FROM notifications.notification_log WHERE "Id" IN (SELECT "Id" FROM e2e_notification_log) RETURNING 1) SELECT 'notifications.notification_log|' || count(*) FROM d;

WITH d AS (DELETE FROM maintenance.work_orders WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.work_orders|' || count(*) FROM d;
WITH d AS (DELETE FROM maintenance.service_holds WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.service_holds|' || count(*) FROM d;
WITH d AS (DELETE FROM maintenance.service_records WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.service_records|' || count(*) FROM d;
WITH d AS (DELETE FROM maintenance.plans WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.plans|' || count(*) FROM d;
WITH d AS (DELETE FROM maintenance.workshops WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.workshops|' || count(*) FROM d;
WITH d AS (DELETE FROM maintenance.alerts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'maintenance.alerts|' || count(*) FROM d;

WITH d AS (DELETE FROM inspections.damage_cases WHERE "InspectionId" IN (SELECT "Id" FROM e2e_inspections) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'inspections.damage_cases|' || count(*) FROM d;
WITH d AS (DELETE FROM inspections.damages WHERE "InspectionId" IN (SELECT "Id" FROM e2e_inspections) RETURNING 1) SELECT 'inspections.damages|' || count(*) FROM d;
WITH d AS (DELETE FROM inspections.inspections WHERE "Id" IN (SELECT "Id" FROM e2e_inspections) RETURNING 1) SELECT 'inspections.inspections|' || count(*) FROM d;
WITH d AS (DELETE FROM inspections.damage_rate_cards WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'inspections.damage_rate_cards|' || count(*) FROM d;

WITH d AS (DELETE FROM contracts.otp_challenges WHERE "ContractId" IN (SELECT "Id" FROM e2e_contracts) OR "DocumentId" IN (SELECT "Id" FROM e2e_inspections) RETURNING 1) SELECT 'contracts.otp_challenges|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.document_signatures WHERE "DocumentId" IN (SELECT "Id" FROM e2e_inspections) RETURNING 1) SELECT 'contracts.document_signatures|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.signatures WHERE "ContractId" IN (SELECT "Id" FROM e2e_contracts) RETURNING 1) SELECT 'contracts.signatures|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.addenda WHERE "ContractId" IN (SELECT "Id" FROM e2e_contracts) RETURNING 1) SELECT 'contracts.addenda|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.contract_versions WHERE "ContractId" IN (SELECT "Id" FROM e2e_contracts) RETURNING 1) SELECT 'contracts.contract_versions|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.contracts WHERE "Id" IN (SELECT "Id" FROM e2e_contracts) RETURNING 1) SELECT 'contracts.contracts|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.contract_sequences WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'contracts.contract_sequences|' || count(*) FROM d;
WITH d AS (DELETE FROM contracts.templates WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'contracts.templates|' || count(*) FROM d;

WITH d AS (DELETE FROM payments.refunds WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'payments.refunds|' || count(*) FROM d;
WITH d AS (DELETE FROM payments.billable_items WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'payments.billable_items|' || count(*) FROM d;
WITH d AS (DELETE FROM payments.invoices WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "CustomerId" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'payments.invoices|' || count(*) FROM d;
WITH d AS (DELETE FROM payments.deposits WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'payments.deposits|' || count(*) FROM d;
WITH d AS (DELETE FROM payments.payments WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) OR "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'payments.payments|' || count(*) FROM d;
WITH d AS (DELETE FROM payments.invoice_sequences WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'payments.invoice_sequences|' || count(*) FROM d;

WITH d AS (DELETE FROM booking.audit_log WHERE "BookingId" IN (SELECT "Id" FROM e2e_bookings) RETURNING 1) SELECT 'booking.audit_log|' || count(*) FROM d;
WITH d AS (DELETE FROM booking.bookings WHERE "Id" IN (SELECT "Id" FROM e2e_bookings) RETURNING 1) SELECT 'booking.bookings|' || count(*) FROM d;
WITH d AS (DELETE FROM booking.policies WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'booking.policies|' || count(*) FROM d;

WITH d AS (DELETE FROM pricing.tariffs WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'pricing.tariffs|' || count(*) FROM d;
WITH d AS (DELETE FROM pricing.extras WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'pricing.extras|' || count(*) FROM d;
WITH d AS (DELETE FROM pricing.promo_codes WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'pricing.promo_codes|' || count(*) FROM d;
WITH d AS (DELETE FROM pricing.seasons WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'pricing.seasons|' || count(*) FROM d;
WITH d AS (DELETE FROM pricing.policies WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'pricing.policies|' || count(*) FROM d;

WITH d AS (DELETE FROM fleet.vehicle_documents WHERE "VehicleId" IN (SELECT "Id" FROM e2e_vehicles) RETURNING 1) SELECT 'fleet.vehicle_documents|' || count(*) FROM d;
WITH d AS (DELETE FROM fleet.vehicles WHERE "Id" IN (SELECT "Id" FROM e2e_vehicles) RETURNING 1) SELECT 'fleet.vehicles|' || count(*) FROM d;

WITH d AS (DELETE FROM identity.loyalty_transactions WHERE "UserId" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'identity.loyalty_transactions|' || count(*) FROM d;
WITH d AS (DELETE FROM identity.refresh_tokens WHERE "UserId" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'identity.refresh_tokens|' || count(*) FROM d;
WITH d AS (DELETE FROM identity.client_profiles WHERE "UserId" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'identity.client_profiles|' || count(*) FROM d;
WITH d AS (DELETE FROM identity.users WHERE "Id" IN (SELECT "Id" FROM e2e_users) RETURNING 1) SELECT 'identity.users|' || count(*) FROM d;
WITH d AS (DELETE FROM identity.corporate_accounts WHERE "BillingEmail" LIKE '%@e2e.md' RETURNING 1) SELECT 'identity.corporate_accounts|' || count(*) FROM d;

WITH d AS (DELETE FROM partners.locations WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'partners.locations|' || count(*) FROM d;
WITH d AS (DELETE FROM partners.partners WHERE "Id" IN (SELECT "Id" FROM e2e_partners) RETURNING 1) SELECT 'partners.partners|' || count(*) FROM d;

-- Reporting read model of the test companies (and rows of companies that no longer exist: events delivered after a cleanup).
WITH d AS (DELETE FROM reporting.booking_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "CustomerId" IN (SELECT "Id" FROM e2e_users) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.booking_facts|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.vehicle_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.vehicle_facts|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.vehicle_status_changes WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.vehicle_status_changes|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.cash_movements WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.cash_movements|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.invoice_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.invoice_facts|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.damage_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.damage_facts|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.work_order_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.work_order_facts|' || count(*) FROM d;
WITH d AS (DELETE FROM reporting.document_facts WHERE "PartnerId" IN (SELECT "Id" FROM e2e_partners) OR "PartnerId" NOT IN (SELECT "Id" FROM partners.partners) RETURNING 1) SELECT 'reporting.document_facts|' || count(*) FROM d;

-- Outbox rows of the test data that are done (delivered or dead-lettered); pending ones are left to the processors.
WITH d AS (
    DELETE FROM booking.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'booking.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM fleet.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'fleet.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM identity.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'identity.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM payments.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'payments.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM maintenance.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'maintenance.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM inspections.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'inspections.outbox_messages|' || count(*) FROM d;
WITH d AS (
    DELETE FROM contracts.outbox_messages m WHERE ("ProcessedOnUtc" IS NOT NULL OR "IsDeadLettered") AND EXISTS (SELECT 1 FROM e2e_ids WHERE m."Content"::text LIKE '%' || id || '%') RETURNING 1
) SELECT 'contracts.outbox_messages|' || count(*) FROM d;
COMMIT;
'@
    $rows = Invoke-Psql ($sql.Replace("'E2E Rent %'", "'$CompanyPattern'").Replace("'%@e2e.md'", "'$EmailPattern'"))

    $files = @($rows | Where-Object { $_.StartsWith("file|") } | ForEach-Object { $_.Substring(5) })
    $storageRoot = Join-Path $script:ApiProject "App_Data\files"
    foreach ($key in $files) {
        $path = [System.IO.Path]::GetFullPath((Join-Path $storageRoot $key))
        if ($path.StartsWith($storageRoot, [StringComparison]::OrdinalIgnoreCase) -and (Test-Path $path)) { Remove-Item $path }
    }

    # Development mail (.eml) and SMS outbox files of the deleted deliveries
    $devFiles = 0
    foreach ($name in @($rows | Where-Object { $_.StartsWith("mail|") } | ForEach-Object { $_.Substring(5) })) {
        $path = Join-Path $script:MailDir $name
        if ($name -notmatch '[\\/]' -and (Test-Path $path)) { Remove-Item $path; $devFiles++ }
    }
    foreach ($reference in @($rows | Where-Object { $_.StartsWith("sms|") } | ForEach-Object { $_.Substring(4) })) {
        if ($reference -match '^[A-Za-z0-9]+$' -and (Test-Path $script:SmsDir)) {
            foreach ($f in @(Get-ChildItem $script:SmsDir -File -Filter "*-$reference.txt")) { Remove-Item $f.FullName; $devFiles++ }
        }
    }

    $counts = @($rows | Where-Object { -not ($_.StartsWith("file|") -or $_.StartsWith("mail|") -or $_.StartsWith("sms|")) } | ForEach-Object { $p = $_.Split('|'); [pscustomobject]@{ Table = $p[0]; Rows = [int]$p[1] } })
    $deleted = @($counts | Where-Object { $_.Rows -gt 0 })
    if ($deleted.Count -eq 0) { Write-Host "    nothing to delete" }
    foreach ($c in $deleted) { Write-Host ("    {0,-32} {1,5}" -f $c.Table, $c.Rows) }
    Write-Host ("    stored files removed: {0}, dev mail / SMS files removed: {1}" -f $files.Count, $devFiles)
    return $counts
}

# ---------------- API process ----------------

# Starts the built RentCar.Api (Development) unless something already answers on the URL; returns the process it started, or $null.
function Start-RentCarApi([string]$Url, [string]$LogPath, [switch]$NoBuild) {
    $script:BaseUrl = $Url
    try { Invoke-WebRequest -UseBasicParsing -Uri "$Url/openapi/v1.json" -TimeoutSec 2 | Out-Null; Write-Host "API already running at $Url (its log is not captured)"; return $null } catch { }

    if (-not $NoBuild) {
        & $script:Dotnet build (Join-Path $script:RepoRoot "RentCar.sln") -v quiet -nologo | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Build failed." }
    }

    # Run the DLL with our dotnet (the .exe apphost would look for the runtime in Program Files, which may not have .NET 10).
    $dll = Join-Path $script:ApiProject "bin\Debug\net10.0\RentCar.Api.dll"
    $saved = @{ env = $env:ASPNETCORE_ENVIRONMENT; urls = $env:ASPNETCORE_URLS }
    $env:ASPNETCORE_ENVIRONMENT = "Development"; $env:ASPNETCORE_URLS = $Url
    try {
        $process = Start-Process -FilePath $script:Dotnet -ArgumentList "`"$dll`"" -WorkingDirectory $script:ApiProject -PassThru -WindowStyle Hidden `
            -RedirectStandardOutput $LogPath -RedirectStandardError "$LogPath.err"
    } finally {
        $env:ASPNETCORE_ENVIRONMENT = $saved.env; $env:ASPNETCORE_URLS = $saved.urls
    }

    $deadline = (Get-Date).AddSeconds(60)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) { throw "API exited early; see $LogPath" }
        if (Select-String -Path $LogPath -Pattern "Now listening" -Quiet -ErrorAction SilentlyContinue) { Write-Host "API started at $Url (pid $($process.Id), log $LogPath)"; return $process }
        Start-Sleep -Milliseconds 500
    }
    Stop-Process -Id $process.Id -Force
    throw "API did not start within 60 s; see $LogPath"
}

function Stop-RentCarApi($Process) {
    if ($Process -and -not $Process.HasExited) { Stop-Process -Id $Process.Id -Force; Write-Host "API stopped (pid $($Process.Id))" }
}

# ---------------- Reusable setup for the flows ----------------

# Development: e-mails are written as .eml files (8bit body, readable as is) to App_Data/mail and the simulated SMS
# providers drop each message as a text file in App_Data/sms. The OTP message reads "... documentului <number> este <code>. ...".
$script:MailDir = Join-Path $script:ApiProject "App_Data\mail"
$script:SmsDir = Join-Path $script:ApiProject "App_Data\sms"

function Get-OtpCode([string]$Document) {
    $since = (Get-Date).AddMinutes(-30)
    $files = @(foreach ($dir in $script:MailDir, $script:SmsDir) { if (Test-Path $dir) { Get-ChildItem $dir -File | Where-Object { $_.LastWriteTime -ge $since } } })
    foreach ($file in ($files | Sort-Object Name -Descending)) {   # names start with the UTC time: newest first
        $text = Get-Content -Raw -Encoding UTF8 $file.FullName
        $found = @([regex]::Matches($text, "documentului (\S+) este (\d{6})") | Where-Object { $_.Groups[1].Value -eq $Document })
        if ($found.Count -gt 0) { return $found[-1].Groups[2].Value }
    }
    return $null
}

# Deliveries recorded by Notifications (admin log), optionally for one topic / channel.
function Get-NotificationLog($Company, [string]$Destination, [string]$Topic = $null, [string]$Channel = $null) {
    $query = "/api/notifications/admin/log?pageSize=200&destination=$([uri]::EscapeDataString($Destination))"
    if ($Topic) { $query += "&topic=$Topic" }
    if ($Channel) { $query += "&channel=$Channel" }
    $response = Invoke-Api GET $query $null $Company.Admin
    if ($response.Status -ne 200) { return @() }
    return @($response.Body.items)
}

# Waits until a message of the topic was sent to the destination; returns the log entries.
function Wait-Notification($Company, [string]$Destination, [string]$Topic, [string]$What, [string]$Channel = $null, [int]$Seconds = 30) {
    return Wait-Until { $sent = @(Get-NotificationLog $Company $Destination $Topic $Channel | Where-Object { $_.status -eq "Sent" }); if ($sent.Count -gt 0) { , $sent } } $What $Seconds
}

# A company with a location, an operator, a mechanic and an approved client. Returns their ids and tokens.
function New-E2ECompany {
    do { $run = Get-Random -Minimum 100000 -Maximum 999999 } while (($run % 10000) -in 0, 9999) # the simulated SMS providers fail numbers ending in 0000 / 9999
    $admin = Connect-E2EAdmin
    $partner = Expect (Invoke-Api POST "/api/partners" @{ name = "E2E Rent $run"; idno = "1003600$run"; contactEmail = "office$run@e2e.md"; contactPhone = "+373 22 $run"; contactPerson = $null; website = $null } $admin) 201 "partner created"
    $location = Expect (Invoke-Api POST "/api/partners/$($partner.id)/locations" @{ name = "Centru"; address = "str. Stefan cel Mare 1"; city = "Chisinau"; country = "MD"; phone = $null; latitude = $null; longitude = $null; openingHours = $null } $admin) 201 "location created"

    $password = "St4ff!$run"
    $tokens = @{}
    $secrets = @{}
    foreach ($role in "Operator", "Mechanic") {
        $email = "$($role.ToLowerInvariant())$run@e2e.md"
        Expect (Invoke-Api POST "/api/identity/users" @{ email = $email; password = $password; firstName = "E2E"; lastName = $role; role = $role; partnerId = $partner.id } $admin) 201 "$role created" | Out-Null
        $session = Connect-E2EStaff $email $password $null $role   # the Operator must set up 2FA (mandatory); the Mechanic signs in directly
        $tokens[$role] = $session.Token
        $secrets[$role] = $session.Secret
    }

    $clientEmail = "client$run@e2e.md"
    $registered = Expect (Invoke-Api POST "/api/identity/auth/register" @{ email = $clientEmail; password = $password; firstName = "Ion"; lastName = "Popescu"; phone = "+373 69 $run"; idnp = "2000000$run"; dateOfBirth = "1990-05-01"; licenseNumber = "MD$run"; licenseCategory = "B"; licenseIssuedOn = "2010-06-01"; acceptTerms = $true; acceptDataProcessing = $true; acceptMarketing = $false }) 201 "client registered"
    Expect (Invoke-Api POST "/api/identity/clients/$($registered.id)/documents/approve" $null $admin) 200 "client documents approved" | Out-Null
    $client = (Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $clientEmail; password = $password }) 200 "client login").accessToken
    Expect (Invoke-Api POST "/api/pricing/partners/$($partner.id)/tariffs" @{ vehicleClass = "Compact"; vehicleId = $null; hourlyRate = 50; dailyRate = 400; depositAmount = 3000; isActive = $true } $tokens["Operator"]) 201 "tariff created" | Out-Null

    return [pscustomobject]@{ Run = $run; Admin = $admin; Partner = $partner; Location = $location; Operator = $tokens["Operator"]; Mechanic = $tokens["Mechanic"]; Client = $client; ClientId = $registered.id
        ClientEmail = $clientEmail; ClientPhone = "+373 69 $run"; OperatorEmail = "operator$run@e2e.md"; MechanicEmail = "mechanic$run@e2e.md"; OfficeEmail = "office$run@e2e.md"; Password = $password; OperatorSecret = $secrets["Operator"] }
}

# A Compact vehicle of the company with valid RCA and ITP.
function New-E2EVehicle($Company, [int]$Number, [switch]$NoDocuments) {
    $vehicle = Expect (Invoke-Api POST "/api/fleet/vehicles" @{ partnerId = $Company.Partner.id; currentLocationId = $Company.Location.id; vin = ("WVWZZZ1KZ{0:D6}{1:D2}" -f $Company.Run, $Number); registrationNumber = "E2E $($Company.Run % 1000)$Number"; make = "Skoda"; model = "Octavia"; year = 2023; mileage = 12000; fuelType = "Diesel"; transmission = "Automatic"; seats = 5; class = "Compact"; color = "Alb"; photos = @(); features = @() } $Company.Operator) 201 "vehicle $Number registered"
    if ($NoDocuments) { return $vehicle }
    foreach ($doc in "Rca", "Itp") {
        Expect (Invoke-Api POST "/api/fleet/vehicles/$($vehicle.id)/documents" @{ type = $doc; number = "$doc-$($Company.Run)-$Number"; validFrom = (Get-Date).AddDays(-1).ToString("yyyy-MM-dd"); expiresOn = (Get-Date).AddYears(1).ToString("yyyy-MM-dd") } $Company.Operator) 201 "vehicle $Number $doc" | Out-Null
    }
    return $vehicle
}

# Client books (pickup in 10 min, 3 days), pays by card; the operator confirms. Returns the booking.
function New-E2EConfirmedBooking($Company, [string]$VehicleId, [object[]]$Extras = @(), [double]$PickupInDays = 0, [int]$Days = 3) {
    $pickup = (Get-Date).ToUniversalTime().AddMinutes(10).AddDays($PickupInDays)
    $booking = Expect (Invoke-Api POST "/api/booking/bookings" @{ vehicleId = $VehicleId; pickupAt = (Format-Utc $pickup); returnAt = (Format-Utc $pickup.AddDays($Days)); returnLocationId = $null; extras = $Extras; promoCode = $null } $Company.Client) 201 "booking held"
    Expect (Invoke-Api POST "/api/booking/my-bookings/$($booking.id)/pay" @{ method = "Card"; cardToken = "4242424242424242" } $Company.Client) 200 "booking paid" | Out-Null
    return (Expect (Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/confirm" $null $Company.Operator) 200 "booking confirmed")
}

# Waits for the contract of the booking, signs it (client OTP + drawn signature by the operator). Returns the contract.
function Complete-E2EContractSigning($Company, [string]$BookingId, [string]$LogPath = $null) {
    $contract = Wait-Until { $c = Invoke-Api GET "/api/contracts/bookings/$BookingId" $null $Company.Client; if ($c.Status -eq 200) { $c.Body } } "contract generated"
    $otp = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Email" } $Company.Client) 200 "contract code requested"
    $code = Wait-Until { Get-OtpCode $contract.number } "contract code in the e-mail (dev .eml)"
    Expect (Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $otp.challengeId; code = $code } $Company.Client) 200 "contract signed with OTP" | Out-Null
    $signed = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/handwritten-signature" @{ imageBase64 = "data:image/png;base64,$script:Png1x1" } $Company.Operator) 200 "contract drawn signature"
    Assert-That ($signed.status -eq "Signed") "contract $($signed.number) Signed"
    return $signed
}

# Valid 1x1 PNG and a minimal JPEG header (enough for the type check of the photo upload).
$script:Png1x1 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="
$script:JpegPhoto = "data:image/jpeg;base64," + [Convert]::ToBase64String([byte[]](0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0x01))
