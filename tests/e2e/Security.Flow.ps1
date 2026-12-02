# E2E: security, robustness and GDPR on the real API + PostgreSQL.
#   A) platform: /health (database + migrations, outbox, jobs), security headers, correlation id, CORS, ProblemDetails and
#      the unified validation error
#   B) sign-in: 2FA forced for Admin / Operator (TOTP), optional for clients (setup, recovery code), cannot be turned off by an
#      operator; password policy; lockout after 5 failures
#   C) GDPR: consents at registration (+ marketing withdrawn), identity document photo, data export (ZIP per module), erasure
#      refused with an open booking, then done: account anonymised, notifications log stripped (event to the modules); retention job
#   D) rate limiting on the login endpoint (429 + Retry-After)
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Security.Flow.ps1
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-security.log" }

# Raw call: status, headers and body text (Invoke-Api only returns the parsed body).
function Invoke-Raw([string]$Method, [string]$Path, [hashtable]$Headers = @{}, [string]$Body = $null) {
    $params = @{ Method = $Method; Uri = "$BaseUrl$Path"; Headers = $Headers; UseBasicParsing = $true }
    if ($Body) { $params["Body"] = [System.Text.Encoding]::UTF8.GetBytes($Body); $params["ContentType"] = "application/json" }
    try {
        $r = Invoke-WebRequest @params
        return @{ Status = [int]$r.StatusCode; Headers = $r.Headers; Text = $r.Content }
    } catch [System.Net.WebException] {
        $resp = $_.Exception.Response
        $text = (New-Object System.IO.StreamReader($resp.GetResponseStream())).ReadToEnd()
        return @{ Status = [int]$resp.StatusCode; Headers = $resp.Headers; Text = $text }
    }
}

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild
if (-not $api -and -not $ApiLog) { throw "An API is already running at $BaseUrl; stop it first." }

