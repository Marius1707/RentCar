// Browser check of the platform Admin interface (frontend step 4) on the demo data:
// sign-in with 2FA -> platform dashboard -> a new company (E2E Rent ...) with a location -> an operator for it (2FA turned on
// through the API, then reset by the Admin with a reason; the operator must set it up again) -> blacklist a demo client
// (and take it off again) -> edit a maintenance plan of a demo company through the company selector (and restore it) ->
// global report shown and exported to Excel, projections rebuilt -> resend a notification -> outbox, health and jobs, audit
// journal (the 2FA reset is there, without secrets), GDPR requests, consents and settings -> "work as this company".
// Needs the API (:5144, demo seed, User Secrets with the admin's password and TOTP secret) and the frontend (npm run dev).
// The company and the operator are removed by tests\e2e\Clear-E2EData.ps1 ("E2E Rent %", "%@e2e.md").
//   npm run e2e:admin
import { api, startRun, totp, until, userSecret } from './lib.mjs'

const URL = 'http://localhost:5173'
const ADMIN = 'admin@rentcar.local'
const DEMO_PARTNER = 'AutoRent Demo SRL'
const run = await startRun('admin')
const { page } = run

const confirmDialog = async (reason) => {
  const dialog = page.getByRole('dialog')
  if (reason) await dialog.getByRole('textbox').fill(reason)
  await dialog.getByRole('button', { name: 'Confirmă' }).click()
  await dialog.waitFor({ state: 'detached', timeout: 20000 })
}
const token = () => page.evaluate(() => JSON.parse(localStorage.getItem('rentcar.session')).accessToken)
const chooseScope = async (name) => {
  const select = page.getByTestId('partner-scope').first()
  await select.click()
  await page.getByRole('option', { name }).click()
}

