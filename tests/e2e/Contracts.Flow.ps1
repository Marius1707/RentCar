# E2E: confirmation -> Draft contract -> OTP -> signing -> handover -> extension + addendum -> return -> Closed,
# plus the OTP rate limit (3 codes / 10 min per contract), versions, comparison and the PDF.
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Contracts.Flow.ps1
#
# Needs PostgreSQL with all migrations applied and the User Secrets of RentCar.Api. Deletes the data of earlier E2E
# runs first, so it can be run again. Starts the API itself (OTP codes are read from its log, written by the
# Notifications stub); with an API already running, pass -ApiLog with the path of that API's console log.
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-contracts.log" }

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild
if (-not $api -and -not $ApiLog) { throw "An API is already running at $BaseUrl; stop it, or pass -ApiLog <its console log> (the OTP codes are read from there)." }

try {
    do { $run = Get-Random -Minimum 100000 -Maximum 999999 } while (($run % 10000) -in 0, 9999) # simulated SMS providers fail numbers ending in 0000 / 9999
    $card = "4242424242424242"

    # ---------------- Setup ----------------
    Write-Step "Setup: company, location, operator, vehicle with RCA/ITP, tariff"
    $admin = Connect-E2EAdmin

    $partner = Expect (Invoke-Api POST "/api/partners" @{ name = "E2E Rent $run"; idno = "1003600$run"; contactEmail = "office$run@e2e.md"; contactPhone = "+373 22 $run"; contactPerson = $null; website = $null } $admin) 201 "partner created"
    $location = Expect (Invoke-Api POST "/api/partners/$($partner.id)/locations" @{ name = "Centru"; address = "str. Stefan cel Mare 1"; city = "Chisinau"; country = "MD"; phone = $null; latitude = $null; longitude = $null; openingHours = $null } $admin) 201 "location created"

    $opPassword = "Op3rator!$run"
    Expect (Invoke-Api POST "/api/identity/users" @{ email = "op$run@e2e.md"; password = $opPassword; firstName = "Ana"; lastName = "Operator"; role = "Operator"; partnerId = $partner.id } $admin) 201 "operator created" | Out-Null
    $op = (Connect-E2EStaff "op$run@e2e.md" $opPassword $null "operator").Token   # 2FA setup forced for operators

    $vehicle = Expect (Invoke-Api POST "/api/fleet/vehicles" @{ partnerId = $partner.id; currentLocationId = $location.id; vin = ("WVWZZZ1KZ8{0:D6}1" -f $run); registrationNumber = "E2E $($run % 1000)"; make = "Skoda"; model = "Octavia"; year = 2023; mileage = 12000; fuelType = "Diesel"; transmission = "Automatic"; seats = 5; class = "Compact"; color = "Alb"; photos = @(); features = @() } $op) 201 "vehicle registered"
    foreach ($doc in "Rca", "Itp") {
        Expect (Invoke-Api POST "/api/fleet/vehicles/$($vehicle.id)/documents" @{ type = $doc; number = "$doc-$run"; validFrom = (Get-Date).AddDays(-1).ToString("yyyy-MM-dd"); expiresOn = (Get-Date).AddYears(1).ToString("yyyy-MM-dd") } $op) 201 "document $doc added" | Out-Null
    }
    Expect (Invoke-Api POST "/api/pricing/partners/$($partner.id)/tariffs" @{ vehicleClass = "Compact"; vehicleId = $null; hourlyRate = 50; dailyRate = 400; depositAmount = 1000; isActive = $true } $op) 201 "tariff created" | Out-Null

    Write-Step "Client registers; admin approves the documents"
    $clientEmail = "client$run@e2e.md"; $clientPassword = "Cl1ent!$run"
    $registered = Expect (Invoke-Api POST "/api/identity/auth/register" @{ email = $clientEmail; password = $clientPassword; firstName = "Ion"; lastName = "Popescu"; phone = "+373 69 $run"; idnp = "2000000$run"; dateOfBirth = "1990-05-01"; licenseNumber = "MD$run"; licenseCategory = "B"; licenseIssuedOn = "2010-06-01"; acceptTerms = $true; acceptDataProcessing = $true }) 201 "client registered"
    Expect (Invoke-Api POST "/api/identity/clients/$($registered.id)/documents/approve" $null $admin) 200 "documents approved" | Out-Null
    $client = (Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = $clientEmail; password = $clientPassword }) 200 "client login").accessToken

    # ---------------- Booking -> confirmation ----------------
    Write-Step "Client books (pickup in 10 min, 3 days) and pays by card"
    $pickup = (Get-Date).ToUniversalTime().AddMinutes(10); $return = $pickup.AddDays(3)
    $booking = Expect (Invoke-Api POST "/api/booking/bookings" @{ vehicleId = $vehicle.id; pickupAt = (Format-Utc $pickup); returnAt = (Format-Utc $return); returnLocationId = $null; extras = @(); promoCode = $null } $client) 201 "booking held"
    $paid = Expect (Invoke-Api POST "/api/booking/my-bookings/$($booking.id)/pay" @{ method = "Card"; cardToken = $card } $client) 200 "paid"
    Assert-That ($paid.status -eq "PendingConfirmation") "booking PendingConfirmation"

    Write-Step "Operator confirms -> Contracts generates the Draft contract (outbox)"
    $confirmed = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/confirm" $null $op) 200 "confirmed"
    $contract = Wait-Until { $c = Invoke-Api GET "/api/contracts/bookings/$($booking.id)" $null $client; if ($c.Status -eq 200) { $c.Body } } "Draft contract generated"
    Assert-That ($contract.status -eq "Draft") "status Draft"
    Assert-That ($contract.number -match "^CTR-\d{4}-000001$") "number $($contract.number) (first of the company this year)"
    Assert-That ($contract.version -eq 1) "version 1"
    Assert-That ($contract.terms.total -eq $confirmed.totalPrice) "price from the booking ($($contract.terms.total))"
    Assert-That ($contract.terms.conditions -like "*E2E Rent $run*" -and $contract.terms.conditions -notlike "*{{*") "conditions filled in from the template"
    Assert-That (($contract.missingSignatures -join ",") -eq "Otp,Handwritten") "needs OTP + drawn signature"

    Write-Step "Handover before signing is refused"
    $startRequest = @{ mileage = 12000; fuelLevelPercent = 100; notes = $null; depositMethod = "Card"; cardToken = $card }
    $early = Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/start-rental" $startRequest $op
    Assert-That ($early.Status -eq 409 -and $early.Body.title -eq "Booking.ContractNotSigned") "409 Booking.ContractNotSigned"

    # ---------------- Signing ----------------
    Write-Step "OTP: request, wrong code, right code"
    $otp = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Email" } $client) 200 "code requested"
    Assert-That ($otp.sentTo -like "c*@e2e.md" -and $otp.attemptsLeft -eq 3) "sent to $($otp.sentTo), 3 attempts"
    $code = Wait-Until { Get-OtpCode $contract.number } "code found in the e-mail (dev .eml)"
    $wrongCode = if ($code -eq "000000") { "111111" } else { "000000" }
    $wrong = Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $otp.challengeId; code = $wrongCode } $client
    Assert-That ($wrong.Status -eq 400 -and $wrong.Body.title -eq "Contracts.OtpInvalid") "wrong code -> 400 OtpInvalid ($($wrong.Body.detail))"
    $afterOtp = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $otp.challengeId; code = $code } $client) 200 "signed with OTP"
    Assert-That ($afterOtp.status -eq "PendingSignature" -and ($afterOtp.missingSignatures -join ",") -eq "Handwritten") "PendingSignature, drawn signature missing"

    Write-Step "Operator uploads the signature drawn at the counter"
    $png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII="
    $signed = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/handwritten-signature" @{ imageBase64 = "data:image/png;base64,$png" } $op) 200 "drawn signature saved"
    Assert-That ($signed.status -eq "Signed") "contract Signed"
    $sigs = @($signed.signatures)
    Assert-That ($sigs.Count -eq 2) "2 signatures"
    Assert-That (@($sigs | Where-Object { $_.contentHash -eq $signed.contentHash -and $_.ipAddress -and $_.userAgent -eq "RentCar-E2E/1.0" }).Count -eq 2) "each with IP, user agent and the content hash $($signed.contentHash.Substring(0, 12))..."

    # ---------------- Handover ----------------
    Write-Step "Handover (StartRental) -> booking Active, contract Active"
    $started = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/start-rental" $startRequest $op) 200 "rental started"
    Assert-That ($started.status -eq "Active" -and $started.contractNumber -eq $contract.number) "booking Active with contract $($started.contractNumber)"
    Wait-Until { (Invoke-Api GET "/api/contracts/$($contract.id)" $null $client).Body.status -eq "Active" } "contract Active (RentalStarted event)" | Out-Null

    # ---------------- Extension -> addendum ----------------
    Write-Step "Operator extends by one day -> memento + addendum"
    $extended = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/extend" @{ newReturnAt = (Format-Utc $return.AddDays(1)) } $op) 200 "extended"
    $amended = Wait-Until { $c = (Invoke-Api GET "/api/contracts/$($contract.id)" $null $client).Body; if ($c.version -eq 2) { $c } } "contract version 2"
    $addendum = @($amended.addenda)[0]
    Assert-That ($addendum.number -eq "$($contract.number)-A01" -and $addendum.kind -eq "Extension") "addendum $($addendum.number) (Extension)"
    Assert-That ($addendum.status -eq "PendingSignature" -and $amended.hasUnsignedAddenda) "addendum waits for the client's signature"
    Assert-That ($amended.terms.total -eq $extended.totalPrice) "new total $($amended.terms.total) = booking total"
    Assert-That ($amended.status -eq "Active") "contract still Active"

    Write-Step "OTP rate limit (3 codes / 10 min per contract) and addendum signing"
    $a1 = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Email"; addendumId = $addendum.id } $client) 200 "addendum code #1 (2nd code of the contract)"
    $a2 = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Sms"; addendumId = $addendum.id } $client) 200 "addendum code #2 by SMS (3rd code)"
    $limited = Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Email"; addendumId = $addendum.id } $client
    Assert-That ($limited.Status -eq 429 -and $limited.Body.title -eq "Contracts.OtpRateLimited") "4th code -> 429 OtpRateLimited ($($limited.Body.detail))"
    $addendumCode = Wait-Until { Get-OtpCode $addendum.number } "addendum code found in the e-mail (dev .eml)"
    $old = Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $a1.challengeId; code = $addendumCode } $client
    Assert-That ($old.Status -eq 409 -and $old.Body.title -eq "Contracts.OtpSuperseded") "older code replaced by the newer one -> 409 OtpSuperseded"
    $afterAddendum = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $a2.challengeId; code = $addendumCode } $client) 200 "addendum signed with the latest code"
    Assert-That (@($afterAddendum.addenda)[0].status -eq "Signed" -and -not $afterAddendum.hasUnsignedAddenda) "addendum Signed"

    Write-Step "Versions, comparison, PDF, tenant checks"
    $versions = @(Expect (Invoke-Api GET "/api/contracts/$($contract.id)/versions" $null $client) 200 "versions listed")
    Assert-That ((($versions | ForEach-Object { $_.version }) -join ",") -eq "1,2" -and $versions[-1].isCurrent) "versions 1, 2 (current)"
    $v1 = Expect (Invoke-Api GET "/api/contracts/$($contract.id)/versions/1" $null $client) 200 "version 1 snapshot"
    Assert-That ($v1.terms.period.returnAt -ne $amended.terms.period.returnAt) "v1 keeps the old return time ($($v1.terms.period.returnAt))"
    $cmp = Expect (Invoke-Api GET "/api/contracts/$($contract.id)/compare?version=1" $null $client) 200 "compare v1 -> current"
    $fields = @($cmp.differences | ForEach-Object { $_.field })
    Assert-That (($fields -join ",") -eq "Period.ReturnAt,Total,PriceLines") "differences: $(($fields | Select-Object -Unique) -join ', ')"
    $pdfPath = Join-Path $OutDir "$($contract.number).pdf"
    Save-ApiFile "/api/contracts/$($contract.id)/pdf" $client $pdfPath
    $head = [System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($pdfPath), 0, 4)
    Assert-That ($head -eq "%PDF") "PDF downloaded ($((Get-Item $pdfPath).Length) bytes, $pdfPath)"
    Assert-That ((Invoke-Api GET "/api/contracts/$($contract.id)" $null $admin).Status -eq 200) "admin sees the contract"
    $stranger = Expect (Invoke-Api POST "/api/identity/auth/register" @{ email = "other$run@e2e.md"; password = $clientPassword; firstName = "Alt"; lastName = "Client"; phone = "+373 68 $run"; idnp = "2000001$run"; dateOfBirth = "1991-01-01"; licenseNumber = "MX$run"; licenseCategory = "B"; licenseIssuedOn = "2011-01-01"; acceptTerms = $true; acceptDataProcessing = $true }) 201 "another client registered"
    $strangerToken = (Expect (Invoke-Api POST "/api/identity/auth/login" @{ email = "other$run@e2e.md"; password = $clientPassword }) 200 "another client login").accessToken
    Assert-That ((Invoke-Api GET "/api/contracts/$($contract.id)" $null $strangerToken).Status -eq 404) "another client gets 404"

    # ---------------- Return -> Closed ----------------
    Write-Step "Return (FinishRental) -> booking Completed, contract Closed"
    $finished = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($booking.id)/finish-rental" @{ mileage = 12500; fuelLevelPercent = 100; isClean = $true; trafficFines = 0; notes = $null } $op) 200 "rental finished"
    Assert-That ($finished.status -eq "Completed") "booking Completed"
    $closed = Wait-Until { $c = (Invoke-Api GET "/api/contracts/$($contract.id)" $null $client).Body; if ($c.status -eq "Closed") { $c } } "contract Closed (RentalCompleted event)"
    Assert-That ($null -ne $closed.closedAt) "closedAt $($closed.closedAt)"
    $late = Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Email" } $client
    Assert-That ($late.Status -eq 409) "no more signing on a closed contract (409 $($late.Body.title))"

    Write-Host ""
    Write-Host ("Booking {0}, contract {1} ({2})" -f $booking.id, $contract.number, $contract.id)
    if (Test-Path $log) {
        $errors = @(Select-String -Path $log -Pattern "\] (ERR|FTL) " -ErrorAction SilentlyContinue)
        Assert-That ($errors.Count -eq 0) "no errors in the API log ($($errors.Count))"
    }
} catch {
    Write-Host "    ERROR $($_.Exception.Message)"
    if ($script:Failures -eq 0) { $script:Failures++ }
} finally {
    # The outbox must have delivered everything before the data is removed; give it one polling interval.
    if (-not $KeepData) { Start-Sleep -Seconds 3 }
    Stop-RentCarApi $api
    if (-not $KeepData) { Clear-E2EData | Out-Null }
}

exit (Complete-E2E "Contracts E2E")