try {
    # =================== A) platform ===================
    Write-Step "A. /health: database + migrations, outbox, jobs"
    $health = Invoke-Raw GET "/health"
    $h = $health.Text | ConvertFrom-Json
    Assert-That ($health.Status -eq 200 -and $h.checks.database.status -eq "Healthy") "database Healthy ($($h.checks.database.description))"
    Assert-That ($h.checks.outbox -and $h.checks.jobs) "outbox ($($h.checks.outbox.status)) and jobs ($($h.checks.jobs.status)) checks present; overall $($h.status)"
    Assert-That ((Invoke-Raw GET "/health/live").Status -eq 200) "/health/live answers 200"

    Write-Step "A. Security headers and correlation id"
    $r = Invoke-Raw GET "/api/pricing/partners/$([guid]::NewGuid())/tariffs" @{ "X-Correlation-Id" = "e2e-corr-42" }
    Assert-That ($r.Headers["X-Content-Type-Options"] -eq "nosniff" -and $r.Headers["X-Frame-Options"] -eq "DENY") "nosniff, X-Frame-Options DENY"
    Assert-That ($r.Headers["Content-Security-Policy"] -like "default-src 'none'*" -and $r.Headers["Referrer-Policy"] -eq "no-referrer") "CSP and Referrer-Policy"
    Assert-That ($r.Headers["X-Correlation-Id"] -eq "e2e-corr-42") "correlation id echoed"
    $problem = $r.Text | ConvertFrom-Json
    Assert-That ($r.Status -eq 401 -and $problem.correlationId -eq "e2e-corr-42" -and $problem.status -eq 401) "401 as ProblemDetails with the correlation id"
    $missing = Invoke-Raw GET "/api/no-such-endpoint"
    Assert-That ($missing.Status -eq 404 -and ($missing.Text | ConvertFrom-Json).correlationId) "unknown route: 404 ProblemDetails"

    Write-Step "A. CORS for the frontend origin only"
    $preflight = Invoke-Raw OPTIONS "/api/identity/auth/login" @{ Origin = "http://localhost:5173"; "Access-Control-Request-Method" = "POST"; "Access-Control-Request-Headers" = "content-type" }
    Assert-That ($preflight.Headers["Access-Control-Allow-Origin"] -eq "http://localhost:5173" -and $preflight.Headers["Access-Control-Allow-Credentials"] -eq "true") "allowed origin: ACAO + credentials"
    $evil = Invoke-Raw OPTIONS "/api/identity/auth/login" @{ Origin = "https://evil.example"; "Access-Control-Request-Method" = "POST" }
    Assert-That (-not $evil.Headers["Access-Control-Allow-Origin"]) "other origin: no ACAO"

    Write-Step "A. Unified validation error (400, title Validation, errors per field)"
    $bad = Invoke-Raw POST "/api/identity/auth/register" @{} '{"email":"x","password":"weak","firstName":"","lastName":"","phone":"1","idnp":"1","dateOfBirth":"2020-01-01","licenseNumber":"","licenseCategory":"","licenseIssuedOn":"2020-01-01"}'
    $vp = $bad.Text | ConvertFrom-Json
    Assert-That ($bad.Status -eq 400 -and $vp.title -eq "Validation" -and $vp.errors.Password -and $vp.errors.AcceptTerms -and $vp.errors.Idnp) "400: Password, AcceptTerms, Idnp ... ($(@($vp.errors.PSObject.Properties).Count) fields)"

    # =================== B) sign-in ===================
    Write-Step "B. Company: admin with 2FA, operator forced to set up 2FA, mechanic without"
    $co = New-E2ECompany
    Assert-That ($co.OperatorSecret.Length -eq 32) "operator added the authenticator at the first sign-in (secret received once)"
    $again = Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $co.OperatorEmail; password = $co.Password }) 200 "operator signs in again"
    Assert-That ($again.twoFactorRequired -and -not $again.accessToken) "now the code is required (no token after the password)"
    $wrong = Invoke-Api POST "/api/identity/auth/login/2fa" @{ twoFactorToken = $again.twoFactorToken; code = "000000" }
    Assert-That ($wrong.Status -eq 401 -and $wrong.Body.title -eq "Identity.TwoFactor.InvalidCode") "wrong code: 401"
    $off = Invoke-Api POST "/api/identity/me/2fa/disable" @{ code = "000000" } $co.Operator
    Assert-That ($off.Status -eq 409 -and $off.Body.title -eq "Identity.TwoFactor.Required") "an operator cannot turn 2FA off (409)"
    $me = Expect (Invoke-Api GET "/api/identity/me" $null $co.Operator) 200 "operator profile"
    Assert-That ($me.twoFactorEnabled) "twoFactorEnabled = true"

    Write-Step "B. Password policy"
    $weak = Invoke-Api POST "/api/identity/auth/register" @{ email = "weak$($co.Run)@e2e.md"; password = "Password123!"; firstName = "A"; lastName = "B"; phone = "+373 68 111 222"; idnp = "2000002$($co.Run)"; dateOfBirth = "1990-01-01"; licenseNumber = "W1"; licenseCategory = "B"; licenseIssuedOn = "2010-01-01"; acceptTerms = $true; acceptDataProcessing = $true }
    Assert-That ($weak.Status -eq 400 -and $weak.Body.errors.Password) "a common password is refused: $($weak.Body.errors.Password -join ' ')"

    Write-Step "B. Client: optional 2FA (setup, recovery code)"
    $setup = Expect (Invoke-Api POST "/api/identity/me/2fa/setup" $null $co.Client) 200 "client starts 2FA setup"
    Assert-That ($setup.otpAuthUri -like "otpauth://totp/RentCar:*") "otpauth URI for Google Authenticator"
    $codes = Expect (Invoke-Api POST "/api/identity/me/2fa/enable" @{ code = (Get-TotpCode $setup.secret) } $co.Client) 200 "enabled with the first code"
    Assert-That (@($codes.recoveryCodes).Count -eq 8) "8 recovery codes"
    $step1 = Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $co.ClientEmail; password = $co.Password }) 200 "client password step"
    $withRecovery = Expect (Invoke-Api POST "/api/identity/auth/login/2fa" @{ twoFactorToken = $step1.twoFactorToken; code = $codes.recoveryCodes[0] }) 200 "signed in with a recovery code"
    Assert-That ([bool]$withRecovery.accessToken) "tokens issued"
    $co.Client = $withRecovery.accessToken
    $step1 = Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $co.ClientEmail; password = $co.Password }) 200 "client password step again"
    $reused = Invoke-Api POST "/api/identity/auth/login/2fa" @{ twoFactorToken = $step1.twoFactorToken; code = $codes.recoveryCodes[0] }
    Assert-That ($reused.Status -eq 401) "the same recovery code does not work twice"

    Write-Step "B. Lockout after 5 failures"
    $victim = "lock$($co.Run)@e2e.md"
    Expect (Invoke-Api POST "/api/identity/auth/register" @{ email = $victim; password = $co.Password; firstName = "Lock"; lastName = "Test"; phone = "+373 68 222 333"; idnp = "2000003$($co.Run)"; dateOfBirth = "1990-01-01"; licenseNumber = "L1"; licenseCategory = "B"; licenseIssuedOn = "2010-01-01"; acceptTerms = $true; acceptDataProcessing = $true }) 201 "client registered" | Out-Null
    $statuses = @(1..5 | ForEach-Object { (Invoke-Api POST "/api/identity/auth/login" @{ email = $victim; password = "Wrong!Pass123" }).Status })
    Assert-That (($statuses[0..3] -join ",") -eq "401,401,401,401" -and $statuses[4] -eq 429) "4 x 401, then 429 ($($statuses -join ','))"
    $locked = Invoke-Api POST "/api/identity/auth/login" @{ email = $victim; password = $co.Password }
    Assert-That ($locked.Status -eq 429 -and $locked.Body.title -eq "Identity.LockedOut") "even the right password: 429 Identity.LockedOut"

    # =================== C) GDPR ===================
    Write-Step "C. Consents recorded at registration; marketing given then withdrawn"
    $consents = @(Expect (Invoke-Api GET "/api/identity/me/consents" $null $co.Client) 200 "my consents")
    Assert-That ($consents.Count -eq 3 -and @($consents | Where-Object { $_.type -in "Terms", "DataProcessing" -and $_.granted }).Count -eq 2 -and $consents[0].version) "terms + data processing granted, marketing $(($consents | Where-Object type -eq 'Marketing').granted) (version $($consents[0].version))"
    Expect (Invoke-Api PUT "/api/identity/me/consents/marketing" @{ granted = $true } $co.Client) 200 "marketing granted" | Out-Null
    $after = @(Expect (Invoke-Api PUT "/api/identity/me/consents/marketing" @{ granted = $false } $co.Client) 200 "marketing withdrawn")
    Assert-That (-not ($after | Where-Object type -eq "Marketing").granted) "marketing now withdrawn"

    Write-Step "C. Identity document photo (seen by the operator reviewing the documents)"
    $png = "data:image/png;base64," + $script:Png1x1
    $photo = Expect (Invoke-Api POST "/api/identity/me/documents/photos" @{ kind = "IdentityCard"; imageBase64 = $png } $co.Client) 201 "photo uploaded"
    $photos = @(Expect (Invoke-Api GET "/api/identity/clients/$($co.ClientId)/documents/photos" $null $co.Operator) 200 "operator lists the photos")
    Assert-That ($photos.Count -eq 1 -and $photos[0].contentType -eq "image/png") "1 PNG"
    $pdf = Invoke-Api POST "/api/identity/me/documents/photos" @{ kind = "IdentityCard"; imageBase64 = "JVBERi0xLjc=" } $co.Client
    Assert-That ($pdf.Status -eq 400) "a PDF is refused (400)"

    Write-Step "C. Erasure refused while a booking is open"
    $car = New-E2EVehicle $co 1
    $booking = New-E2EConfirmedBooking $co $car.id -PickupInDays 3 -Days 2
    $refused = Invoke-Api POST "/api/identity/me/erasure" $null $co.Client
    Assert-That ($refused.Status -eq 409 -and $refused.Body.title -eq "Identity.Erasure.OpenBookings") "409 OpenBookings"
    Wait-Notification $co $co.ClientEmail "BookingConfirmed" "the client got the confirmation (to be stripped later)" | Out-Null
    Expect (Invoke-Api POST "/api/booking/my-bookings/$($booking.id)/cancel" @{ reason = "GDPR test" } $co.Client) 200 "booking cancelled (free, more than 48 h before pickup)" | Out-Null

    Write-Step "C. Export of my data (ZIP, one JSON per module + photos)"
    $zipFile = Join-Path $OutDir "security-export.zip"
    Save-ApiFile "/api/identity/me/data-export" $co.Client $zipFile
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipFile)
    $entries = @($zip.Entries | ForEach-Object { $_.FullName }); $zip.Dispose()
    foreach ($name in "manifest.json", "identity.json", "booking.json", "payments.json", "notifications.json") { Assert-That ($entries -contains $name) "export contains $name" }
    Assert-That (@($entries | Where-Object { $_ -like "documents/IdentityCard-*" }).Count -eq 1) "export contains the document photo"

    Write-Step "C. Erasure: account anonymised, the modules forget the rest (outbox event)"
    $erased = Expect (Invoke-Api POST "/api/identity/me/erasure" $null $co.Client) 200 "erasure"
    $client = Expect (Invoke-Api GET "/api/identity/clients/$($co.ClientId)" $null $co.Admin) 200 "admin reads the client"
    Assert-That ($client.email -like "erased-*@anonymized.invalid" -and $client.firstName -eq "Anonim" -and -not $client.isActive) "e-mail / name replaced, account closed"
    Assert-That ((Invoke-Api POST "/api/identity/auth/login" @{ email = $co.ClientEmail; password = $co.Password }).Status -eq 401) "the old credentials no longer work"
    Wait-Until { @(Get-NotificationLog $co $co.ClientEmail).Count -eq 0 } "Notifications: no delivery left with the client's address" | Out-Null
    $photosAfter = Invoke-Api GET "/api/identity/clients/$($co.ClientId)/documents/photos" $null $co.Operator
    Assert-That ($photosAfter.Status -eq 200 -and $photosAfter.Text.Trim() -eq "[]") "document photos deleted"
    Assert-That ((Invoke-Api POST "/api/identity/clients/$($co.ClientId)/erasure" $null $co.Admin).Status -eq 409) "a second erasure: 409 AlreadyAnonymized"

    Write-Step "C. Retention job (Admin)"
    $retention = Expect (Invoke-Api POST "/api/identity/clients/documents/retention/run" $null $co.Admin) 200 "retention run"
    Assert-That ($null -ne $retention.photosDeleted) "checked $($retention.clientsChecked) client(s), deleted $($retention.photosDeleted) photo(s)"

    # =================== D) rate limiting ===================
    Write-Step "D. Rate limiting on the sign-in endpoints (per IP)"
    $limited = $null
    for ($i = 0; $i -lt 40 -and -not $limited; $i++) {
        $attempt = Invoke-Raw POST "/api/identity/auth/login" @{} '{"email":"nobody@e2e.md","password":"Nope!Nope123"}'
        if ($attempt.Status -eq 429) { $limited = $attempt }
    }
    Assert-That ($null -ne $limited -and ($limited.Text | ConvertFrom-Json).title -eq "RateLimited" -and $limited.Headers["Retry-After"]) "429 RateLimited after $i calls, Retry-After $($limited.Headers['Retry-After']) s"

    Write-Host ""
    if (Test-Path $log) {
        $errors = @(Select-String -Path $log -Pattern "\] (ERR|FTL) " -ErrorAction SilentlyContinue)
        Assert-That ($errors.Count -eq 0) "no errors in the API log ($($errors.Count))"
    }
} catch {
    Write-Host "    ERROR $($_.Exception.Message)"
    if ($script:Failures -eq 0) { $script:Failures++ }
} finally {
    if (-not $KeepData) { Start-Sleep -Seconds 3 }
    Stop-RentCarApi $api
    if (-not $KeepData) { Clear-E2EData | Out-Null }
}

exit (Complete-E2E "Security E2E")
