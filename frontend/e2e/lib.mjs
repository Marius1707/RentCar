// Shared helpers of the browser checks (frontend/e2e/*.flow.mjs): they drive the real frontend (Vite, :5173) against the
// running API (:5144) and the demo data, in an installed Edge / Chrome (playwright-core, no browser download).
import { chromium } from 'playwright-core'
import { createHmac } from 'node:crypto'
import { execFileSync } from 'node:child_process'
import { existsSync, mkdirSync, readdirSync, readFileSync, statSync } from 'node:fs'
import { homedir } from 'node:os'
import { join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'

const here = fileURLToPath(new URL('.', import.meta.url))
export const REPO = resolve(here, '..', '..')
export const BASE = process.env.E2E_BASE_URL ?? 'http://localhost:5173'
export const MAIL_DIR = join(REPO, 'src', 'RentCar.Api', 'App_Data', 'mail')
export const DEMO_PASSWORD = 'Demo!Rent2026' // public demo password of the Development seed (README.md)

/** E2E_BROWSER, or the first installed Edge / Chrome. */
function browserPath() {
  const candidates = [
    process.env.E2E_BROWSER,
    'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
    'C:/Program Files/Google/Chrome/Application/chrome.exe',
    '/usr/bin/google-chrome',
    '/usr/bin/microsoft-edge',
    '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  ].filter(Boolean)
  const found = candidates.find((p) => existsSync(p))
  if (!found) throw new Error('No Edge / Chrome found: set E2E_BROWSER to a Chromium-based browser executable.')
  return found
}

/** One run: browser page, numbered screenshots in e2e/out/<name>/, the list of problems (page errors, failed steps). */
/** Starts the browser for the flow `name` (screenshots in e2e/out/<name>); `viewport` defaults to a laptop screen. */
export async function startRun(name, { viewport = { width: 1366, height: 900 } } = {}) {
  const shots = join(here, 'out', name)
  mkdirSync(shots, { recursive: true })
  const browser = await chromium.launch({ executablePath: browserPath(), headless: process.env.E2E_HEADED !== '1' })
  const context = await browser.newContext({ viewport, locale: 'ro-RO', timezoneId: 'Europe/Chisinau', acceptDownloads: true })
  const page = await context.newPage()
  const errors = []
  page.on('pageerror', (e) => errors.push(`pageerror: ${e.message}`))
  page.on('console', (m) => {
    // expected: the API answers 4xx in the flows that test them, SignalR negotiation retries
    if (m.type() === 'error' && !/WebSocket|negotiat|signalr|status of 4\d\d/i.test(m.text())) errors.push(`console: ${m.text()}`)
  })
  let step = 0
  const run = {
    page,
    context,
    errors,
    log: (...a) => console.log('  •', ...a),
    section: (title) => console.log(title),
    async shot(label) {
      const file = join(shots, `${String(++step).padStart(2, '0')}-${label}.png`)
      await page.screenshot({ path: file })
    },
    /** Runs the flow; on failure saves a screenshot, closes the browser and exits 1. */
    async finish(flow) {
      try {
        await flow()
      } catch (e) {
        errors.push(`FAILED: ${String(e.message).split('\n')[0]}`)
        await run.shot('failure').catch(() => {})
      } finally {
        await browser.close()
      }
      if (errors.length) {
        console.log('\nProblems:')
        for (const e of errors) console.log('  !', e)
        console.log(`Screenshots: ${shots}`)
        process.exit(1)
      }
      console.log(`\n${name.toUpperCase()} FLOW PASSED (screenshots: ${shots})`)
    },
  }
  return run
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

/** The OTP code e-mailed to `email` after `since` (Development writes the e-mails as .eml files). */
export async function otpFromMail(email, since) {
  for (let i = 0; i < 60; i++) {
    const files = existsSync(MAIL_DIR) ? readdirSync(MAIL_DIR).map((f) => join(MAIL_DIR, f)).filter((f) => statSync(f).mtimeMs >= since) : []
    for (const f of files.sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs)) {
      const text = readFileSync(f, 'utf8')
      if (text.includes(`To: ${email}`) && text.includes('X-RentCar-Topic: Otp')) {
        const body = text.split(/\r?\n\r?\n/).slice(1).join('\n')
        const code = /\b(\d{6})\b/.exec(body.replace(/[A-Z]+-\d{4}-\d+/g, ''))?.[1] // skip document numbers (CTR-2026-000151)
        if (code) return code
      }
    }
    await sleep(250)
  }
  throw new Error(`OTP e-mail to ${email} not found`)
}

/** Types a 6-digit code into the PinInput of the open dialog (or the page). */
export async function typeCode(page, code, scope = page.getByRole('dialog')) {
  await scope.locator('input').first().click()
  await page.keyboard.type(code, { delay: 30 })
}

function base32(secret) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'
  let bits = ''
  for (const c of secret.replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0')
  const bytes = []
  for (let i = 0; i + 8 <= bits.length; i += 8) bytes.push(parseInt(bits.slice(i, i + 8), 2))
  return Buffer.from(bytes)
}

/** RFC 6238 code (SHA-1, 30 s, 6 digits) of a Base32 secret, for the time step `offset` steps from now. */
export function totp(secret, offset = 0) {
  const step = Math.floor(Date.now() / 30000) + offset
  const counter = Buffer.alloc(8)
  counter.writeBigUInt64BE(BigInt(step))
  const hmac = createHmac('sha1', base32(secret)).update(counter).digest()
  const o = hmac[hmac.length - 1] & 0x0f
  return String(((hmac.readUInt32BE(o) & 0x7fffffff) % 1_000_000)).padStart(6, '0')
}

/** A value from the API's User Secrets (never printed). */
export function userSecret(key) {
  const dotnet = process.env.RENTCAR_DOTNET ?? [join(homedir(), '.dotnet', process.platform === 'win32' ? 'dotnet.exe' : 'dotnet')].find(existsSync) ?? 'dotnet'
  const out = execFileSync(dotnet, ['user-secrets', 'list', '--project', join(REPO, 'src', 'RentCar.Api')], { encoding: 'utf8' })
  const line = out.split(/\r?\n/).find((l) => l.startsWith(`${key} = `))
  if (!line) throw new Error(`User secret ${key} is not set`)
  return line.slice(key.length + 3).trim()
}

/** JSON call to the API through the Vite proxy; throws with the ProblemDetails on failure. */
export async function api(method, path, { token, body } = {}) {
  const response = await fetch(`${BASE}${path}`, {
    method,
    headers: { 'Content-Type': 'application/json', ...(token ? { Authorization: `Bearer ${token}` } : {}) },
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await response.text()
  const data = text ? JSON.parse(text) : null
  if (!response.ok) throw new Error(`${method} ${path} → ${response.status} ${data?.title ?? ''} ${data?.detail ?? ''}`)
  return data
}

/** Signs a staff user in through the API (password + TOTP; a code already used in this 30 s step is retried with the next). */
export async function apiLogin(email, password, secret) {
  const first = await api('POST', '/api/identity/auth/login', { body: { email, password } })
  if (first.accessToken) return first.accessToken
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      return (await api('POST', '/api/identity/auth/login/2fa', { body: { twoFactorToken: first.twoFactorToken, code: totp(secret) } })).accessToken
    } catch (e) {
      if (attempt === 2) throw e
      await sleep((31 - (Math.floor(Date.now() / 1000) % 30)) * 1000)
    }
  }
}

/** Waits until `probe()` returns something truthy (async), polling. */
export async function until(probe, what, seconds = 30) {
  for (let i = 0; i < seconds * 2; i++) {
    const value = await probe().catch(() => null)
    if (value) return value
    await sleep(500)
  }
  throw new Error(`timeout: ${what}`)
}

/** A small valid JPEG (8×8 grey) for photo uploads. */
export const SAMPLE_JPEG = Buffer.from(
  '/9j/4AAQSkZJRgABAQEASABIAAD/2wBDAP//////////////////////////////////////////////////////////////////////////////////////wgALCAAIAAgBAREA/8QAFAABAAAAAAAAAAAAAAAAAAAAA//aAAgBAQAAAAE//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABBQJ//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQAGPwJ//8QAFBABAAAAAAAAAAAAAAAAAAAAAP/aAAgBAQABPyF//9oACAEBAAAAEH//xAAUEAEAAAAAAAAAAAAAAAAAAAAA/9oACAEBAAE/EH//2Q==',
  'base64',
)
