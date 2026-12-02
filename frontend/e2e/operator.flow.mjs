// Browser check of the operator interface (frontend step 2) on the demo data of "AutoRent Demo SRL":
// a new operator (…@e2e.md, created through the API by the Development admin) signs in with the forced 2FA setup →
// dashboard → bookings (search, confirm, undo, confirm) → handover wizard (contract OTP + drawn signature, cash, pickup
// inspection, start) → return wizard (inspection with a damage and a photo, the mechanic estimates through the API,
// approval, fees, finish) → client documents → fleet (photo, status history, costs) → pricing → payments →
// contract template preview → report + PDF export.
// Needs the API (:5144, demo seed, User Secrets with the admin's password and TOTP secret) and the frontend (npm run dev).
// Changes demo bookings (see README); the operator account is removed by tests\e2e\Clear-E2EData.ps1.
//   npm run e2e:operator
import { SAMPLE_JPEG, api, apiLogin, otpFromMail, startRun, totp, typeCode, until, userSecret, DEMO_PASSWORD } from './lib.mjs'

const PARTNER_NAME = 'AutoRent Demo SRL'
const MECHANIC = 'mecanic.autorent@demo.rentcar.md'
const run = await startRun('operator')
const { page } = run

const step = (name) => page.locator('.mantine-Stepper-step', { hasText: name }).click()
const confirmDialog = async () => {
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('button', { name: 'Confirmă' }).click()
  await dialog.waitFor({ state: 'detached', timeout: 20000 })
}
/** A demo client books a free car of the company for next week and pays it with the test card (→ PendingConfirmation). */
async function createPaidBooking(partnerId) {
  const client = (await api('POST', '/api/identity/auth/login', { body: { email: 'maria.popa@demo.rentcar.md', password: DEMO_PASSWORD } })).accessToken
  const locations = (await api('GET', '/api/catalog/locations')).filter((l) => l.partnerId === partnerId)
  for (let days = 7; days < 40; days += 3) {
    const pickupAt = new Date(Date.UTC(new Date().getUTCFullYear(), new Date().getUTCMonth(), new Date().getUTCDate() + days, 8)).toISOString().replace('.000Z', 'Z')
    const returnAt = new Date(Date.parse(pickupAt) + 2 * 86_400_000).toISOString().replace('.000Z', 'Z')
    for (const location of locations) {
      const free = await api('GET', `/api/booking/availability?LocationId=${location.id}&PickupAt=${pickupAt}&ReturnAt=${returnAt}`)
      if (free.length === 0) continue
      const booking = await api('POST', '/api/booking/bookings', { token: client, body: { vehicleId: free[0].vehicleId, pickupAt, returnAt, returnLocationId: null, extras: [], promoCode: null } })
      await api('POST', `/api/booking/my-bookings/${booking.id}/pay`, { token: client, body: { method: 'Card', cardToken: '4242424242424242' } })
      run.log('demo client booked and paid', booking.id)
      return booking.id
    }
  }
  throw new Error('no free car of the company to book')
}

const token = () => page.evaluate(() => JSON.parse(localStorage.getItem('rentcar.session')).accessToken)

