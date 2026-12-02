// Browser check of the mechanic interface (frontend step 3) on the demo data of "AutoRent Demo SRL", on a tablet viewport:
// a new mechanic (...@e2e.md, created through the API by the Development admin, 2FA turned on through the API) signs in with
// the 2FA code -> dashboard -> return inspection from the day's agenda (readings, checklist, a pickup damage marked, a new
// damage with a camera photo) -> estimate of the damage case (parts + labour) -> the operator approves it and ends the
// rental (API) -> the new-work-order form (the order is cancelled right after) -> the damage repair work order opened by the
// approval, walked through every step with the quality check failed once and passed the second time -> dues, vehicle
// history, workshops -> phone layout. When today's demo returns are used up, a rental is prepared through the API.
// Needs the API (:5144, demo seed, User Secrets with the admin's password and TOTP secret) and the frontend (npm run dev).
// Changes demo data (see README); the mechanic account is removed by tests\e2e\Clear-E2EData.ps1.
//   npm run e2e:mechanic
import { DEMO_PASSWORD, SAMPLE_JPEG, api, apiLogin, otpFromMail, startRun, totp, until, userSecret } from './lib.mjs'

const PARTNER_NAME = 'AutoRent Demo SRL'
const URL = 'http://localhost:5173'
const run = await startRun('mechanic', { viewport: { width: 1024, height: 1366 } })
const { page } = run

/** Waits for the next 30 s TOTP step when the current one is about to expire (a code is accepted only once). */
async function freshTotp(secret) {
  if (Date.now() % 30000 > 25000) await page.waitForTimeout(30000 - (Date.now() % 30000) + 500)
  return totp(secret)
}

const PNG_1X1 = 'data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII='
const CLIENT = 'maria.popa@demo.rentcar.md'
const iso = (ms) => new Date(ms).toISOString().replace(/\.\d{3}Z$/, 'Z')

/**
 * A rental of the company that is out now (when today's demo returns are used up): a demo client books a free car from
 * in 10 minutes for a day and pays it; the admin confirms; the client signs the contract with the e-mailed OTP, the drawn
 * signature is added; the admin hands the car over (start-rental, card deposit).
 */
async function prepareRental(admin, partnerId) {
  const client = (await api('POST', '/api/identity/auth/login', { body: { email: CLIENT, password: DEMO_PASSWORD } })).accessToken
  const pickupAt = iso(Date.now() + 10 * 60_000)
  const returnAt = iso(Date.now() + 10 * 60_000 + 86_400_000)
  const locations = (await api('GET', '/api/catalog/locations')).filter((l) => l.partnerId === partnerId)
  for (const location of locations) {
    const free = await api('GET', `/api/booking/availability?LocationId=${location.id}&PickupAt=${pickupAt}&ReturnAt=${returnAt}`)
    if (free.length === 0) continue
    const booking = await api('POST', '/api/booking/bookings', { token: client, body: { vehicleId: free[0].vehicleId, pickupAt, returnAt, returnLocationId: null, extras: [], promoCode: null } })
    await api('POST', `/api/booking/my-bookings/${booking.id}/pay`, { token: client, body: { method: 'Card', cardToken: '4242424242424242' } })
    await api('POST', `/api/booking/operator/bookings/${booking.id}/confirm`, { token: admin })
    const contract = await until(() => api('GET', `/api/contracts/bookings/${booking.id}`, { token: client }), 'contract generated', 30)
    const since = Date.now() - 1000
    const otp = await api('POST', `/api/contracts/${contract.id}/otp`, { token: client, body: { channel: 'Email' } })
    await api('POST', `/api/contracts/${contract.id}/sign`, { token: client, body: { challengeId: otp.challengeId, code: await otpFromMail(CLIENT, since) } })
    await api('POST', `/api/contracts/${contract.id}/handwritten-signature`, { token: admin, body: { imageBase64: PNG_1X1 } })
    const vehicle = await api('GET', `/api/fleet/vehicles/${booking.vehicleId}`, { token: admin })
    await api('POST', `/api/booking/operator/bookings/${booking.id}/start-rental`, {
      token: admin,
      body: { mileage: vehicle.mileage, fuelLevelPercent: 100, notes: null, depositMethod: 'Card', cardToken: '4242424242424242' },
    })
    run.log('rental prepared', vehicle.registrationNumber, 'returns', returnAt)
    return { bookingId: booking.id, registrationNumber: vehicle.registrationNumber, returnAt }
  }
  throw new Error('no free car of the company for a rental')
}

async function saveReadings(mileage, levelButton) {
  const field = page.getByLabel('Kilometraj')
  await field.fill(String(mileage))
  if (levelButton) await page.getByRole('button', { name: levelButton }).click()
  await page.getByRole('button', { name: 'Salvează citirile' }).click()
  await page.getByText('Salvat.').first().waitFor()
}

