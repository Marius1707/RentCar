# E2E: inspections on the real API + PostgreSQL.
#   A) detailed pickup inspection (checklist, pre-existing damage with photo) -> handover -> return inspection compared
#      with the pickup (2 new damages, one severe) -> damage cases -> FinishRental blocked -> mechanic estimates,
#      operator approves -> FinishRental charges the approved amounts -> cases Charged, repair work orders (Maintenance) ->
#      client confirms the report with OTP -> PDF, tree, photo.
#   B) booking with FullInsurance, quick pickup inspection from the facade -> new minor damage -> approved,
#      client pays nothing, case Waived, the car still goes to repair (Maintenance).
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Inspections.Flow.ps1
#
# Same rules as the other flows (see README.md): cleans the E2E data first and at the end, starts the API itself.
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-inspections.log" }

function Get-InspectionTitle([string]$Id) { "INSP-" + $Id.Replace("-", "").Substring(24).ToUpperInvariant() }

function Get-Vehicle($Company, [string]$Id) { (Invoke-Api GET "/api/fleet/vehicles/$Id" $null $Company.Operator).Body }

function Add-Damage($Company, [string]$InspectionId, [string]$Zone, [string]$Component, [string]$Type, [int]$Severity, [string]$Description, [switch]$WithPhoto) {
    # Not "$photos = if (...) { @(...) }": PowerShell unrolls a one-element array returned that way into a plain string.
    [string[]]$photos = @()
    if ($WithPhoto) { $photos = @($script:JpegPhoto) }
    Expect (Invoke-Api POST "/api/inspections/$InspectionId/damages" @{ zone = $Zone; component = $Component; type = $Type; severity = $Severity; description = $Description; photos = $photos } $Company.Mechanic) 200 "damage $Zone/$Component $Type $Severity/5" | Out-Null
}

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild
if (-not $api -and -not $ApiLog) { throw "An API is already running at $BaseUrl; stop it, or pass -ApiLog <its console log> (the OTP codes are read from there)." }

