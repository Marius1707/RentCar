# E2E: notifications on the real API + PostgreSQL (Observer over the outbox events, channels behind the Adapter).
#   language + preferences -> booking held / paid / confirmed (client in English, operator asked to confirm, the
#   confirmation by SMS only, as the client chose) -> contract to sign -> OTP by SMS (simulated provider) -> signed
#   contract e-mailed with its PDF (.eml in App_Data/mail) -> in-app read / unread -> pickup reminder job (once) ->
#   admin log, resend -> a failing SMS number: Failed, retried with backoff -> SignalR hub negotiate with the token
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Notifications.Flow.ps1
#
# Same rules as the other flows (see README.md): cleans the E2E data first and at the end, starts the API itself.
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-notifications.log" }

function Get-MyNotifications($Token, [switch]$UnreadOnly) {
    $query = if ($UnreadOnly) { "?unreadOnly=true&pageSize=100" } else { "?pageSize=100" }
    return (Expect (Invoke-Api GET "/api/notifications/me$query" $null $Token) 200 "my notifications")
}

function Get-SmsFiles([string]$Text) {
    if (-not (Test-Path $script:SmsDir)) { return @() }
    return @(Get-ChildItem $script:SmsDir -File | Where-Object { (Get-Content -Raw -Encoding UTF8 $_.FullName) -like "*$Text*" })
}

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild

