# Deletes the demo data of "dotnet run --project src/RentCar.Api -- seed" (companies "... Demo SRL", users "...@demo.rentcar.md",
# their fleet, bookings, payments, contracts, inspections, work orders, notifications, reporting rows), so the seed can run again.
# Development only. The platform admin and every other datum stay.
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Clear-DemoData.ps1

. "$PSScriptRoot\E2E.Common.ps1"

Clear-E2EData -CompanyPattern "% Demo SRL" -EmailPattern "%@demo.rentcar.md" | Out-Null

# The seed's e-mails / SMS (Development pickup folders of the demo history)
foreach ($folder in "mail-demo", "sms-demo") {
    $path = Join-Path $script:ApiProject "App_Data\$folder"
    if (Test-Path $path) { Remove-Item -Recurse -Force $path; Write-Host "    removed App_Data\$folder" }
}
