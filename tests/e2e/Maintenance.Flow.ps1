# E2E: maintenance on the real API + PostgreSQL.
#   A) plan "X km OR Y months" -> due dates -> alert job (service due, CASCO expiring, expired RCA blocks a car, renewal frees it)
#   B) repair work order (Template Method) -> the car enters service through the Mediator: one booking moved to the spare
#      car, one without alternative (client notified) -> workshop, diagnosis, part, labour -> quality check failed then
#      passed (maintenance inspection) -> closed, car Available -> cost history
#   C) approved damage case -> DamageRepair work order created automatically; damage found after the booking was
#      closed -> separate LateDamage invoice
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Maintenance.Flow.ps1
#
# Same rules as the other flows (see README.md): cleans the E2E data first and at the end, starts the API itself.
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-maintenance.log" }

function Get-Vehicle($Company, [string]$Id) { (Invoke-Api GET "/api/fleet/vehicles/$Id" $null $Company.Operator).Body }

function Add-Document($Company, [string]$VehicleId, [string]$Type, [int]$FromDays, [int]$ToDays) {
    $today = Get-Date
    Expect (Invoke-Api POST "/api/fleet/vehicles/$VehicleId/documents" @{ type = $Type; number = "$Type-$([guid]::NewGuid().ToString('N').Substring(0, 6))"; validFrom = $today.AddDays($FromDays).ToString("yyyy-MM-dd"); expiresOn = $today.AddDays($ToDays).ToString("yyyy-MM-dd") } $Company.Operator) 201 "$Type valid until today+$ToDays" | Out-Null
}

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild
if (-not $api -and -not $ApiLog) { throw "An API is already running at $BaseUrl; stop it, or pass -ApiLog <its console log> (the OTP codes are read from there)." }

