// Browser check of the client portal (frontend step 1) on the demo data: search → configurator → sign in → card payment →
// cancellation with the penalty shown → contract signed with OTP → extension estimate → inspection confirmed with OTP →
// invoices → profile (data export) → live notifications → dark theme, Russian, mobile → sign out.
// Needs the API (:5144, demo seed) and the frontend (npm run dev). Changes the demo client's data (see README).
//   npm run e2e:client
import { BASE, DEMO_PASSWORD, otpFromMail, startRun, typeCode } from './lib.mjs'

const EMAIL = process.env.E2E_CLIENT ?? 'maria.popa@demo.rentcar.md'
const PASSWORD = DEMO_PASSWORD
const run = await startRun('client')
const { page } = run

await run.finish(async () => {
  console.log('A. Public search')
  await page.goto(BASE)
  await page.getByRole('heading', { name: 'Închiriază o mașină în câteva minute' }).waitFor()
  await page.getByLabel('Locația de ridicare').first().click()
  await page.getByRole('option', { name: /Chișinău — oricare/ }).click()
  await page.getByRole('button', { name: 'Caută' }).click()
  await page.getByText(/mașini disponibile/).waitFor({ timeout: 20000 })
  const count = await page.getByRole('article').count()
  run.log('vehicles found:', count)
  if (count === 0) throw new Error('no vehicles in the search')
  await run.shot('search-results')

  console.log('B. Vehicle page + live quote')
  await page.getByRole('article').first().getByRole('link', { name: 'Alege' }).click()
  const total = page.getByTestId('quote-total')
  await total.waitFor()
  const before = await total.textContent()
  const gps = page.getByRole('checkbox', { name: 'GPS' })
  if (await gps.count()) {
    await gps.check()
    await page.waitForFunction((b) => document.querySelector('[data-testid="quote-total"]')?.textContent !== b, before, { timeout: 10000 })
  }
  run.log('quote', before, '→', await total.textContent())
  await run.shot('vehicle-configurator')

  console.log('C. Sign in from the vehicle page, back to it')
  await page.getByRole('button', { name: 'Autentifică-te pentru a rezerva' }).click()
  await page.getByLabel('E-mail').fill(EMAIL)
  await page.getByLabel('Parola').fill(PASSWORD)
  await page.getByRole('button', { name: 'Intră în cont' }).click()
  await page.waitForURL(/\/vehicles\//)
  await page.getByTestId('quote-total').waitFor()
  run.log('back on', page.url())

  console.log('D. Book → checkout with the 15-minute timer → card payment')
  await page.getByRole('button', { name: 'Rezervă și plătește' }).click()
  await page.waitForURL(/\/pay$/, { timeout: 20000 })
  await page.getByTestId('hold-countdown').waitFor()
  run.log('countdown', await page.getByTestId('hold-countdown').textContent())
  await page.getByText('4242 4242 4242 4242').click()
  await page.getByLabel('Expiră (LL/AA)').fill('1229')
  await page.getByLabel('CVC').fill('123')
  await page.getByLabel('Numele de pe card').fill('MARIA POPA')
  await run.shot('checkout')
  await page.getByRole('button', { name: /^Plătește/ }).click()
  await page.waitForURL(/\/bookings\/[^/]+$/, { timeout: 20000 })
  await page.getByText('Așteaptă confirmarea').first().waitFor()
  const newBooking = page.url().split('/').pop()
  run.log('booking', newBooking, 'PendingConfirmation')
  await page.getByText('Plată · Card').waitFor({ timeout: 15000 })
  await run.shot('booking-paid')

  console.log('E. Cancel with the penalty shown first')
  await page.getByRole('button', { name: 'Anulează rezervarea' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByText(/Anularea e gratuită|Penalizare/).waitFor()
  run.log('preview:', (await dialog.getByText(/Anularea e gratuită|Penalizare/).first().textContent()).trim())
  await run.shot('cancel-preview')
  await dialog.getByLabel('Motivul anulării').fill('Verificare frontend')
  await dialog.getByRole('button', { name: 'Da, anulează' }).click()
  await page.getByText('Anulată').first().waitFor()
  run.log('cancelled')

  // ids of existing bookings through the API, with the token of the signed-in session
  const token = await page.evaluate(() => JSON.parse(localStorage.getItem('rentcar.session')).accessToken)
  const auth = { Authorization: `Bearer ${token}` }
  const mine = await (await page.request.get(`${BASE}/api/booking/my-bookings`, { headers: auth })).json()

  console.log('F. My bookings')
  await page.goto(`${BASE}/bookings`)
  await page.getByRole('tab', { name: /În curs și viitoare/ }).waitFor()
  await page.waitForTimeout(800)
  await run.shot('my-bookings')

  console.log('G. Contract: view, OTP signature, versions')
  let signed = false
  for (const b of mine.filter((x) => x.status === 'Confirmed')) {
    const c = await page.request.get(`${BASE}/api/contracts/bookings/${b.id}`, { headers: auth })
    if (!c.ok()) continue
    const contract = await c.json()
    if (!contract.missingSignatures.includes('Otp')) continue
    await page.goto(`${BASE}/bookings/${b.id}/contract`)
    await page.getByRole('button', { name: 'Semnează cu cod OTP' }).click()
    const since = Date.now() - 1000
    await page.getByRole('dialog').getByRole('button', { name: 'Trimite codul' }).click()
    await page.getByRole('dialog').getByText(/Am trimis codul/).waitFor()
    const code = await otpFromMail(EMAIL, since)
    run.log('OTP from the .eml:', code)
    await typeCode(page, code)
    await page.getByRole('dialog').getByRole('button', { name: 'Confirmă' }).click()
    await page.getByText(/cod OTP,/).first().waitFor({ timeout: 15000 })
    run.log('contract', contract.number, 'signed with OTP')
    signed = true
    await run.shot('contract-signed')
    break
  }
  if (!signed) {
    const b = mine.find((x) => ['Active', 'Completed'].includes(x.status))
    await page.goto(`${BASE}/bookings/${b.id}/contract`)
    await page.getByText('Semnături').waitFor()
    run.log('no contract waiting for OTP; viewed', b.id)
    await run.shot('contract')
  }
  const pdfDownload = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Descarcă PDF' }).click()
  run.log('contract PDF:', (await pdfDownload).suggestedFilename())

  console.log('H. Active booking: extension estimate')
  const active = mine.find((x) => x.status === 'Active')
  if (active) {
    await page.goto(`${BASE}/bookings/${active.id}`)
    await page.getByRole('button', { name: 'Prelungește' }).click()
    await page.getByRole('dialog').getByText(/Estimare pentru perioada în plus/).waitFor({ timeout: 15000 })
    run.log((await page.getByRole('dialog').getByText(/Estimare/).textContent()).trim())
    await run.shot('extend-estimate')
    await page.getByRole('dialog').getByRole('button', { name: 'Renunță' }).click()
  }

  console.log('I. Inspection report: sketch, damages, OTP confirmation')
  let inspection = null
  for (const b of mine.filter((x) => x.status === 'Completed').slice(0, 25)) {
    const list = await (await page.request.get(`${BASE}/api/inspections?bookingId=${b.id}`, { headers: auth })).json()
    const withDamage = list.find((i) => i.kind === 'Return' && i.damageCount > 0)
    inspection = withDamage ?? inspection ?? list.find((i) => i.kind === 'Return')
    if (withDamage) break
  }
  if (inspection) {
    await page.goto(`${BASE}/inspections/${inspection.id}`)
    await page.getByText('Schița mașinii').waitFor()
    if (inspection.damageCount > 0) {
      const zone = inspection.damages[0].zone
      const names = { Front: 'Față', Rear: 'Spate', Left: 'Stânga', Right: 'Dreapta', Roof: 'Plafon', Interior: 'Interior' }
      await page.getByRole('button', { name: new RegExp(`^${names[zone]}:`) }).click()
      await page.getByText(`Daune în zona ${names[zone]}`).waitFor()
    }
    run.log('inspection', inspection.id, 'damages', inspection.damageCount, 'status', inspection.status)
    await run.shot('inspection')
    if (inspection.status === 'Completed') {
      await page.getByRole('button', { name: 'Confirm raportul' }).click()
      const since = Date.now() - 1000
      await page.getByRole('dialog').getByRole('button', { name: 'Trimite codul' }).click()
      await page.getByRole('dialog').getByText(/Am trimis codul/).waitFor()
      await typeCode(page, await otpFromMail(EMAIL, since))
      await page.getByRole('dialog').getByRole('button', { name: 'Confirmă' }).click()
      await page.getByText(/Confirmat de/).first().waitFor({ timeout: 15000 })
      run.log('inspection confirmed with OTP')
    }
  } else run.log('no return inspection found')

  console.log('J. Invoices')
  await page.goto(`${BASE}/invoices`)
  await page.getByRole('columnheader', { name: 'Număr' }).waitFor()
  run.log('invoices rows:', await page.getByRole('row').count() - 1)
  const invoicePdf = page.waitForEvent('download')
  await page.getByRole('button', { name: /^PDF / }).first().click()
  run.log('invoice PDF:', (await invoicePdf).suggestedFilename())
  await run.shot('invoices')

  console.log('K. Profile tabs')
  await page.goto(`${BASE}/profile`)
  await page.getByText('Verificarea documentelor').first().waitFor()
  await run.shot('profile-personal')
  await page.getByRole('tab', { name: 'Fidelitate' }).click()
  run.log('loyalty points', await page.getByTestId('loyalty-points').textContent())
  await run.shot('profile-loyalty')
  await page.getByRole('tab', { name: 'Limbă și notificări' }).click()
  await page.getByText('Preferințe de notificare').waitFor()
  await page.getByRole('row').nth(2).waitFor()
  await run.shot('profile-preferences')
  await page.getByRole('tab', { name: 'Securitate' }).click()
  await page.getByText('Verificare în doi pași (2FA)').waitFor()
  await page.getByRole('tab', { name: 'Datele mele' }).click()
  await page.getByText('Consimțăminte').waitFor()
  const zip = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Descarcă datele mele' }).click()
  run.log('data export:', (await zip).suggestedFilename())
  await run.shot('profile-privacy')

  console.log('L. Notifications bell')
  await page.getByRole('button', { name: /^Notificări/ }).click()
  await page.getByText('Marchează toate ca citite').waitFor()
  await page.waitForTimeout(1200)
  run.log('live (SignalR):', await page.getByLabel('În timp real').count() > 0)
  await run.shot('notifications')
  await page.keyboard.press('Escape')

  console.log('M. Dark theme, Russian, mobile')
  await page.getByRole('button', { name: 'Temă' }).click()
  await page.goto(`${BASE}/bookings`)
  await page.waitForTimeout(800)
  await run.shot('dark-bookings')
  await page.getByLabel('Limba').first().click()
  await page.getByRole('option', { name: 'Русский' }).click()
  await page.getByText('Мои бронирования').first().waitFor()
  await run.shot('russian')
  await page.getByLabel('Язык').first().click()
  await page.getByRole('option', { name: 'Română' }).click()
  await page.getByRole('button', { name: 'Тема' }).or(page.getByRole('button', { name: 'Temă' })).click()
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(`${BASE}/`)
  await page.waitForTimeout(800)
  await run.shot('mobile-search')
  await page.getByRole('button', { name: 'Meniu' }).click()
  await page.waitForTimeout(400)
  await run.shot('mobile-menu')

  console.log('N. Sign out')
  await page.setViewportSize({ width: 1366, height: 900 })
  await page.goto(`${BASE}/profile`)
  await page.getByRole('button', { name: 'Maria Popa' }).click()
  await page.getByRole('menuitem', { name: 'Ieșire' }).click()
  await page.goto(`${BASE}/bookings`)
  await page.waitForURL(/\/login$/)
  run.log('protected route → /login after sign out')
})
