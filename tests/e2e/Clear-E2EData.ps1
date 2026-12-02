# Deletes the data left by the E2E scripts (companies "E2E Rent ...", users "...@e2e.md", their bookings, payments,
# contracts, signature files ...) from every module schema, in one transaction.
#
#   powershell -ExecutionPolicy Bypass -File tests\e2e\Clear-E2EData.ps1

. "$PSScriptRoot\E2E.Common.ps1"

Clear-E2EData | Out-Null