await run.finish(async () => {
  run.section('A. A new operator of the company, created by the admin')
  await until(() => fetch('http://localhost:5173/api/catalog/locations').then((r) => r.ok), 'API + Vite', 120)
  const admin = await apiLogin('admin@rentcar.local', userSecret('Identity:Seed:AdminPassword'), userSecret('Identity:Seed:AdminTotpSecret'))
  const partner = (await api('GET', `/api/partners?Text=${encodeURIComponent('AutoRent')}`, { token: admin })).items.find((p) => p.name === PARTNER_NAME)
  const email = `op-ui-${Date.now() % 1_000_000}@e2e.md`
  const password = `Op!Ui${Date.now() % 100000}xx`
  await api('POST', '/api/identity/users', { token: admin, body: { email, password, firstName: 'Elena', lastName: 'Operator', role: 'Operator', partnerId: partner.id } })
  run.log('operator', email)

  run.section('B. Sign in: password → forced 2FA setup (QR + key) → recovery codes → dashboard')
  await page.goto('http://localhost:5173/login')
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Parola').fill(password)
  await page.getByRole('button', { name: 'Intră în cont' }).click()
  const secret = (await page.getByTestId('totp-secret').textContent()).trim().split(/\s/)[0]
  await run.shot('2fa-setup')
  await typeCode(page, totp(secret), page.locator('main'))
  await page.getByRole('button', { name: 'Le-am salvat, continuă' }).click()
  await page.getByRole('heading', { name: 'Panoul firmei' }).waitFor()
  await page.getByText('Ridicări azi').waitFor()
  await page.waitForTimeout(1500)
  await run.shot('dashboard')
  run.log('dashboard with KPIs and charts')

  run.section('C. Bookings: search, confirm, undo, confirm again')
  const auth = await token()
  let pending = (await api('GET', '/api/booking/operator/bookings?Status=PendingConfirmation&PageSize=50', { token: auth })).items
  if (pending.length === 0) {
    await createPaidBooking(partner.id) // the demo data ran out of bookings to confirm: a demo client books and pays one
    pending = (await api('GET', '/api/booking/operator/bookings?Status=PendingConfirmation&PageSize=50', { token: auth })).items
  }
  const toConfirm = pending[0]
  await page.goto('http://localhost:5173/staff/bookings')
  await page.getByLabel('Caută').fill(toConfirm.registrationNumber)
  await page.getByLabel('Stare').first().click()
  await page.getByRole('option', { name: 'Așteaptă confirmarea' }).click()
  await page.getByRole('link', { name: toConfirm.id.slice(-8).toUpperCase() }).click()
  await page.getByRole('button', { name: 'Confirmă', exact: true }).click()
  await confirmDialog()
  await page.getByText('Confirmată').first().waitFor()
  await page.getByRole('button', { name: 'Anulează ultima acțiune' }).click()
  await confirmDialog()
  await page.getByText('Așteaptă confirmarea').first().waitFor()
  await page.getByRole('button', { name: 'Confirmă', exact: true }).click()
  await confirmDialog()
  await page.getByText('Confirmată').first().waitFor()
  await page.getByText('↶ Confirmare').waitFor() // the undo is in the audit log
  await run.shot('booking-confirmed-undo-audit')
  run.log('confirmed, undone, confirmed again', toConfirm.id)

  run.section('D. Handover wizard')
  const confirmed = (await api('GET', '/api/booking/operator/bookings?Status=Confirmed&PageSize=50', { token: auth })).items
  const handover = confirmed.find((b) => b.id !== toConfirm.id) ?? confirmed[0]
  run.log('booking', handover.id, handover.registrationNumber, handover.customerName, handover.paymentMethod)
  await page.goto(`http://localhost:5173/staff/bookings/${handover.id}/handover`)
  await page.getByRole('heading', { name: 'Predarea mașinii' }).waitFor()
  await page.locator('.mantine-Stepper-step', { hasText: 'Client și documente' }).waitFor()
  await run.shot('handover-client')

  await step('Contract')
  await until(async () => (await page.getByText(/Contractul e semnat|Lipsește semnătura/).count()) > 0, 'contract loaded', 30)
  if (await page.getByRole('button', { name: 'Semnare cu OTP' }).count()) {
    await page.getByRole('button', { name: 'Semnare cu OTP' }).click()
    const since = Date.now() - 1000
    await page.getByRole('dialog').getByRole('button', { name: 'Trimite codul' }).click()
    await page.getByRole('dialog').getByText(/Am trimis codul/).waitFor()
    await typeCode(page, await otpFromMail(handover.customerEmail, since))
    await confirmDialog()
    run.log('contract signed with OTP (code from the client e-mail)')
  }
  if (await page.getByTestId('signature-pad').count()) {
    const box = await page.getByTestId('signature-pad').boundingBox()
    await page.mouse.move(box.x + 30, box.y + 120)
    await page.mouse.down()
    for (let x = 30; x <= 260; x += 10) await page.mouse.move(box.x + x, box.y + 120 - Math.sin(x / 20) * 40)
    await page.mouse.up()
    await run.shot('handover-signature')
    await page.getByRole('button', { name: 'Salvează semnătura' }).click()
    await page.getByText('Semnătura a fost salvată.').waitFor()
    run.log('drawn signature saved')
  }
  await page.getByText('Contractul e semnat.').waitFor({ timeout: 20000 })

  await step('Plată și garanție')
  if (await page.getByRole('button', { name: 'Confirmă încasarea' }).count()) {
    await page.getByRole('button', { name: 'Confirmă încasarea' }).click()
    await confirmDialog()
    run.log('cash payment confirmed')
  }
  await page.getByText('Plata e încasată.').waitFor({ timeout: 20000 })

  await step('Inspecția de predare')
  if (await page.getByRole('button', { name: 'Începe inspecția de predare' }).count()) await page.getByRole('button', { name: 'Începe inspecția de predare' }).click()
  await page.getByRole('button', { name: 'Salvează citirile' }).click()
  await page.getByText('Salvat.').first().waitFor()
  if (await page.getByRole('button', { name: 'Salvează verificările' }).count()) {
    await page.getByRole('button', { name: 'Salvează verificările' }).click()
    await page.waitForTimeout(500)
  }
  await page.getByTestId('complete-inspection').click()
  await page.getByText('Inspecția de predare e finalizată.').waitFor()
  await run.shot('handover-inspection')

  await step('Start închiriere')
  await page.getByTestId('start-rental').click()
  await page.waitForURL(new RegExp(`/staff/bookings/${handover.id}$`), { timeout: 30000 })
  await page.getByText('Închiriere în curs').first().waitFor()
  run.log('rental started')

  run.section('E. Return wizard: damage with a photo, mechanic estimate, approval, fees, finish')
  await page.goto(`http://localhost:5173/staff/bookings/${handover.id}/return`)
  await page.getByRole('button', { name: 'Începe inspecția de returnare' }).click()
  const mileage = page.getByLabel('Kilometraj')
  await mileage.fill(String(Number((await mileage.inputValue()).replace(/\D/g, '') || '0') + 1200))
  await page.getByLabel('Curată').uncheck()
  await page.getByRole('button', { name: 'Salvează citirile' }).click()
  await page.getByText('Salvat.').first().waitFor()
  await page.getByRole('button', { name: /^Stânga:/ }).click()
  await page.getByRole('button', { name: 'Ușă față' }).click()
  const damageForm = page.getByRole('dialog')
  await damageForm.getByLabel('Descriere (opțional)').fill('Zgârietură nouă pe ușa șoferului')
  await damageForm.getByTestId('save-damage').click()
  await damageForm.waitFor({ state: 'detached' })
  const damage = page.getByTestId('damage-row').first()
  await damage.waitFor()
  await damage.locator('input[type=file]').setInputFiles({ name: 'damage.jpg', mimeType: 'image/jpeg', buffer: SAMPLE_JPEG })
  await damage.getByText('1 poze').waitFor()
  await run.shot('return-damage-photo')
  await page.getByTestId('complete-inspection').click()
  await page.locator('.mantine-Stepper-step', { hasText: 'Inspecția de returnare' }).getByText('Gata').waitFor()

  await step('Daune noi')
  await page.getByTestId('new-damage').first().waitFor()
  run.log('new damage detected against the pickup inspection')

  // The mechanic estimates the damage case (Mechanic role, through the API)
  const mechanic = await apiLogin(MECHANIC, DEMO_PASSWORD)
  const cases = await until(async () => {
    const list = await api('GET', `/api/inspections/damage-cases?bookingId=${handover.id}`, { token: mechanic })
    return list.filter((c) => c.status === 'Open' && !c.isLate).length > 0 ? list : null
  }, 'damage case opened', 30)
  for (const c of cases.filter((x) => x.status === 'Open')) {
    await api('POST', `/api/inspections/damage-cases/${c.id}/estimate`, { token: mechanic, body: { amount: 450, note: 'Vopsire ușă' } })
  }
  run.log('mechanic estimated', cases.length, 'case(s)')

  await step('Cazuri de daună')
  await page.getByRole('button', { name: 'Reîmprospătează' }).click()
  await page.getByRole('button', { name: 'Aprobă' }).first().waitFor()
  while (await page.getByRole('button', { name: 'Aprobă' }).count()) {
    await page.getByRole('button', { name: 'Aprobă' }).first().click()
    await confirmDialog()
  }
  await page.getByText('Toate cazurile sunt decise.').waitFor()

  await step('Taxe')
  await page.getByLabel('Amenzi de circulație').fill('100')
  await page.getByTestId('fees-preview').getByText('Amenzi', { exact: true }).waitFor()
  await run.shot('return-fees')
  run.log('fees:', (await page.getByTestId('fees-total').textContent()).trim())

  await step('Finalizare')
  await page.getByTestId('finish-rental').click()
  await page.waitForURL(new RegExp(`/staff/bookings/${handover.id}$`), { timeout: 30000 })
  await page.getByText('Finalizată').first().waitFor()
  await run.shot('booking-completed')
  run.log('return finished')

  run.section('F. Client documents')
  await page.goto(`http://localhost:5173/staff/clients/${handover.customerId}`)
  await page.getByText('Istoricul rezervărilor la firma ta').waitFor()
  await run.shot('client')

  run.section('G. Fleet: photo, status history, costs')
  await page.goto(`http://localhost:5173/staff/fleet/${handover.vehicleId}`)
  await page.getByRole('tab', { name: 'Poze' }).click()
  await page.locator('input[type=file]').setInputFiles({ name: 'car.jpg', mimeType: 'image/jpeg', buffer: SAMPLE_JPEG })
  await page.getByRole('button', { name: 'Șterge poza' }).first().waitFor()
  await run.shot('fleet-photo')
  await page.getByRole('button', { name: 'Șterge poza' }).first().click() // keep the demo car as it was
  await page.getByText(/Nicio poză/).waitFor()
  await page.getByRole('tab', { name: 'Istoricul stărilor' }).click()
  await page.getByText(/Închiriată|Disponibilă|Rezervată/).first().waitFor()
  await run.shot('fleet-history')
  await page.getByRole('tab', { name: 'Întreținere și costuri' }).click()
  await page.getByText('Cost întreținere').waitFor()

  run.section('H. Pricing, payments, contract template, reports')
  await page.goto('http://localhost:5173/staff/pricing')
  await page.getByRole('columnheader', { name: 'Tarif zilnic' }).waitFor()
  await page.getByRole('tab', { name: 'Politica rezervărilor' }).click()
  await page.getByText('Penalizări la anulare').waitFor()
  await run.shot('pricing-booking-policy')
  await page.goto('http://localhost:5173/staff/payments')
  await page.getByRole('tab', { name: 'Facturi' }).click()
  await page.getByRole('columnheader', { name: 'Număr' }).waitFor()
  await page.goto('http://localhost:5173/staff/company')
  await page.getByRole('tab', { name: 'Șablonul contractului' }).click()
  await page.getByTestId('template-preview').waitFor()
  await run.shot('contract-template')
  await page.goto('http://localhost:5173/staff/reports')
  await page.getByRole('button', { name: 'Afișează' }).click()
  await page.getByTestId('report-document').waitFor({ timeout: 30000 })
  const firstCell = (await page.getByTestId('report-document').locator('tbody tr').first().locator('td').first().textContent()).trim()
  if (firstCell === '—') throw new Error('the report table shows no values')
  run.log('report first row:', firstCell)
  const pdf = page.waitForEvent('download')
  await page.getByRole('button', { name: 'PDF' }).click()
  run.log('report PDF:', (await pdf).suggestedFilename())
  await run.shot('report')

  run.section('I. Tablet layout of the dashboard')
  await page.setViewportSize({ width: 820, height: 1180 })
  await page.goto('http://localhost:5173/staff')
  await page.getByText('Ridicări azi').waitFor()
  await run.shot('dashboard-tablet')
})
