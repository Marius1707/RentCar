# E2E: reporting on the real API + PostgreSQL. Data is produced through the existing flows, then the report figures are
# checked against what Booking / Inspections / Maintenance returned.
#   A) booking A (GPS extra): contract, handover, return with a new damage (approved, charged from the deposit),
#      plus a damage found after closing (late, invoiced separately)
#   B) booking B: paid, confirmed, cancelled by the client (penalty + refund)
#   C) booking C: confirmed in two days (occupancy of that window)
#   D) repair work order on car 2 (Template Method) closed with its cost
#   -> reports (revenue, extras, damages, maintenance costs, cancellations, occupancy) in JSON and PDF / XLSX / CSV,
#      dashboard (cache hit, invalidated by a new event), multi-tenant proxy (404 / 403), weekly report e-mail with PDF,
#      rebuild of the projections gives the same figures.
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Reporting.Flow.ps1
#
# Same rules as the other flows (see README.md): cleans the E2E data first and at the end, starts the API itself.
param(
    [string]$BaseUrl = "http://localhost:5144",
    [string]$ApiLog = $null,
    [switch]$NoBuild,
    [switch]$KeepData
)

. "$PSScriptRoot\E2E.Common.ps1"

$log = if ($ApiLog) { $ApiLog } else { Join-Path $OutDir "api-reporting.log" }
$tz = [TimeZoneInfo]::FindSystemTimeZoneById("E. Europe Standard Time") # Europe/Chisinau

function Get-Utc($Value) {
    if ($Value -is [DateTime]) { return $Value.ToUniversalTime() }
    return [DateTimeOffset]::Parse([string]$Value, [Globalization.CultureInfo]::InvariantCulture).UtcDateTime
}
function Get-LocalDate($Utc) { [TimeZoneInfo]::ConvertTimeFromUtc((Get-Utc $Utc), $tz).ToString("yyyy-MM-dd") }
function Same([double]$A, [double]$B) { [math]::Abs($A - $B) -lt 0.005 }
function Sum($Items) { $s = 0.0; foreach ($i in @($Items)) { if ($null -ne $i) { $s += [double]$i.amount } }; return $s }
function Get-Section($Report, [string]$Key) { @($Report.sections) | Where-Object { $_.key -eq $Key } }
function Get-Report($Company, [string]$Kind, [string]$Query, [string]$Token = $null) {
    $t = if ($Token) { $Token } else { $Company.Operator }
    Invoke-Api GET "/api/reporting/reports/$Kind`?partnerId=$($Company.Partner.id)&$Query" $null $t
}

Clear-E2EData | Out-Null
$api = Start-RentCarApi -Url $BaseUrl -LogPath $log -NoBuild:$NoBuild
if (-not $api -and -not $ApiLog) { throw "An API is already running at $BaseUrl; stop it, or pass -ApiLog <its console log> (the OTP codes are read from there)." }