try {
    Write-Step "Setup: company, staff, client, 2 vehicles"
    $co = New-E2ECompany
    $car1 = New-E2EVehicle $co 1
    $car2 = New-E2EVehicle $co 2

    Write-Step "Language and preferences of the client"
    $me = Expect (Invoke-Api PUT "/api/identity/me/language" @{ language = "en" } $co.Client) 200 "language set to English"
    Assert-That ($me.preferredLanguage -eq "en") "Identity: preferredLanguage = en"
    Expect (Invoke-Api PUT "/api/identity/me/language" @{ language = "de" } $co.Client) 400 "unsupported language refused" | Out-Null
    $prefs = Expect (Invoke-Api GET "/api/notifications/preferences" $null $co.Client) 200 "client preferences"
    $otpPref = $prefs | Where-Object { $_.topic -eq "Otp" }
    Assert-That ($otpPref.locked -and -not ($prefs | Where-Object { $_.topic -eq "ServiceDue" })) "OTP locked; staff topics not offered to a client"
    Expect (Invoke-Api PUT "/api/notifications/preferences/Otp" @{ channels = @() } $co.Client) 400 "OTP cannot be switched off" | Out-Null
    $pref = Expect (Invoke-Api PUT "/api/notifications/preferences/BookingConfirmed" @{ channels = @("InApp", "Sms") } $co.Client) 200 "BookingConfirmed: in-app + SMS, no e-mail"
    Assert-That ($pref.isCustomized -and $pref.channels -contains "Sms" -and $pref.channels -notcontains "Email") "preference stored"

    Write-Step "Booking held -> paid -> confirmed: Observer (client + operators), channels, language"
    $booking = New-E2EConfirmedBooking $co $car1.id
    $paid = Wait-Notification $co $co.ClientEmail "BookingPaid" "client e-mailed: payment received"
    Assert-That ($paid[0].language -eq "en" -and $paid[0].subject -like "Payment received for booking*") "in English: '$($paid[0].subject)'"
    $toConfirm = Wait-Notification $co $co.OperatorEmail "BookingToConfirm" "operator e-mailed: booking to confirm"
    Assert-That ($toConfirm[0].subject -like "Rezervare de confirmat*") "operator in Romanian: '$($toConfirm[0].subject)'"
    $sms = Wait-Notification $co $co.ClientPhone "BookingConfirmed" "client told by SMS: booking confirmed" -Channel "Sms"
    Assert-That ($sms[0].providerReference -like "orange:*") "SMS through the configured provider ($($sms[0].providerReference))"
    Assert-That ((Get-SmsFiles "confirmed your booking").Count -ge 1) "SMS file in App_Data\sms (simulated provider)"
    Assert-That (@(Get-NotificationLog $co $co.ClientEmail "BookingConfirmed").Count -eq 0) "no confirmation e-mail (preference)"
    $mine = Wait-Until { $n = Get-MyNotifications $co.Client; if (@($n.items | Where-Object { $_.topic -eq "BookingConfirmed" }).Count -gt 0) { $n } } "in-app: confirmation"
    $topics = @($mine.items | ForEach-Object { $_.topic })
    Assert-That ($topics -contains "BookingHeld" -and $topics -contains "BookingPaid" -and $topics -contains "BookingConfirmed") "in-app: held, paid, confirmed ($($mine.totalCount) in all)"
    $opMine = Get-MyNotifications $co.Operator
    Assert-That (@($opMine.items | Where-Object { $_.topic -eq "BookingToConfirm" }).Count -eq 1) "operator in-app: booking to confirm"

    Write-Step "Contract to sign -> OTP by SMS -> signed contract e-mailed with the PDF"
    Wait-Notification $co $co.ClientEmail "ContractToSign" "client e-mailed: contract to sign" | Out-Null
    $contract = Wait-Until { $c = Invoke-Api GET "/api/contracts/bookings/$($booking.id)" $null $co.Client; if ($c.Status -eq 200) { $c.Body } } "contract generated"
    $otp = Expect (Invoke-Api POST "/api/contracts/$($contract.id)/otp" @{ channel = "Sms" } $co.Client) 200 "code requested by SMS"
    $code = Wait-Until { Get-OtpCode $contract.number } "code read from the SMS outbox"
    Expect (Invoke-Api POST "/api/contracts/$($contract.id)/sign" @{ challengeId = $otp.challengeId; code = $code } $co.Client) 200 "contract signed with the SMS code" | Out-Null
    $otpLog = @(Get-NotificationLog $co $co.ClientPhone "Otp")
    Assert-That ($otpLog.Count -eq 1 -and $otpLog[0].status -eq "Sent" -and $otpLog[0].body -notmatch "\d{6}") "OTP logged as Sent, the code itself not kept"
    Expect (Invoke-Api POST "/api/contracts/$($contract.id)/handwritten-signature" @{ imageBase64 = "data:image/png;base64,$script:Png1x1" } $co.Operator) 200 "drawn signature" | Out-Null
    $signedMail = Wait-Notification $co $co.ClientEmail "ContractSigned" "signed contract e-mailed"
    Assert-That (@($signedMail[0].attachments | Where-Object { $_ -like "*.pdf" }).Count -eq 1) "with the PDF attached ($($signedMail[0].attachments -join ', '))"
    $eml = Join-Path $script:MailDir ($signedMail[0].providerReference.Substring(7))
    Assert-That ((Test-Path $eml) -and ((Get-Content -Raw $eml) -match "Content-Disposition: attachment")) ".eml written to App_Data\mail with the attachment"

    Write-Step "In-app: unread, read, unread again, read all"
    $unread = (Get-MyNotifications $co.Client -UnreadOnly).totalCount
    $first = (Get-MyNotifications $co.Client -UnreadOnly).items[0]
    $read = Expect (Invoke-Api POST "/api/notifications/me/$($first.id)/read" $null $co.Client) 200 "marked read"
    Assert-That ($read.isRead -and (Expect (Invoke-Api GET "/api/notifications/me/unread-count" $null $co.Client) 200 "count").unread -eq ($unread - 1)) "unread $unread -> $($unread - 1)"
    Expect (Invoke-Api POST "/api/notifications/me/$($first.id)/unread" $null $co.Client) 200 "marked unread" | Out-Null
    Expect (Invoke-Api POST "/api/notifications/me/$($first.id)/read" $null $co.Operator) 404 "another user's notification: 404" | Out-Null
    $all = Expect (Invoke-Api POST "/api/notifications/me/read-all" $null $co.Client) 200 "read all"
    Assert-That ($all.unread -eq 0) "nothing unread"

    Write-Step "Pickup reminder job (pickup in 10 minutes -> the 2 h reminder), once"
    $run = Expect (Invoke-Api POST "/api/notifications/admin/jobs/run" $null $co.Admin) 200 "jobs run"
    Assert-That ($run.pickupReminders -ge 1) "$($run.pickupReminders) pickup reminder(s)"
    $reminder = Wait-Notification $co $co.ClientPhone "PickupReminder2h" "client reminded by SMS" -Channel "Sms"
    Expect (Invoke-Api POST "/api/notifications/admin/jobs/run" $null $co.Admin) 200 "jobs run again" | Out-Null
    Assert-That (@(Get-NotificationLog $co $co.ClientPhone "PickupReminder2h").Count -eq 1) "the reminder is not sent twice"

    Write-Step "Admin log: idempotency keys, resend; clients cannot read it"
    $clientLogs = @((Expect (Invoke-Api GET "/api/notifications/admin/log?recipientUserId=$($co.ClientId)&pageSize=200" $null $co.Admin) 200 "client deliveries").items)
    $keys = @($clientLogs | ForEach-Object { $_.idempotencyKey })
    Assert-That ($keys.Count -gt 5 -and @($keys | Select-Object -Unique).Count -eq $keys.Count) "$($keys.Count) deliveries, every idempotency key unique"
    $resent = Expect (Invoke-Api POST "/api/notifications/admin/log/$($paid[0].id)/resend" $null $co.Admin) 200 "BookingPaid e-mail resent"
    Assert-That ($resent.status -eq "Sent" -and $resent.attempts -eq 2) "Sent again (attempt $($resent.attempts))"
    Expect (Invoke-Api POST "/api/notifications/admin/log/$($otpLog[0].id)/resend" $null $co.Admin) 409 "an OTP cannot be resent (code not kept)" | Out-Null
    Expect (Invoke-Api GET "/api/notifications/admin/log" $null $co.Client) 403 "client: 403 on the admin log" | Out-Null

    Write-Step "A failing SMS number: Failed, retried with exponential backoff"
    $profile = @{ firstName = "Ion"; lastName = "Popescu"; phone = "+373 69 120000"; idnp = "2000000$($co.Run)"; dateOfBirth = "1990-05-01"; licenseNumber = "MD$($co.Run)"; licenseCategory = "B"; licenseIssuedOn = "2010-06-01" }
    Expect (Invoke-Api PUT "/api/identity/me/profile" $profile $co.Client) 200 "client phone changed to a number the provider cannot reach now" | Out-Null
    New-E2EConfirmedBooking $co $car2.id -PickupInDays 5 | Out-Null
    $failed = Wait-Until { $l = @(Get-NotificationLog $co "+373 69 120000" "BookingConfirmed" "Sms"); if ($l.Count -eq 1 -and $l[0].status -eq "Failed") { $l[0] } } "SMS Failed after the first attempt"
    $delay = ([DateTime]$failed.nextAttemptAt - [DateTime]$failed.queuedAt).TotalSeconds
    Assert-That ($failed.attempts -eq 1 -and $failed.lastError -like "Orange*" -and $delay -ge 25 -and $delay -le 40) "attempt 1: '$($failed.lastError)', next in $([int]$delay) s"
    $retried = Wait-Until { $l = @(Get-NotificationLog $co "+373 69 120000" "BookingConfirmed" "Sms"); if ($l.Count -eq 1 -and $l[0].attempts -ge 2) { $l[0] } } "retried by the background job" 90
    $delay2 = ([DateTime]$retried.nextAttemptAt - [DateTime]$failed.nextAttemptAt).TotalSeconds
    Assert-That ($retried.status -eq "Failed" -and $delay2 -ge 55) "attempt 2 failed too; the next one waits longer ($([int]$delay2) s later)"

    Write-Step "SignalR hub: negotiate with the access token in the query string"
    $negotiate = Invoke-Api POST "/hubs/notifications/negotiate?negotiateVersion=1&access_token=$($co.Client)"
    Assert-That ($negotiate.Status -eq 200 -and $negotiate.Body.connectionToken) "negotiate 200 (connection token issued)"
    Assert-That ((Invoke-Api POST "/hubs/notifications/negotiate?negotiateVersion=1").Status -eq 401) "without a token: 401"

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

exit (Complete-E2E "Notifications E2E")