await run.finish(async () => {
  run.section('A. Admin sign-in with 2FA -> platform dashboard')
  await until(() => fetch(`${URL}/api/catalog/locations`).then((r) => r.ok), 'API + Vite', 120)
  const password = userSecret('Identity:Seed:AdminPassword')
  const secret = userSecret('Identity:Seed:AdminTotpSecret')
  if (Date.now() % 30000 > 24000) await page.waitForTimeout(30000 - (Date.now() % 30000) + 500)
  await page.goto(`${URL}/login`)
  await page.getByLabel('E-mail').fill(ADMIN)
  await page.getByLabel('Parola').fill(password)
  await page.getByRole('button', { name: 'Intră în cont' }).click()
  await page.getByText('Verificare în doi pași').waitFor()
  // A code is accepted once per 30 s step (replay protection): when the step was already used (an earlier run), the next one.
  for (let attempt = 0; attempt < 3; attempt++) {
    await page.locator('main input').first().click()
    for (let i = 0; i < 6; i++) await page.keyboard.press('Backspace')
    await page.keyboard.type(totp(secret), { delay: 30 }) // the 6th digit submits the code
    const signedIn = await page.getByRole('heading', { name: 'Panoul platformei' }).waitFor({ timeout: 8000 }).then(() => true, () => false)
    if (signedIn || !(await page.getByText('Verificare în doi pași').isVisible())) break
    await page.waitForTimeout(30000 - (Date.now() % 30000) + 500)
  }
  await page.getByRole('heading', { name: 'Panoul platformei' }).waitFor({ timeout: 20000 })
  await page.getByTestId('partner-kpis').getByText(DEMO_PARTNER).waitFor()
  await page.getByTestId('platform-alerts').waitFor()
  await page.waitForTimeout(1500)
  await run.shot('dashboard')
  const admin = await token()
  run.log('dashboard with the KPIs of', (await page.getByTestId('partner-kpis').locator('tbody tr').count()), 'companies')

  run.section('B. A new company with a location')
  const n = Date.now() % 1_000_000
  const companyName = `E2E Rent Admin UI ${n}`
  await page.goto(`${URL}/staff/partners`)
  await page.getByRole('button', { name: 'Firmă nouă' }).click()
  const form = page.getByRole('dialog')
  await form.getByLabel('Firma').fill(companyName)
  await form.getByLabel('IDNO').fill(`10099${String(n).padStart(8, '0')}`)
  await form.getByLabel('E-mail de contact').fill(`office-${n}@e2e.md`)
  await form.getByLabel('Telefon').fill('+373 22 999 000')
  await form.getByTestId('save-partner').click()
  await page.waitForURL(/\/staff\/partners\/[0-9a-f-]+$/)
  const partnerId = page.url().split('/').pop()
  await page.getByRole('heading', { name: companyName }).waitFor()
  await page.getByRole('button', { name: 'Locație nouă' }).click()
  const loc = page.getByRole('dialog')
  await loc.getByLabel('Numele locației').fill('Chișinău E2E')
  await loc.getByLabel('Adresa').fill('str. Testului 1')
  await loc.getByLabel('Orașul').fill('Chișinău')
  await loc.getByTestId('save-location').click()
  await page.getByTestId('location-card').filter({ hasText: 'str. Testului 1' }).waitFor()
  await run.shot('company')
  run.log('company', companyName, partnerId)

  run.section('C. An operator for the company; its 2FA is reset by the Admin (with a reason)')
  const opEmail = `op-adm-${n}@e2e.md`
  const opPassword = `Op!Adm${n}xx`
  await page.getByRole('tab', { name: /Utilizatori/ }).click()
  await page.getByRole('button', { name: 'Utilizator nou' }).click()
  const staff = page.getByRole('dialog')
  await staff.getByRole('textbox', { name: /Prenume/ }).fill('Irina')
  await staff.getByRole('textbox', { name: /^Nume/ }).fill('Operator')
  await staff.getByRole('textbox', { name: /E-mail/ }).fill(opEmail)
  await staff.getByLabel(/Parola inițială/).fill(opPassword)
  await staff.getByTestId('create-staff').click()
  await staff.waitFor({ state: 'detached' })
  run.log('operator created', opEmail)

  // The operator signs in once (forced 2FA setup, through the API).
  const first = await api('POST', '/api/identity/auth/login', { body: { email: opEmail, password: opPassword } })
  if (!first.twoFactorSetupRequired) throw new Error('the operator should have to set up 2FA')
  await api('POST', '/api/identity/auth/login/2fa/setup', { body: { twoFactorToken: first.twoFactorToken, code: totp(first.twoFactorSetup.secret) } })
  run.log('operator set up 2FA')

  await page.goto(`${URL}/staff/users?partner=${partnerId}`)
  const row = page.getByTestId('user-row').filter({ hasText: opEmail })
  await row.getByText('2FA', { exact: true }).waitFor()
  await row.getByRole('button', { name: 'Resetează 2FA' }).click()
  await run.shot('reset-2fa')
  await confirmDialog('Telefon pierdut (e2e)')
  await row.getByText('2FA', { exact: true }).waitFor({ state: 'detached' })
  const again = await api('POST', '/api/identity/auth/login', { body: { email: opEmail, password: opPassword } })
  if (!again.twoFactorSetupRequired) throw new Error('after the reset the operator must set up 2FA again')
  run.log('2FA reset: the operator has to set it up again at the next sign-in')

  run.section('D. Blacklist a demo client (and take it off)')
  await page.goto(`${URL}/staff/users?tab=blacklist`)
  await page.getByLabel('Caută clientul (e-mail, nume, IDNP)').fill('demo.rentcar.md')
  await page.keyboard.press('Enter')
  const candidate = page.getByTestId('blacklist-candidate').first()
  await candidate.waitFor()
  const clientEmail = (await candidate.locator('p').nth(1).textContent()).trim()
  await candidate.getByRole('button', { name: 'Pune în lista neagră' }).click()
  await confirmDialog('Daune neplătite (e2e)')
  const listed = page.getByTestId('blacklisted').filter({ hasText: clientEmail })
  await listed.getByText('Daune neplătite (e2e)').waitFor()
  await run.shot('blacklist')
  await listed.getByRole('button', { name: 'Scoate din lista neagră' }).click()
  await confirmDialog()
  await listed.waitFor({ state: 'detached' })
  run.log('blacklisted and removed again:', clientEmail)

  run.section('E. Maintenance plan of a demo company edited through the company selector (then restored)')
  await chooseScope(DEMO_PARTNER)
  await page.goto(`${URL}/staff/maintenance?tab=plans`)
  const plan = page.getByTestId('plan').first()
  await plan.waitFor()
  const demoPartner = (await api('GET', `/api/partners?Text=${encodeURIComponent('AutoRent')}`, { token: admin })).items.find((p) => p.name === DEMO_PARTNER)
  const before = (await api('GET', `/api/maintenance/plans?partnerId=${demoPartner.id}`, { token: admin }))[0]
  await plan.getByTestId('edit-plan').click()
  const planForm = page.getByRole('dialog')
  const km = planForm.getByTestId('plan-task').first().getByLabel('La câți km')
  const newKm = (before.tasks[0].intervalKm ?? 15000) + 1000
  await km.fill(String(newKm))
  await run.shot('plan-edit')
  await planForm.getByTestId('save-plan').click()
  await planForm.waitFor({ state: 'detached' })
  await plan.getByText(newKm.toLocaleString('ro-RO'), { exact: false }).waitFor()
  const after = (await api('GET', `/api/maintenance/plans?partnerId=${demoPartner.id}`, { token: admin })).find((p) => p.id === before.id)
  if (after.tasks[0].intervalKm !== newKm) throw new Error('the plan was not saved')
  await api('PUT', `/api/maintenance/plans/${before.id}`, {
    token: admin,
    body: { name: before.name, vehicleId: before.vehicleId, make: before.make, model: before.model, vehicleClass: before.vehicleClass, tasks: before.tasks.map((t) => ({ ...t, parts: null })), startsOn: before.startsOn, isActive: before.isActive },
  })
  run.log('plan', before.name, `first task every ${before.tasks[0].intervalKm} -> ${newKm} km (restored)`)

  run.section('F. Global report, Excel export, projections rebuilt')
  await chooseScope('Toate firmele')
  if (await page.evaluate(() => localStorage.getItem('rentcar.staffPartner'))) throw new Error('the company choice was not cleared')
  await page.goto(`${URL}/staff/reports`)
  await page.getByRole('button', { name: 'Afișează' }).click()
  await page.getByTestId('report-document').waitFor({ timeout: 30000 })
  const download = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Excel' }).click()
  const file = await download
  if (!file.suggestedFilename().endsWith('.xlsx')) throw new Error(`unexpected export ${file.suggestedFilename()}`)
  run.log('report exported:', file.suggestedFilename())
  await page.getByTestId('rebuild').click()
  await confirmDialog()
  await page.getByTestId('rebuilt').waitFor({ timeout: 60000 })
  await run.shot('reports')
  run.log((await page.getByTestId('rebuilt').textContent()).trim())

  run.section('G. System: resend a notification, outbox, health and jobs, audit, GDPR, settings')
  await page.goto(`${URL}/staff/system?tab=notifications`)
  const notification = page.getByTestId('notification-row').first()
  await notification.waitFor()
  await notification.getByTestId('resend').click()
  await page.getByText('Notificarea a fost pusă din nou în coadă.').waitFor()
  await run.shot('notifications')
  run.log('notification resent')
  await page.getByRole('tab', { name: 'Outbox' }).click()
  await page.getByTestId('outbox-module').first().waitFor()
  run.log('outbox modules:', await page.getByTestId('outbox-module').count())
  await run.shot('outbox')
  await page.getByRole('tab', { name: 'Stare și joburi' }).click()
  await page.getByTestId('health-status').waitFor()
  await page.getByTestId('job-row').first().waitFor()
  run.log('health:', (await page.getByTestId('health-status').textContent()).trim(), '| jobs:', await page.getByTestId('job-row').count())
  await run.shot('health')
  await page.getByRole('tab', { name: 'Audit' }).click()
  const resetEntry = page.getByTestId('audit-row').filter({ hasText: 'ResetTwoFactor' }).first()
  await resetEntry.getByText(/Telefon pierdut \(e2e\)/).waitFor()
  if (await page.getByTestId('audit-row').filter({ hasText: opPassword }).count()) throw new Error('a password reached the audit journal')
  await run.shot('audit')
  run.log('audit: the 2FA reset is in the journal with its reason; no password in it')
  await page.getByRole('tab', { name: 'Cereri GDPR' }).click()
  await page.waitForTimeout(800)
  await run.shot('privacy')
  await page.getByRole('tab', { name: 'Consimțăminte și setări' }).click()
  await page.getByTestId('consents').waitFor()
  await run.shot('settings')

  run.section('H. Work as the new company')
  await page.goto(`${URL}/staff/partners/${partnerId}`)
  await page.getByTestId('act-as-partner').click()
  await page.waitForURL(/\/staff\/bookings$/)
  await page.getByRole('heading', { name: 'Rezervări' }).waitFor()
  const scoped = await page.evaluate(() => localStorage.getItem('rentcar.staffPartner'))
  if (scoped !== partnerId) throw new Error('the company was not chosen')
  await page.waitForLoadState('networkidle')
  await run.shot('act-as')
  await page.evaluate(() => localStorage.removeItem('rentcar.staffPartner'))
  run.log('working as', companyName)
})