try {
    Write-Step "Setup: company, staff, client, 3 vehicles, GPS extra, external workshop"
    $co = New-E2ECompany
    $car1 = New-E2EVehicle $co 1
    $car2 = New-E2EVehicle $co 2
    $car3 = New-E2EVehicle $co 3
    Expect (Invoke-Api POST "/api/pricing/partners/$($co.Partner.id)/extras" @{ type = "Gps"; name = "Navigatie GPS"; priceType = "PerDay"; price = 50; isActive = $true } $co.Operator) 201 "GPS extra in the catalog (50 / day)" | Out-Null
    $workshop = Expect (Invoke-Api POST "/api/maintenance/partners/$($co.Partner.id)/workshops" @{ name = "Service Sud SRL"; contactPerson = "Ion"; phone = "+373 22 333 444"; email = "service@sud.md"; address = "str. Sudului 1"; hourlyRate = 500; specialties = "Mecanica"; isActive = $true } $co.Operator) 201 "external workshop"
    Wait-Until { (Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body.vehiclesTotal -eq 3 } "Reporting: the 3 vehicles projected from Fleet's events" | Out-Null

    # =================== A) completed rental with extras, damage at return, late damage ===================
    Write-Step "A. Booking A on car 1 with GPS: contract, handover"
    $bookingA = New-E2EConfirmedBooking $co $car1.id @(@{ type = "Gps"; quantity = 1 }) -Days 2
    Complete-E2EContractSigning $co $bookingA.id $log | Out-Null
    Expect (Invoke-Api POST "/api/booking/operator/bookings/$($bookingA.id)/start-rental" @{ mileage = 12000; fuelLevelPercent = 100; notes = $null; depositMethod = "Card"; cardToken = "4242424242424242" } $co.Operator) 200 "rental A started" | Out-Null

    Write-Step "A. Return with a new damage: estimated, approved, rental finished (damage charged)"
    $ret = Expect (Invoke-Api POST "/api/inspections" @{ kind = "Return"; bookingId = $bookingA.id; vehicleId = $null } $co.Mechanic) 201 "return inspection"
    Expect (Invoke-Api POST "/api/inspections/$($ret.id)/damages" @{ zone = "Rear"; component = "RearBumper"; type = "Dent"; severity = 2; description = "Lovitura bara"; photos = [string[]]@() } $co.Mechanic) 200 "new damage" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$($ret.id)/readings" @{ mileage = 12100; fuelLevelPercent = 100; isClean = $true; notes = $null } $co.Mechanic) 200 "readings" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/$($ret.id)/complete" $null $co.Mechanic) 200 "return inspection completed" | Out-Null
    $case = @(Expect (Invoke-Api GET "/api/inspections/damage-cases?bookingId=$($bookingA.id)" $null $co.Operator) 200 "damage case")[0]
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case.id)/estimate" @{ amount = 600; note = $null } $co.Mechanic) 200 "estimated 600" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($case.id)/approve" @{ amount = $null } $co.Operator) 200 "approved" | Out-Null
    $a = Expect (Invoke-Api POST "/api/booking/operator/bookings/$($bookingA.id)/finish-rental" @{ mileage = 1; fuelLevelPercent = 1; isClean = $true; trafficFines = 0; notes = $null } $co.Operator) 200 "rental A finished"
    $extrasA = Sum (@($a.priceLines) | Where-Object { $_.kind -eq "Extra" })
    $damageA = Sum (@($a.charges) | Where-Object { $_.kind -eq "Damage" })
    $feesA = Sum (@($a.charges) | Where-Object { $_.kind -ne "Damage" })
    $netA = [double]$a.totalPrice + $damageA + $feesA
    Assert-That ($a.status -eq "Completed" -and $extrasA -gt 0 -and (Same $damageA 600)) "A Completed: price $($a.totalPrice) (extras $extrasA), damage $damageA, other fees $feesA, refunded $($a.refundedAmount)"

    Write-Step "A. Damage found after closing: late case, charged separately"
    $late = Expect (Invoke-Api POST "/api/inspections/$($ret.id)/late-damages" @{ zone = "Interior"; component = "DriverSeat"; type = "Crack"; severity = 2; description = "Scaun rupt"; photos = [string[]]@() } $co.Mechanic) 201 "late damage reported"
    Expect (Invoke-Api POST "/api/inspections/damage-cases/$($late.id)/estimate" @{ amount = 450; note = $null } $co.Mechanic) 200 "estimated 450" | Out-Null
    $lateApproved = Expect (Invoke-Api POST "/api/inspections/damage-cases/$($late.id)/approve" @{ amount = $null } $co.Operator) 200 "approved"
    Assert-That ($lateApproved.status -eq "Charged") "late case Charged"

    # =================== B) cancellation with penalty ===================
    Write-Step "B. Booking B on car 2 (tomorrow): confirmed, then cancelled by the client"
    $bookingB = New-E2EConfirmedBooking $co $car2.id -PickupInDays 1 -Days 1
    $b = Expect (Invoke-Api POST "/api/booking/my-bookings/$($bookingB.id)/cancel" @{ reason = "Planuri schimbate" } $co.Client) 200 "B cancelled"
    $penaltyB = Sum (@($b.charges) | Where-Object { $_.kind -eq "CancellationPenalty" })
    Assert-That ($b.status -eq "Cancelled") "B Cancelled: paid $($b.paidAmount), penalty $penaltyB, refunded $($b.refundedAmount)"

    # =================== C) future booking: occupancy ===================
    Write-Step "C. Booking C on car 3: confirmed, in two days, for two days"
    $bookingC = New-E2EConfirmedBooking $co $car3.id -PickupInDays 2 -Days 2

    # =================== D) maintenance cost ===================
    Write-Step "D. Repair work order on car 2: workshop, part 800, 2 h x 500, quality check, closed"
    $wo = Expect (Invoke-Api POST "/api/maintenance/work-orders" @{ kind = "Repair"; vehicleId = $car2.id; title = "Frane"; description = "Zgomot la franare"; plannedStart = $null; plannedEnd = (Format-Utc ((Get-Date).ToUniversalTime().AddDays(2))); estimatedHours = 2; planTaskCode = $null } $co.Mechanic) 201 "work order created"
    Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/assignment" @{ workshopId = $workshop.id; mechanicId = $null; hourlyRate = $null } $co.Mechanic) 200 "external workshop" | Out-Null
    Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/diagnosis" @{ diagnosis = "Placute uzate" } $co.Mechanic) 200 "diagnosis" | Out-Null
    Expect (Invoke-Api POST "/api/maintenance/work-orders/$($wo.id)/parts" @{ name = "Placute frana"; partNumber = "BP-2"; quantity = 1; unitPrice = 800 } $co.Mechanic) 200 "part" | Out-Null
    $reported = Expect (Invoke-Api PUT "/api/maintenance/work-orders/$($wo.id)/work-report" @{ laborHours = 2; notes = "Placute inlocuite" } $co.Mechanic) 200 "labour"
    $qc = $reported.qualityInspectionId
    Expect (Invoke-Api PUT "/api/inspections/$qc/readings" @{ mileage = 12010; fuelLevelPercent = 90; isClean = $true; notes = $null } $co.Mechanic) 200 "QC readings" | Out-Null
    Expect (Invoke-Api PUT "/api/inspections/$qc/checklist" @{ items = @(@{ code = "TECH_BRAKES"; result = "Ok"; note = $null }) } $co.Mechanic) 200 "brakes OK" | Out-Null
    Expect (Invoke-Api POST "/api/inspections/$qc/complete" $null $co.Mechanic) 200 "QC completed" | Out-Null
    $closed = Expect (Invoke-Api POST "/api/maintenance/work-orders/$($wo.id)/advance" $null $co.Mechanic) 200 "advance"
    Assert-That ($closed.status -eq "Closed" -and (Same $closed.totalCost 1800)) "work order Closed, cost $($closed.totalCost)"

    # =================== Expected figures ===================
    $expectedNet = $netA + $penaltyB + 450
    $expectedRefunds = [double]$a.refundedAmount + [double]$b.refundedAmount
    $expectedCash = [double]$a.paidAmount + [double]$b.paidAmount + [double]$bookingC.paidAmount - $expectedRefunds + $damageA + $feesA # C is paid too (card)
    $today = Get-LocalDate (Get-Date)
    $range = "from=$(Get-LocalDate (Get-Date).AddDays(-1))&to=$(Get-LocalDate (Get-Date).AddDays(5))"

    Write-Step "Revenue report (JSON): every category against what the modules returned"
    $rev = Wait-Until { $r = Get-Report $co "revenue" "$range&groupBy=Vehicle"; if ($r.Status -eq 200 -and (Same $r.Body.kpis.netRevenue $expectedNet) -and $r.Body.kpis.bookings -eq 2) { $r.Body } } "net revenue $expectedNet = A $netA + penalty $penaltyB + late damage 450" 45
    Assert-That (Same $rev.kpis.extras $extrasA) "extras $($rev.kpis.extras) = GPS lines of A ($extrasA)"
    Assert-That (Same $rev.kpis.damages ($damageA + 450)) "damages $($rev.kpis.damages) = 600 at the return + 450 late"
    Assert-That (Same $rev.kpis.penalties $penaltyB) "penalties $($rev.kpis.penalties) = cancellation of B"
    Assert-That (Same $rev.kpis.refunds $expectedRefunds) "refunds $($rev.kpis.refunds) = A $($a.refundedAmount) + B $($b.refundedAmount)"
    Assert-That (Same $rev.kpis.fees $feesA) "other fees $($rev.kpis.fees)"
    Assert-That (Same ($rev.kpis.grossRevenue - $rev.kpis.refunds) $rev.kpis.netRevenue) "gross - refunds = net"
    $byVehicle = Get-Section $rev "byGroup"
    $row1 = @($byVehicle.rows) | Where-Object { $_.name -like "*Octavia*" -and (Same $_.net ($netA + 450)) }
    Assert-That (@($row1).Count -eq 1) "per vehicle: car 1 earned $($netA + 450)"
    $cash = Wait-Until { $r = Get-Report $co "revenue" $range; $script:lastCash = $r.Body.kpis.cashCollected; if (Same $r.Body.kpis.cashCollected $expectedCash) { $r.Body.kpis.cashCollected } } "cash collected $expectedCash (payments A + B + C, deposit kept from A, minus refund of B)" 30

    Write-Step "Revenue report in PDF, XLSX and CSV (Bridge: the same report, other exporters)"
    foreach ($f in @(@{ Format = "pdf"; Magic = "%PDF" }, @{ Format = "xlsx"; Magic = "PK" }, @{ Format = "csv"; Magic = $null })) {
        $file = Join-Path $OutDir "reporting-revenue.$($f.Format)"
        Save-ApiFile "/api/reporting/reports/revenue?partnerId=$($co.Partner.id)&$range&format=$($f.Format)" $co.Operator $file
        $bytes = [System.IO.File]::ReadAllBytes($file)
        if ($f.Magic) {
            Assert-That ([System.Text.Encoding]::ASCII.GetString($bytes, 0, $f.Magic.Length) -eq $f.Magic -and $bytes.Length -gt 500) "$($f.Format): $($bytes.Length) bytes ($file)"
        } else {
            $text = [System.Text.Encoding]::UTF8.GetString($bytes)
            Assert-That ($text.Contains("Indicator,Valoare") -and $text.Contains(([double]$rev.kpis.netRevenue).ToString("0.##", [Globalization.CultureInfo]::InvariantCulture))) "csv: KPIs with net revenue $($rev.kpis.netRevenue)"
        }
    }
    foreach ($kind in "occupancy", "maintenance-costs", "damages", "extras", "cancellations", "weekly-summary") {
        $file = Join-Path $OutDir "reporting-$kind.pdf"
        Save-ApiFile "/api/reporting/reports/$($kind)?partnerId=$($co.Partner.id)&$range&format=pdf" $co.Operator $file
        Assert-That ([System.Text.Encoding]::ASCII.GetString([System.IO.File]::ReadAllBytes($file), 0, 4) -eq "%PDF") "$kind as PDF"
    }

    Write-Step "Extras, damages, maintenance costs, cancellations"
    $ext = (Expect (Get-Report $co "extras" $range) 200 "extras report")
    $gps = @((Get-Section $ext "topExtras").rows)[0]
    Assert-That ($gps.type -eq "Gps" -and $gps.bookings -eq 1 -and (Same $gps.revenue $extrasA)) "top extra: GPS, 1 rental, $($gps.revenue)"
    $dmg = Wait-Until { $r = Get-Report $co "damages" $range; if ($r.Body.kpis.damages -eq 2 -and (Same $r.Body.kpis.recovered 1050)) { $r.Body } } "damages: 2 cases, recovered 1050" 30
    Assert-That ((Same $dmg.kpis.cost 1050) -and (Same $dmg.kpis.recoveryRate 100) -and $dmg.kpis.openCases -eq 0) "cost 1050, recovered 100 %, none open"
    $customerRow = @((Get-Section $dmg "byCustomer").rows)[0]
    Assert-That ($customerRow.customer -like "*$($co.ClientEmail)*" -and $customerRow.damages -eq 2) "per client: $($customerRow.customer)"
    $mnt = Wait-Until { $r = Get-Report $co "maintenance-costs" $range; if (Same $r.Body.kpis.maintenanceCost 1800) { $r.Body } } "maintenance cost 1800" 30
    $car2Row = @((Get-Section $mnt "byVehicle").rows) | Where-Object { $_.workOrders -eq 1 }
    Assert-That ($car2Row.saleCandidate -eq "DA" -and (Same $car2Row.cost 1800) -and (Same $car2Row.revenue $penaltyB)) "car 2: cost 1800 vs revenue $penaltyB -> candidate for sale"
    $can = (Expect (Get-Report $co "cancellations" $range) 200 "cancellations report")
    Assert-That ($can.kpis.bookings -eq 3 -and $can.kpis.cancelled -eq 1 -and (Same $can.kpis.cancellationRate 33.33) -and (Same $can.kpis.noShowRate 0)) "3 bookings picking up, 1 cancelled: 33.33 %, no-shows 0 %"

    Write-Step "Occupancy of car 3 over the days of booking C"
    $cFrom = Get-LocalDate $bookingC.pickupAt
    $cTo = Get-LocalDate $bookingC.returnAt
    $days = ([DateTime]::ParseExact($cTo, "yyyy-MM-dd", $null) - [DateTime]::ParseExact($cFrom, "yyyy-MM-dd", $null)).Days + 1
    $occ = (Expect (Invoke-Api GET "/api/reporting/reports/occupancy?partnerId=$($co.Partner.id)&vehicleId=$($car3.id)&from=$cFrom&to=$cTo" $null $co.Operator) 200 "occupancy report")
    $expectedOcc = [math]::Round(48 / ($days * 24) * 100, 2)
    Assert-That ((Same $occ.kpis.occupancy $expectedOcc) -and (Same (@((Get-Section $occ "byVehicle").rows)[0].occupiedHours) 48)) "48 h booked of $($days * 24) h: $($occ.kpis.occupancy) %"
    $weekly = (Expect (Invoke-Api GET "/api/reporting/reports/occupancy?partnerId=$($co.Partner.id)&$range&granularity=Week" $null $co.Operator) 200 "occupancy per week")
    Assert-That (@((Get-Section $weekly "byPeriod").rows).Count -ge 1 -and (@((Get-Section $weekly "byPeriod").rows)[0].period -match "^\d{4}-W\d{2}$")) "weekly buckets ($(@((Get-Section $weekly "byPeriod").rows | ForEach-Object { $_.period }) -join ', '))"

    Write-Step "Dashboard (operator): KPIs of his company"
    $fleetInService = { @($car1, $car2, $car3 | Where-Object { (Invoke-Api GET "/api/fleet/vehicles/$($_.id)" $null $co.Operator).Body.status -eq "InService" }).Count }
    $dash = Wait-Until { $d = (Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body; if ($d.vehiclesInService -eq (& $fleetInService) -and (Same $d.revenueThisMonth $expectedNet)) { $d } } "dashboard settled (vehicles in service as in Fleet)" 45
    Assert-That ($dash.partnerId -eq $co.Partner.id) "scope forced to the operator's company"
    Assert-That ($dash.vehiclesTotal -eq 3 -and $dash.confirmedUpcoming -eq 1 -and $dash.activeRentals -eq 0 -and $dash.openDamageCases -eq 0) "3 vehicles, 1 upcoming booking, no active rental, no open damage case"
    Assert-That ($dash.documentsExpiringSoon -eq 0 -and $dash.documentsExpired -eq 0) "no documents expiring"
    $series = (Expect (Invoke-Api GET "/api/reporting/dashboard/series?metric=Revenue&granularity=Day&$range" $null $co.Operator) 200 "revenue series")
    Assert-That (Same ((@($series.points) | Measure-Object value -Sum).Sum) $expectedNet) "daily revenue series sums to $expectedNet"

    Write-Step "Caching proxy: a repeated request is a hit; a new event invalidates it"
    $cached = Wait-Until { $x = (Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body; $y = (Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body; if ($x.generatedAtUtc -eq $y.generatedAtUtc) { $x } } "same generatedAtUtc twice (served from the cache)"
    Expect (Invoke-Api POST "/api/fleet/vehicles/$($car3.id)/documents" @{ type = "Casco"; number = "CASCO-$($co.Run)"; validFrom = (Get-Date).AddDays(-355).ToString("yyyy-MM-dd"); expiresOn = (Get-Date).AddDays(10).ToString("yyyy-MM-dd") } $co.Operator) 201 "CASCO of car 3 expiring in 10 days (Fleet event)" | Out-Null
    $fresh = Wait-Until { $d = (Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body; if ($d.documentsExpiringSoon -eq 1) { $d } } "dashboard shows the expiring document before the cache expiry" 20
    Assert-That ($fresh.generatedAtUtc -ne $cached.generatedAtUtc) "recomputed ($($cached.generatedAtUtc) -> $($fresh.generatedAtUtc))"

    Write-Step "Multi-tenant proxy"
    $other = [guid]::NewGuid()
    Assert-That ((Invoke-Api GET "/api/reporting/dashboard?partnerId=$other" $null $co.Operator).Status -eq 404) "operator, other company: 404"
    Assert-That ((Invoke-Api GET "/api/reporting/reports/revenue?partnerId=$other" $null $co.Operator).Status -eq 404) "operator, report of another company: 404"
    Assert-That ((Invoke-Api GET "/api/reporting/dashboard" $null $co.Mechanic).Status -eq 403) "mechanic: 403"
    Assert-That ((Invoke-Api GET "/api/reporting/dashboard" $null $co.Client).Status -eq 403) "client: 403"
    Assert-That ((Invoke-Api POST "/api/reporting/projections/rebuild" $null $co.Operator).Status -eq 403) "operator cannot rebuild: 403"
    $adminView = (Expect (Invoke-Api GET "/api/reporting/dashboard?partnerId=$($co.Partner.id)" $null $co.Admin) 200 "admin, the company")
    Assert-That (Same $adminView.revenueThisMonth $expectedNet) "admin sees the same figures for the company"
    Expect (Invoke-Api GET "/api/reporting/dashboard" $null $co.Admin) 200 "admin, global dashboard" | Out-Null
    $bad = Invoke-Api GET "/api/reporting/reports/revenue?from=2026-05-10&to=2026-05-01" $null $co.Admin
    Assert-That ($bad.Status -eq 400) "invalid period: 400 (ValidateParameters step)"

    Write-Step "Weekly report: e-mailed with the PDF to the operator (manual run for this company)"
    $now = [TimeZoneInfo]::ConvertTimeFromUtc((Get-Date).ToUniversalTime(), $tz)
    $monday = $now.Date.AddDays(-((([int]$now.DayOfWeek) + 6) % 7)).ToString("yyyy-MM-dd")
    $run = Expect (Invoke-Api POST "/api/reporting/scheduled/weekly/run?weekStart=$monday&partnerId=$($co.Partner.id)" $null $co.Admin) 200 "weekly report run (week of $monday)"
    Assert-That ($run.reports -eq 1 -and $run.recipients -eq 1) "1 report, 1 recipient"
    $mail = Wait-Notification $co $co.OperatorEmail "WeeklyReport" "operator e-mailed (Notifications)" "Email"
    Assert-That (@($mail[0].attachments).Count -eq 1 -and $mail[0].subject -like "*raport*") "subject '$($mail[0].subject)', PDF attached"
    Assert-That ((Invoke-Api POST "/api/reporting/scheduled/weekly/run" $null $co.Operator).Status -eq 403) "operator cannot run it: 403"

    Write-Step "Rebuild of the projections from the modules' data: same figures"
    $rebuilt = Expect (Invoke-Api POST "/api/reporting/projections/rebuild" $null $co.Admin) 200 "rebuild"
    Assert-That ($rebuilt.bookings -ge 3 -and $rebuilt.vehicles -ge 3 -and $rebuilt.workOrders -ge 1) "rebuilt: $($rebuilt.bookings) bookings, $($rebuilt.vehicles) vehicles, $($rebuilt.cashMovements) cash movements, $($rebuilt.damageCases) damage cases in $($rebuilt.durationMs) ms"
    $after = (Expect (Get-Report $co "revenue" $range) 200 "revenue after the rebuild")
    Assert-That ((Same $after.kpis.netRevenue $expectedNet) -and (Same $after.kpis.refunds $expectedRefunds) -and (Same $after.kpis.extras $extrasA) -and (Same $after.kpis.cashCollected $cash)) "net $($after.kpis.netRevenue), refunds, extras and cash unchanged"
    $dmgAfter = (Expect (Get-Report $co "damages" $range) 200 "damages after the rebuild")
    Assert-That ($dmgAfter.kpis.damages -eq 2 -and (Same $dmgAfter.kpis.recovered 1050)) "damages unchanged"
    Assert-That ((Invoke-Api GET "/api/reporting/dashboard" $null $co.Operator).Body.documentsExpiringSoon -eq 1) "dashboard recomputed from the rebuilt model (cache dropped)"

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

exit (Complete-E2E "Reporting E2E")