async function checklist({ failFirst } = {}) {
  const items = page.getByTestId('checklist-item')
  if ((await items.count()) === 0) return
  if (failFirst) {
    await items.first().getByText('Problemă').click()
    await items.first().getByLabel('Ce nu e în regulă? (opțional)').fill('Frânele scârțâie încă')
  }
  const allOk = page.getByRole('button', { name: 'Restul sunt în regulă' })
  if (await allOk.count()) await allOk.click()
  await page.getByRole('button', { name: 'Salvează verificările' }).click()
  await page.waitForTimeout(600)
}

await run.finish(async () => {
  run.section('A. A new mechanic of the company (created by the admin) with 2FA turned on')
  await until(() => fetch(`${URL}/api/catalog/locations`).then((r) => r.ok), 'API + Vite', 120)
  const admin = await apiLogin('admin@rentcar.local', userSecret('Identity:Seed:AdminPassword'), userSecret('Identity:Seed:AdminTotpSecret'))
  const partner = (await api('GET', `/api/partners?Text=${encodeURIComponent('AutoRent')}`, { token: admin })).items.find((p) => p.name === PARTNER_NAME)
  // Repeatable: a work order of an interrupted earlier run is cancelled (its car leaves the service).
  for (const o of await api('GET', `/api/maintenance/work-orders?partnerId=${partner.id}`, { token: admin })) {
    if (o.title.endsWith('(e2e)') && (o.status === 'Open' || o.status === 'InProgress')) {
      await api('POST', `/api/maintenance/work-orders/${o.id}/cancel`, { token: admin, body: { reason: 'e2e: run interrupted' } })
      run.log('cancelled the work order of an earlier run', o.number)
    }
  }
  const email = `mec-ui-${Date.now() % 1_000_000}@e2e.md`
  const password = `Mec!Ui${Date.now() % 100000}xx`
  await api('POST', '/api/identity/users', { token: admin, body: { email, password, firstName: 'Andrei', lastName: 'Mecanic', role: 'Mechanic', partnerId: partner.id } })
  const first = await api('POST', '/api/identity/auth/login', { body: { email, password } })
  const setup = await api('POST', '/api/identity/me/2fa/setup', { token: first.accessToken })
  await api('POST', '/api/identity/me/2fa/enable', { token: first.accessToken, body: { code: await freshTotp(setup.secret) } })
  run.log('mechanic', email, '(2FA on)')

  run.section('B. Sign in: password -> 2FA code -> mechanic dashboard')
  // The enable call used this step's code: wait for the next one.
  await page.waitForTimeout(30000 - (Date.now() % 30000) + 500)
  await page.goto(`${URL}/login`)
  await page.getByLabel('E-mail').fill(email)
  await page.getByLabel('Parola').fill(password)
  await page.getByRole('button', { name: 'Intră în cont' }).click()
  await page.getByText('Verificare în doi pași').waitFor()
  await page.locator('main input').first().click()
  await page.keyboard.type(totp(setup.secret), { delay: 30 })
  if (await page.getByRole('button', { name: 'Verifică' }).isEnabled().catch(() => false)) await page.getByRole('button', { name: 'Verifică' }).click().catch(() => {})
  await page.getByRole('heading', { name: 'Panoul mecanicului' }).waitFor({ timeout: 20000 })
  await page.getByText('Inspecții azi').first().waitFor()
  await page.waitForTimeout(1000)
  await run.shot('dashboard')
  const mechanic = await page.evaluate(() => JSON.parse(localStorage.getItem('rentcar.session')).accessToken)

  run.section('C. Return inspection: readings, checklist, a pickup damage still there, a new damage with a photo')
  const agenda = await api('GET', '/api/inspections/agenda', { token: mechanic })
  let item = agenda.items.find((i) => i.kind === 'Return' && i.inspectionId == null)
  if (item) {
    run.log('agenda return today', item.registrationNumber, item.customerName, item.isOverdue ? '(overdue)' : '')
  } else {
    // The demo returns of today are used up: a rental is prepared and found in the agenda of its return day.
    item = await prepareRental(admin, partner.id)
    const day = new Date(item.returnAt).toLocaleDateString('sv-SE', { timeZone: 'Europe/Chisinau' })
    await page.goto(`${URL}/staff/inspections?date=${day}`)
  }
  await page.getByTestId('agenda-item').filter({ hasText: item.registrationNumber }).filter({ hasText: 'La returnare' }).getByTestId('agenda-open').click()
  await page.waitForURL(/\/staff\/inspections\/[0-9a-f-]+$/)
  const inspectionId = page.url().split('/').pop()
  const booking = await api('GET', `/api/booking/operator/bookings/${item.bookingId}`, { token: admin })
  await page.getByText('Citiri').first().waitFor()
  await saveReadings((booking.pickupMileage ?? 10000) + 340, 'Combustibil 75%')
  await checklist()
  const pickupDamage = page.getByTestId('pickup-damage').first()
  if (await pickupDamage.count()) {
    await pickupDamage.getByRole('button', { name: 'Încă prezentă' }).click()
    await pickupDamage.getByText('Marcată').waitFor()
    run.log('a pickup damage marked as still there')
  }
  await page.getByRole('button', { name: /^Dreapta:/ }).click()
  await page.getByRole('button', { name: 'Ușă spate' }).click()
  const form = page.getByRole('dialog')
  await form.getByRole('button', { name: 'Lovitură' }).click()
  await form.getByRole('button', { name: 'Gravitatea 3' }).click()
  await form.locator('input[type=file]').setInputFiles({ name: 'dent.jpg', mimeType: 'image/jpeg', buffer: SAMPLE_JPEG })
  await form.getByText('Poze (1)').waitFor()
  await run.shot('damage-form')
  await form.getByTestId('save-damage').click()
  await form.waitFor({ state: 'detached' })
  await page.getByTestId('damage-row').filter({ hasText: 'Ușă spate' }).getByText('1 poze').waitFor()
  await run.shot('return-inspection')
  await page.getByTestId('complete-inspection').click()
  await page.getByTestId('inspection-completed').waitFor({ timeout: 20000 })
  await page.getByText(/daune noi/).waitFor()
  run.log('return inspection completed', inspectionId)

  run.section('D. Damage case: pickup / return photos side by side, estimate with parts + labour')
  const caseRow = await until(async () => {
    const cases = await api('GET', `/api/inspections/damage-cases?bookingId=${item.bookingId}`, { token: mechanic })
    return cases.find((c) => c.inspectionId === inspectionId && c.status === 'Open')
  }, 'damage case opened', 30)
  await page.getByRole('link', { name: 'Estimează cazurile' }).click()
  await page.getByTestId('damage-case-row').first().waitFor()
  await page.goto(`${URL}/staff/damage-cases/${caseRow.id}`)
  await page.getByTestId('case-side').first().waitFor()
  await page.getByTestId('case-side').nth(1).locator('img').first().waitFor({ timeout: 15000 })
  await page.getByRole('button', { name: 'Pornește de la costul sugerat' }).click()
  await page.getByLabel('Manoperă').fill('250')
  await page.getByLabel('Observații pentru operator').fill('Îndreptare ușă spate + vopsire')
  await run.shot('damage-case')
  await page.getByTestId('send-estimate').click()
  await page.getByTestId('estimate-sent').waitFor()
  const estimated = await api('GET', `/api/inspections/damage-cases/${caseRow.id}`, { token: mechanic })
  if (estimated.status !== 'Estimated' || estimated.estimatedLaborCost !== 250 || estimated.estimatedCost !== estimated.suggestedCost + 250)
    throw new Error(`unexpected estimate ${JSON.stringify(estimated)}`)
  run.log('estimate sent:', estimated.estimatedCost, `(parts ${estimated.estimatedPartsCost} + labour ${estimated.estimatedLaborCost})`)

  run.section('E. The operator approves the case and ends the rental (API) -> a damage repair work order is opened')
  await api('POST', `/api/inspections/damage-cases/${caseRow.id}/approve`, { token: admin, body: { amount: null } })
  await api('POST', `/api/booking/operator/bookings/${item.bookingId}/finish-rental`, {
    token: admin,
    body: { mileage: 1, fuelLevelPercent: 1, isClean: true, trafficFines: 0, notes: null },
  })
  const repair = await until(async () => {
    const orders = await api('GET', `/api/maintenance/work-orders?vehicleId=${caseRow.vehicleId}&kind=DamageRepair`, { token: mechanic })
    return orders.find((o) => o.damageCaseId === caseRow.id && o.currentStep !== 'Open')
  }, 'damage repair work order past Open', 40)
  run.log('rental finished; work order', repair.number, '-', repair.title, '| waiting:', repair.waitingFor)

  run.section('F. New work order form (a repair of the same car, cancelled right after: it only checks the form)')
  await page.goto(`${URL}/staff/work-orders`)
  await page.getByRole('link', { name: 'Lucrare nouă' }).click()
  await page.getByText('Reparație', { exact: true }).click()
  await page.getByPlaceholder('Caută după număr sau model').fill(item.registrationNumber)
  await page.getByRole('option', { name: new RegExp(item.registrationNumber) }).click()
  await page.getByLabel('Titlu').fill('Verificare zgomot frâne (e2e)')
  await run.shot('new-work-order')
  await page.getByTestId('create-work-order').click()
  await page.waitForURL(/\/staff\/work-orders\/[0-9a-f-]+$/)
  await page.getByTestId('current-step').waitFor()
  const created = await api('GET', `/api/maintenance/work-orders/${page.url().split('/').pop()}`, { token: mechanic })
  await api('POST', `/api/maintenance/work-orders/${created.id}/cancel`, { token: admin, body: { reason: 'e2e: form check' } })
  run.log('created from the form and cancelled:', created.number, created.kind)

  run.section('G. The damage repair, step by step: assign, parts, labour, quality check failed once, then passed, closed')
  await page.goto(`${URL}/staff/work-orders?tab=workshop`)
  await page.getByTestId('work-order-row').filter({ hasText: repair.number }).click()
  await page.waitForURL(new RegExp(`/staff/work-orders/${repair.id}$`))
  const orderId = repair.id
  const stepStates = () => page.getByTestId('wo-step').evaluateAll((els) => els.map((e) => e.getAttribute('data-state')))
  await page.getByTestId('current-step').waitFor()
  run.log('steps', (await stepStates()).join(' '))
  await page.getByTestId('take-order').click()
  // The diagnosis comes from the damage case; no parts are required, so the order waits at the work.
  await page.getByLabel('Ore de manoperă').waitFor()
  await page.getByLabel('Piesa').fill('Kit vopsea + chit')
  await page.getByLabel('Cantitate').fill('1')
  await page.getByLabel('Preț unitar').fill('680')
  await page.getByTestId('add-part').click()
  await page.getByTestId('part-row').first().waitFor()
  await page.getByLabel('Ore de manoperă').fill('1.5')
  await page.getByLabel('Ce s-a lucrat (opțional)').fill('Ușa spate îndreptată și vopsită')
  await run.shot('work-order-work')
  await page.getByTestId('report-work').click()
  await page.getByTestId('open-quality').waitFor()
  await run.shot('work-order-quality')

  const qualityCheck = async (fail) => {
    const vehicle = await api('GET', `/api/fleet/vehicles/${caseRow.vehicleId}`, { token: mechanic })
    await page.getByTestId('open-quality').click()
    await page.waitForURL(/\/staff\/inspections\/[0-9a-f-]+\?workOrder=/)
    await page.getByText('Citiri').first().waitFor()
    await saveReadings(vehicle.mileage + 3)
    await checklist({ failFirst: fail })
    await page.getByTestId('complete-inspection').click()
    await page.getByTestId('inspection-completed').waitFor()
    await page.getByRole('link', { name: 'Înapoi la lucrare' }).click()
    await page.waitForURL(new RegExp(`/staff/work-orders/${orderId}$`))
    await page.getByTestId('advance').click()
  }
  await qualityCheck(true)
  await page.getByTestId('quality-failed').waitFor()
  await page.getByText('Frânele scârțâie încă').first().waitFor()
  await run.shot('work-order-quality-failed')
  run.log('quality check failed, work reopened:', (await stepStates()).join(' '))

  await page.getByLabel('Ore de manoperă').fill('2')
  await page.getByTestId('report-work').click()
  await page.getByTestId('open-quality').waitFor()
  await qualityCheck(false)
  await page.getByTestId('order-closed').waitFor({ timeout: 20000 })
  const states = await stepStates()
  if (states.some((s) => s !== 'done' && s !== 'skipped')) throw new Error(`steps not finished: ${states}`)
  const closed = await api('GET', `/api/maintenance/work-orders/${orderId}`, { token: mechanic })
  // The car comes back to the fleet (Fleet gets the change through the outbox).
  const car = await until(async () => { const v = await api('GET', `/api/fleet/vehicles/${caseRow.vehicleId}`, { token: mechanic }); return v.status === 'Available' && v }, 'car available again', 30)
  run.log('closed:', closed.number, 'total', closed.totalCost, '| steps', states.join(' '), '| car', car.status)
  await run.shot('work-order-closed')

  run.section('H. Dues, vehicle history and costs, workshops')
  await page.goto(`${URL}/staff/maintenance`)
  await page.getByRole('heading', { name: 'Revizii și ateliere' }).waitFor()
  await page.waitForTimeout(800)
  await run.shot('dues')
  await page.goto(`${URL}/staff/maintenance?tab=history&vehicle=${caseRow.vehicleId}`)
  await page.getByText('Costuri în ultimele 12 luni').waitFor()
  await page.getByText(closed.number).first().waitFor()
  await run.shot('vehicle-history')
  await page.getByRole('tab', { name: 'Ateliere' }).click()
  await page.waitForTimeout(800)
  await run.shot('workshops')

  run.section('I. Phone layout')
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(`${URL}/staff`)
  await page.getByRole('heading', { name: 'Panoul mecanicului' }).waitFor()
  await page.waitForTimeout(800)
  await run.shot('dashboard-phone')
  await page.goto(`${URL}/staff/inspections/${inspectionId}`)
  await page.getByText('Daune constatate').waitFor()
  await run.shot('inspection-phone')
})