try {
    Write-Step "Setup: company, operator, mechanic, client, 2 vehicles, FullInsurance extra"
    $co = New-E2ECompany
    $car1 = New-E2EVehicle $co 1
    $car2 = New-E2EVehicle $co 2
    Expect (Invoke-Api POST "/api/pricing/partners/$($co.Partner.id)/extras" @{ type = "FullInsurance"; name = "Asigurare extinsa"; priceType = "PerDay"; price = 100; isActive = $true } $co.Operator) 201 "FullInsurance extra in the catalog" | Out-Null

    # =================== A) detailed inspections, damage cases ===================
    Write-Step "A. Booking confirmed and contract signed"
    $b1 = New-E2EConfirmedBooking $co $car1.id
    Complete-E2EContractSigning $co $b1.id $log | Out-Null

    Write-Step "A. Mechanic: pickup inspection (Factory Method: PickupInspectionCreator) with a pre-existing damage"
    $pickup = Expect (Invoke-Api POST "/api/inspections" @{ kind = "Pickup"; bookingId = $b1.id; vehicleId = $null } $co.Mechanic) 201 "pickup inspection created"
    $codes = @($pickup.checklist | ForEach-Object { $_.code })
    Assert-That ($pickup.status -eq "Draft" -and $codes -contains "EQ_TRIANGLE" -and $codes -contains "DOC_RCA" -and $codes -notcontains "RET_FUEL") "Draft with the pickup checklist ($($codes.Count) items)"
    Expect (Invoke-Api PUT "/api/inspections/$($pickup.id)/readings" @{ mileage = 12000; fuelLevelPercent = 100; isClean = $true; notes = "Predare E2E" } $co.Mechanic) 200 "readings" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$($pickup.id)/checklist" @{ items = @(@{ code = "EQ_TRIANGLE"; result = "Ok"; note = $null }, @{ code = "DOC_RCA"; result = "Ok"; note = $null }) } $co.Mechanic) 200 "checklist answered" | Out-Null
    Add-Damage $co $pickup.id "Left" "Mirror" "Scratch" 2 "Zgarietura veche oglinda" -WithPhoto
    $pickupDone = Expect (Invoke-Api POST "/api/inspections/$($pickup.id)/complete" $null $co.Mechanic) 200 "pickup completed"
    Assert-That ($pickupDone.status -eq "Completed" -and $pickupDone.contentHash.Length -eq 64 -and -not $pickupDone.damages[0].isNew) "Completed, damage pre-existing, hash $($pickupDone.contentHash.Substring(0, 12))..."

    Write-Step "A. Handover uses the completed pickup inspection"
    $started = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($b1.id)/start-rental" @{ mileage = 11111; fuelLevelPercent = 50; notes = $null; depositMethod = "Card"; cardToken = "4242424242424242" } $co.Operator) 200 "rental started"
    Assert-That ($started.status -eq "Active") "booking Active"
    $list = @(Expect (Invoke-Api GET "/api/inspections?bookingId=$($b1.id)" $null $co.Operator) 200 "inspections of the booking")
    Assert-That ($list.Count -eq 1 -and $list[0].id -eq $pickup.id) "no quick inspection created, the detailed one is used"

    Write-Step "A. Mechanic: return inspection compared with the pickup"
    $ret = Expect (Invoke-Api POST "/api/inspections" @{ kind = "Return"; bookingId = $b1.id; vehicleId = $null } $co.Mechanic) 201 "return inspection created"
    Assert-That ($ret.pickupInspectionId -eq $pickup.id -and (@($ret.checklist | ForEach-Object { $_.code }) -contains "RET_NO_NEW_DAMAGE")) "linked to the pickup, return checklist"
    Add-Damage $co $ret.id "Left" "Mirror" "Scratch" 2 "Aceeasi zgarietura"
    Add-Damage $co $ret.id "Front" "Hood" "Dent" 3 "Lovitura noua capota" -WithPhoto
    Add-Damage $co $ret.id "Front" "Windshield" "Crack" 4 "Parbriz fisurat" -WithPhoto
    Expect (Invoke-Api PUT "/api/inspections/$($ret.id)/readings" @{ mileage = 12450; fuelLevelPercent = 80; isClean = $false; notes = $null } $co.Mechanic) 200 "readings" | Out-Null
    $preview = Expect (Invoke-Api GET "/api/inspections/$($ret.id)/new-damages" $null $co.Operator) 200 "new damages (preview, Draft)"
    Assert-That (@($preview.damages).Count -eq 2 -and $preview.suggestedTotal -eq 4640) "2 new damages, suggested $($preview.suggestedTotal) $($preview.currency) (Visitor: 1040 + 3600)"
    $retDone = Expect (Invoke-Api POST "/api/inspections/$($ret.id)/complete" $null $co.Mechanic) 200 "return completed"
    Assert-That ($retDone.hasSevereDamage -and $retDone.drivenKm -eq 450 -and $retDone.missingFuelPercent -eq 20) "severe damage, 450 km driven, 20% fuel missing"
    $cases = @(Expect (Invoke-Api GET "/api/inspections/damage-cases?bookingId=$($b1.id)" $null $co.Operator) 200 "damage cases")
    Assert-That ($cases.Count -eq 2 -and @($cases | Where-Object { $_.status -eq "Open" }).Count -eq 2) "2 damage cases opened automatically"
    Wait-Until { (Get-Vehicle $co $car1.id).status -eq "UnderInspection" } "Fleet: vehicle UnderInspection (VehicleInspected event)" | Out-Null
    Assert-That ((Get-Vehicle $co $car1.id).mileage -eq 12450) "Fleet: mileage 12450 from the inspection"

    Write-Step "A. FinishRental waits for the damage cases"
    $finish = @{ mileage = 1; fuelLevelPercent = 1; isClean = $true; trafficFines = 0; notes = $null }
    $blocked = Invoke-Api POST "/api/booking/operator/bookings/$($b1.id)/finish-rental" $finish $co.Operator
    Assert-That ($blocked.Status -eq 409 -and $blocked.Body.title -eq "Inspections.DamageCasesPending") "409 Inspections.DamageCasesPending"

    Write-Step "A. Mechanic estimates, operator approves"
    $hood = $cases | Where-Object { $_.description -like "*Hood*" }
    $glass = $cases | Where-Object { $_.description -like "*Windshield*" }
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($hood.id)/estimate" @{ amount = 1100; note = "Indreptare + vopsire" } $co.Mechanic) 200 "hood estimated" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($glass.id)/estimate" @{ amount = 3800; note = "Parbriz nou" } $co.Mechanic) 200 "windshield estimated" | Out-Null
    $mechApprove = Invoke-Api POST "/api/inspections/damage-cases/$($hood.id)/approve" @{ amount = $null } $co.Mechanic
    Assert-That ($mechApprove.Status -eq 403) "a mechanic cannot approve (403)"
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($hood.id)/approve" @{ amount = $null } $co.Operator) 200 "hood approved (estimate)" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($glass.id)/approve" @{ amount = 3500 } $co.Operator) 200 "windshield approved at 3500" | Out-Null

    Write-Step "A. FinishRental charges the approved damages (deposit), vehicle Damaged, cases Charged"
    $finished = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($b1.id)/finish-rental" $finish $co.Operator) 200 "rental finished"
    $damageCharges = @($finished.charges | Where-Object { $_.kind -eq "Damage" })
    Assert-That ($finished.status -eq "Completed" -and $damageCharges.Count -eq 2 -and ($damageCharges | Measure-Object amount -Sum).Sum -eq 4600) "booking Completed, damage charges 1100 + 3500"
    Assert-That (@($finished.charges | Where-Object { $_.kind -eq "Fuel" }).Count -eq 1 -and @($finished.charges | Where-Object { $_.kind -eq "Cleaning" }).Count -eq 1) "fuel and cleaning from the inspection readings"
    Wait-Until { @((Invoke-Api GET "/api/inspections/damage-cases?bookingId=$($b1.id)" $null $co.Operator).Body | Where-Object { $_.status -eq "Charged" }).Count -eq 2 } "damage cases Charged" | Out-Null
    # Severe damage: Fleet Damaged at closing, then the DamageRepair work order (Maintenance) takes the car to InService.
    Wait-Until { (Get-Vehicle $co $car1.id).status -in "Damaged", "InService" } "Fleet: vehicle out of service (severe damage)" | Out-Null
    Wait-Until { @((Invoke-Api GET "/api/maintenance/work-orders?vehicleId=$($car1.id)&kind=DamageRepair" $null $co.Mechanic).Body).Count -eq 2 } "Maintenance: a DamageRepair work order per approved case" | Out-Null

    Write-Step "A. Client confirms the return report with OTP (Contracts signing mechanism); PDF, tree, photo"
    $title = Get-InspectionTitle $ret.id
    $otp = Expect (Invoke-Api POST "/api/inspections/$($ret.id)/confirmation/otp" @{ channel = "Email" } $co.Client) 200 "confirmation code requested"
    $code = Wait-Until { Get-OtpCode $title } "code for $title in the e-mail (dev .eml)"
    $confirmed = Expect (Invoke-Api POST "/api/inspections/$($ret.id)/confirmation/sign" @{ challengeId = $otp.challengeId; code = $code } $co.Client) 200 "report confirmed"
    Assert-That ($confirmed.status -eq "ConfirmedByClient" -and $confirmed.confirmation.contentHash -eq $retDone.contentHash -and $confirmed.confirmation.ipAddress) "ConfirmedByClient on the report hash, with IP"
    $tree = Expect (Invoke-Api GET "/api/inspections/$($ret.id)/tree" $null $co.Client) 200 "tree (Composite)"
    $front = $tree.children | Where-Object { $_.key -eq "Front" }
    Assert-That ($tree.damageCount -eq 3 -and $tree.maxSeverity -eq 4 -and $front.damageCount -eq 2) "vehicle: 3 damages, max 4/5; Front zone: 2"
    $pdfPath = Join-Path $OutDir "$title.pdf"
    Save-ApiFile "/api/inspections/$($ret.id)/pdf" $co.Client $pdfPath
    Assert-That ([System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($pdfPath), 0, 4) -eq "%PDF") "PDF report ($((Get-Item $pdfPath).Length) bytes)"
    $hoodDamage = $retDone.damages | Where-Object { $_.component -eq "Hood" }
    $photoPath = Join-Path $OutDir "photo.jpg"
    Save-ApiFile "/api/inspections/$($ret.id)/damages/$($hoodDamage.id)/photos/0" $co.Operator $photoPath
    Assert-That ((Get-Item $photoPath).Length -eq 12) "damage photo downloaded from file storage"

    # =================== B) full insurance, quick pickup ===================
    Write-Step "B. Booking with FullInsurance; handover without a detailed pickup inspection"
    $b2 = New-E2EConfirmedBooking $co $car2.id @(@{ type = "FullInsurance"; quantity = 1 })
    Complete-E2EContractSigning $co $b2.id $log | Out-Null
    Expect (Invoke-Api POST "/api/booking/operator/bookings/$($b2.id)/start-rental" @{ mileage = 12000; fuelLevelPercent = 100; notes = $null; depositMethod = "Card"; cardToken = "4242424242424242" } $co.Operator) 200 "rental started" | Out-Null
    $quick = @(Expect (Invoke-Api GET "/api/inspections?bookingId=$($b2.id)" $null $co.Operator) 200 "inspections of the booking")
    Assert-That ($quick.Count -eq 1 -and $quick[0].kind -eq "Pickup" -and $quick[0].status -eq "Completed" -and $quick[0].mileage -eq 12000) "quick pickup inspection from the facade readings"

    Write-Step "B. Minor new damage at return: covered by the insurance"
    $ret2 = Expect (Invoke-Api POST "/api/inspections" @{ kind = "Return"; bookingId = $b2.id; vehicleId = $null } $co.Mechanic) 201 "return inspection created"
    Add-Damage $co $ret2.id "Right" "FrontDoor" "Scratch" 2 "Zgarietura usa"
    Expect (Invoke-Api PUT "/api/inspections/$($ret2.id)/readings" @{ mileage = 12300; fuelLevelPercent = 100; isClean = $true; notes = $null } $co.Mechanic) 200 "readings" | Out-Null
    $ret2Done = Expect (Invoke-Api POST "/api/inspections/$($ret2.id)/complete" $null $co.Mechanic) 200 "return completed"
    $case2 = @(Expect (Invoke-Api GET "/api/inspections/damage-cases?bookingId=$($b2.id)" $null $co.Operator) 200 "damage case")[0]
    Assert-That (-not $ret2Done.hasSevereDamage -and $case2.coveredByInsurance) "minor damage, case covered by insurance"
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case2.id)/estimate" @{ amount = 600; note = $null } $co.Mechanic) 200 "estimated 600" | Out-Null
    $approved2 = Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case2.id)/approve" @{ amount = $null } $co.Operator) 200 "approved"
    Assert-That ($approved2.approvedAmount -eq 600 -and $approved2.clientCharge -eq 0) "approved 600, client charge 0"
    $finished2 = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($b2.id)/finish-rental" $finish $co.Operator) 200 "rental finished"
    Assert-That (@($finished2.charges | Where-Object { $_.kind -eq "Damage" }).Count -eq 0) "no damage charge for the client"
    Wait-Until { (Invoke-Api GET "/api/inspections/damage-cases/$($case2.id)" $null $co.Operator).Body.status -eq "Waived" } "case Waived (insurance)" | Out-Null
    # Minor damage: the car is not Damaged; the approved case still opens a repair order (insurance pays, the car is repaired).
    Wait-Until { @((Invoke-Api GET "/api/maintenance/work-orders?vehicleId=$($car2.id)&kind=DamageRepair" $null $co.Mechanic).Body | Where-Object { $_.damageCaseId -eq $case2.id }).Count -eq 1 } "Maintenance: DamageRepair work order for the insured damage" | Out-Null
    Wait-Until { (Get-Vehicle $co $car2.id).status -eq "InService" } "Fleet: vehicle InService for the repair (not Damaged: minor damage)" | Out-Null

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

exit (Complete-E2E "Inspections E2E")