try {
    Write-Step "Setup: company, staff, client, 3 vehicles (car 3 with an expired RCA), external workshop"
    $co = New-E2ECompany
    $car1 = New-E2EVehicle $co 1
    $car2 = New-E2EVehicle $co 2
    $car3 = New-E2EVehicle $co 3 -NoDocuments
    Add-Document $co $car3.id "Itp" -365 300
    Add-Document $co $car3.id "Rca" -366 -1
    Add-Document $co $car2.id "Casco" -360 5
    $workshop = Expect (Invoke-Api POST "/api/maintenance/partners/$($co.Partner.id)/workshops" @{ name = "Caroserie Nord SRL"; contactPerson = "Vasile"; phone = "+373 22 111 222"; email = "service@nord.md"; address = "str. Uzinelor 5"; hourlyRate = 500; specialties = "Caroserie"; isActive = $true } $co.Operator) 201 "external workshop"

    # =================== A) plans, due dates, alerts ===================
    Write-Step "A. Maintenance plan for the fleet; due dates"
    $plan = Expect (Invoke-Api POST "/api/maintenance/partners/$($co.Partner.id)/plans" @{
        name = "Plan flota"; vehicleId = $null; make = $null; model = $null; vehicleClass = $null; startsOn = $null; isActive = $true
        tasks = @(
            @{ code = "OIL"; name = "Schimb ulei si filtre"; kind = "ScheduledService"; intervalKm = 15000; intervalMonths = 12; estimatedHours = 1.5; parts = @(@{ name = "Ulei 5W30"; partNumber = "5L"; quantity = 5; unitPrice = 120 }) },
            @{ code = "TYRES"; name = "Anvelope sezoniere"; kind = "TireChange"; intervalKm = $null; intervalMonths = 6; estimatedHours = 1; parts = @() }
        ) } $co.Operator) 201 "plan: OIL 15000 km / 12 months, TYRES 6 months"
    $lastOil = (Get-Date).AddMonths(-12).AddDays(10).ToString("yyyy-MM-dd")
    Expect (Invoke-Api POST "/api/maintenance/vehicles/$($car1.id)/service-records" @{ taskCode = "OIL"; doneOn = $lastOil; mileage = 1000; note = "Service anterior" } $co.Mechanic) 201 "car 1: last oil change 11 months 20 days ago at 1000 km" | Out-Null
    $due = Expect (Invoke-Api GET "/api/maintenance/vehicles/$($car1.id)/due" $null $co.Mechanic) 200 "car 1 due dates"
    $oil = $due.dues | Where-Object { $_.taskCode -eq "OIL" }
    Assert-That ($oil.status -eq "DueSoon" -and $oil.triggeredBy -eq "Time" -and $oil.dueAtKm -eq 16000 -and $oil.kmLeft -eq 4000) "OIL due soon by TIME (km: 4000 left, days: $($oil.daysLeft))"

    Write-Step "A. Alert job: service due, CASCO in 5 days, expired RCA blocks car 3"
    $run = Expect (Invoke-Api POST "/api/maintenance/alerts/run" $null $co.Admin) 200 "alerts run"
    Assert-That ($run.serviceAlerts -ge 1 -and $run.documentAlerts -ge 2 -and $run.vehiclesBlocked -eq 1) "$($run.serviceAlerts) service, $($run.documentAlerts) document alerts, $($run.vehiclesBlocked) vehicle blocked"
    Wait-Until { (Get-Vehicle $co $car3.id).status -eq "InService" } "Fleet: car 3 InService (expired RCA)" | Out-Null
    Wait-Notification $co $co.MechanicEmail "ServiceDue" "Notifications: service due e-mailed to the mechanic" | Out-Null
    Wait-Notification $co $co.OfficeEmail "DocumentExpiring" "Notifications: document alert e-mailed to the company address" | Out-Null
    $again = Expect (Invoke-Api POST "/api/maintenance/alerts/run" $null $co.Admin) 200 "alerts run again"
    Assert-That ($again.serviceAlerts -eq 0 -and $again.documentAlerts -eq 0 -and $again.vehiclesBlocked -eq 0) "nothing sent twice"
    Add-Document $co $car3.id "Rca" 0 365
    # VehicleDocumentAdded (Fleet outbox) -> Maintenance releases the car at once, without the alert job
    Wait-Until { (Get-Vehicle $co $car3.id).status -eq "Available" } "Fleet: car 3 Available again right after the RCA renewal (event)" | Out-Null
    $renewed = Expect (Invoke-Api POST "/api/maintenance/alerts/run" $null $co.Admin) 200 "alerts run after the RCA renewal"
    Assert-That ($renewed.vehiclesReleased -eq 0) "nothing left for the job to release"

    # =================== B) repair work order, mediator ===================
    Write-Step "B. Bookings: A and B on car 1, C on car 2 (overlapping B)"
    $bookingA = New-E2EConfirmedBooking $co $car1.id -PickupInDays 0 -Days 3
    $bookingB = New-E2EConfirmedBooking $co $car1.id -PickupInDays 4 -Days 2
    $bookingC = New-E2EConfirmedBooking $co $car2.id -PickupInDays 4 -Days 2
    # car 3 also free: take it during A and B so that only car 2 can receive A
    New-E2EConfirmedBooking $co $car3.id -PickupInDays 0 -Days 7 | Out-Null

    Write-Step "B. Repair work order on car 1 -> Mediator: Fleet InService, A moved, B without alternative"
    $plannedEnd = Format-Utc ((Get-Date).ToUniversalTime().AddDays(7))
    $wo = Expect (Invoke-Api POST "/api/maintenance/work-orders" @{ kind = "Repair"; vehicleId = $car1.id; title = "Zgomot frane"; description = "Clientul semnaleaza zgomot la franare"; plannedStart = $null; plannedEnd = $plannedEnd; estimatedHours = 3; planTaskCode = $null } $co.Mechanic) 201 "work order created"
    Assert-That ($wo.status -eq "InProgress" -and $wo.currentStep -eq "ScheduleWorkshop") "$($wo.number): Open done, waiting at ScheduleWorkshop ($($wo.waitingFor))"
    $affected = @($wo.affectedBookings)
    $a = $affected | Where-Object { $_.bookingId -eq $bookingA.id }
    $b = $affected | Where-Object { $_.bookingId -eq $bookingB.id }
    Assert-That ($affected.Count -eq 2 -and $a.moved -and $a.newVehicle -like "*E2E*2*") "booking A moved to car 2 ($($a.newVehicle))"
    Assert-That (-not $b.moved) "booking B not moved: $($b.reason)"
    Assert-That ((Invoke-Api GET "/api/booking/my-bookings/$($bookingA.id)" $null $co.Client).Body.vehicleId -eq $car2.id) "Booking: A is on car 2 (ReassignVehicle command)"
    Wait-Until { (Get-Vehicle $co $car1.id).status -eq "InService" } "Fleet: car 1 InService" | Out-Null
    Wait-Notification $co $co.ClientEmail "BookingNotReassigned" "Notifications: client of booking B e-mailed (no alternative)" | Out-Null

    Write-Step "B. External workshop, diagnosis, part, labour"
    Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/assignment" @{ workshopId = $workshop.id; mechanicId = $null; hourlyRate = $null } $co.Mechanic) 200 "external workshop assigned" | Out-Null
    Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/diagnosis" @{ diagnosis = "Placute fata uzate" } $co.Mechanic) 200 "diagnosis" | Out-Null
    Expect (Invoke-Api POST "/api/maintenance/work-orders/$($wo.id)/parts" @{ name = "Placute frana fata"; partNumber = "BP-1"; quantity = 1; unitPrice = 800 } $co.Mechanic) 200 "part added" | Out-Null
    $reported = Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/work-report" @{ laborHours = 2; notes = "Placute inlocuite" } $co.Mechanic) 200 "labour reported"
    Assert-That ($reported.currentStep -eq "QualityCheck" -and $reported.qualityInspectionId) "waiting for the quality-check inspection ($($reported.qualityInspectionId))"

    Write-Step "B. Quality check (maintenance inspection) fails, then passes"
    $qc1 = $reported.qualityInspectionId
    Expect (Invoke-Api PUT "/api/inspections/$qc1/readings" @{ mileage = 12050; fuelLevelPercent = 80; isClean = $true; notes = $null } $co.Mechanic) 200 "QC readings" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$qc1/checklist" @{ items = @(@{ code = "TECH_BRAKES"; result = "NotOk"; note = "Disc zgariat" }) } $co.Mechanic) 200 "brakes not OK" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/$qc1/complete" $null $co.Mechanic) 200 "QC inspection completed" | Out-Null
    $failed = Invoke-Api POST "/api/maintenance/work-orders/$($wo.id)/advance" $null $co.Mechanic
    Assert-That ($failed.Status -eq 409 -and $failed.Body.title -eq "Maintenance.QualityCheckFailed") "409 QualityCheckFailed, work reopened"
    $redo = Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/work-report" @{ laborHours = 3; notes = "Placute si discuri inlocuite" } $co.Mechanic) 200 "labour reported again"
    $qc2 = $redo.qualityInspectionId
    Assert-That ($qc2 -and $qc2 -ne $qc1) "a new QC inspection ($qc2)"
    Expect (Invoke-Api PUT "/api/inspections/$qc2/readings" @{ mileage = 12060; fuelLevelPercent = 80; isClean = $true; notes = $null } $co.Mechanic) 200 "QC readings" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$qc2/checklist" @{ items = @(@{ code = "TECH_BRAKES"; result = "Ok"; note = $null }) } $co.Mechanic) 200 "brakes OK" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/$qc2/complete" $null $co.Mechanic) 200 "QC inspection completed" | Out-Null
    $closed = Expect (Invoke-Api POST "/api/maintenance/work-orders/$($wo.id)/advance" $null $co.Mechanic) 200 "advance"
    $order = @($closed.steps | ForEach-Object { $_.step }) -join ","
    Assert-That ($closed.status -eq "Closed" -and $order -eq "Open,ScheduleWorkshop,Diagnose,ReserveParts,PerformWork,QualityCheck,Close") "Closed; steps in template order"
    Assert-That ($closed.totalCost -eq 2300 -and $closed.laborCost -eq 1500 -and $closed.isExternal) "cost 800 parts + 3 h x 500 = 2300"
    Wait-Until { (Get-Vehicle $co $car1.id).status -eq "Available" } "Fleet: car 1 Available (Mediator)" | Out-Null
    $costs = Expect (Invoke-Api GET "/api/maintenance/vehicles/$($car1.id)/costs" $null $co.Operator) 200 "car 1 cost history"
    Assert-That ($costs.maintenanceCost -eq 2300 -and @($costs.workOrders).Count -eq 1 -and $costs.considerSelling) "cost 2300, revenue $($costs.revenue): consider selling"
    $denied = Invoke-Api GET "/api/maintenance/work-orders/$($wo.id)" $null $co.Client
    Assert-That ($denied.Status -eq 403) "clients have no access (403)"

    # =================== C) damage repair, late damage ===================
    Write-Step "C. Booking A on car 2: handover, return with a new damage"
    Wait-Until { (Invoke-Api GET "/api/contracts/bookings/$($bookingA.id)" $null $co.Client).Body.version -eq 2 } "contract of A has the vehicle-change addendum" | Out-Null
    Complete-E2EContractSigning $co $bookingA.id $log | Out-Null
    Expect (Invoke-Api POST "/api/booking/operator/bookings/$($bookingA.id)/start-rental" @{ mileage = 12000; fuelLevelPercent = 100; notes = $null; depositMethod = "Card"; cardToken = "4242424242424242" } $co.Operator) 200 "rental A started on car 2" | Out-Null
    $ret = Expect (Invoke-Api POST "/api/inspections" @{ kind = "Return"; bookingId = $bookingA.id; vehicleId = $null } $co.Mechanic) 201 "return inspection"
    Expect (Invoke-Api POST "/api/inspections/$($ret.id)/damages" @{ zone = "Rear"; component = "RearBumper"; type = "Dent"; severity = 2; description = "Lovitura bara"; photos = [string[]]@() } $co.Mechanic) 200 "new damage" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$($ret.id)/readings" @{ mileage = 12300; fuelLevelPercent = 100; isClean = $true; notes = $null } $co.Mechanic) 200 "readings" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/$($ret.id)/complete" $null $co.Mechanic) 200 "return completed" | Out-Null
    $case = @(Expect (Invoke-Api GET "/api/inspections/damage-cases?bookingId=$($bookingA.id)" $null $co.Operator) 200 "damage case")[0]
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case.id)/estimate" @{ amount = 600; note = $null } $co.Mechanic) 200 "estimated" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case.id)/approve" @{ amount = $null } $co.Operator) 200 "approved" | Out-Null

    Write-Step "C. Approved damage case -> DamageRepair work order (Inspections -> Maintenance, outbox)"
    $repair = Wait-Until { @((Invoke-Api GET "/api/maintenance/work-orders?vehicleId=$($car2.id)&kind=DamageRepair" $null $co.Mechanic).Body) | Where-Object { $_.damageCaseId -eq $case.id } } "DamageRepair work order for the case"
    Expect (Invoke-Api POST "/api/booking/operator/bookings/$($bookingA.id)/finish-rental" @{ mileage = 1; fuelLevelPercent = 1; isClean = $true; trafficFines = 0; notes = $null } $co.Operator) 200 "rental A finished (damage charged from the deposit)" | Out-Null
    # The order may have waited at Open while the car was still rented; the car being back resumes it.
    Wait-Until { (Invoke-Api GET "/api/maintenance/work-orders/$($repair.id)" $null $co.Mechanic).Body.currentStep -eq "ScheduleWorkshop" } "DamageRepair order past Open once the car is back" | Out-Null
    $repair = Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($repair.id)/assignment" @{ workshopId = $workshop.id; mechanicId = $null; hourlyRate = $null } $co.Mechanic) 200 "repair sent to the body shop"
    Assert-That ($repair.diagnosis -like "Din cazul de daun*" -and $repair.currentStep -eq "PerformWork") "diagnosis prefilled from the case, waiting for the work: $($repair.diagnosis)"
    Wait-Until { (Get-Vehicle $co $car2.id).status -eq "InService" } "Fleet: car 2 InService for the repair" | Out-Null

    Write-Step "C. Damage found after closing -> separate invoice (InvoiceDirector, LateDamage)"
    $late = Expect (Invoke-Api POST "/api/inspections/$($ret.id)/late-damages" @{ zone = "Interior"; component = "DriverSeat"; type = "Crack"; severity = 2; description = "Scaun rupt, gasit la curatenie"; photos = [string[]]@() } $co.Mechanic) 201 "late damage reported"
    Assert-That ($late.isLate -and $late.status -eq "Open") "own damage case (late)"
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($late.id)/estimate" @{ amount = 450; note = $null } $co.Mechanic) 200 "estimated" | Out-Null
    $lateApproved = Expect (Invoke-Api POST "/api/inspections/damage-cases/$($late.id)/approve" @{ amount = $null } $co.Operator) 200 "approved by the operator"
    Assert-That ($lateApproved.status -eq "Charged") "case Charged (invoiced)"
    $invoice = Wait-Until { @((Invoke-Api GET "/api/payments/operator/invoices?type=LateDamage" $null $co.Operator).Body) | Where-Object { $_.bookingId -eq $bookingA.id } } "LateDamage invoice issued"
    Assert-That ($invoice.totalGross -eq 450 -and $invoice.number -like "*-$((Get-Date).Year)-*") "invoice $($invoice.number): $($invoice.totalGross) $($invoice.currency)"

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

exit (Complete-E2E "Maintenance E2E")
