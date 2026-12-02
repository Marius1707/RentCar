import dayjs from 'dayjs'
import i18n from 'i18next'

const locale = () => (i18n.language === 'en' ? 'en-GB' : i18n.language === 'ru' ? 'ru-RU' : 'ro-RO')

export function formatMoney(amount: number | null | undefined, currency = 'MDL'): string {
  if (amount == null) return '—'
  return new Intl.NumberFormat(locale(), { style: 'currency', currency, minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(amount)
}

/** Date and time in the browser's time zone (the API sends UTC). */
export function formatDateTime(value: string | null | undefined): string {
  if (!value) return '—'
  return new Intl.DateTimeFormat(locale(), { dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value))
}

export function formatDate(value: string | null | undefined): string {
  if (!value) return '—'
  // date-only values ("2026-12-01") are calendar dates: no time-zone shift
  const date = /^\d{4}-\d{2}-\d{2}$/.test(value) ? new Date(`${value}T12:00:00`) : new Date(value)
  return new Intl.DateTimeFormat(locale(), { dateStyle: 'medium' }).format(date)
}

export function formatTime(value: string | null | undefined): string {
  if (!value) return '—'
  return new Intl.DateTimeFormat(locale(), { timeStyle: 'short' }).format(new Date(value))
}

/** Mantine date pickers work with local "YYYY-MM-DD HH:mm:ss" strings; the API wants UTC ISO with Z. */
export function localToUtcIso(local: string | null | undefined): string | null {
  if (!local) return null
  const parsed = dayjs(local)
  return parsed.isValid() ? parsed.toDate().toISOString().replace(/\.\d{3}Z$/, 'Z') : null
}

export function utcToLocal(utc: string | null | undefined): string | null {
  if (!utc) return null
  return dayjs(utc).format('YYYY-MM-DD HH:mm:ss')
}

/** Next full hour + `hours`, as a local picker value. */
export function localHoursFromNow(hours: number): string {
  return dayjs().add(1, 'hour').startOf('hour').add(hours, 'hour').format('YYYY-MM-DD HH:mm:ss')
}

export function shortId(id: string): string {
  return id.slice(-8).toUpperCase()
}

export function fullName(user: { firstName: string; lastName: string } | null | undefined): string {
  return user ? `${user.firstName} ${user.lastName}`.trim() : ''
}

/** A local picker value at 10:00, `days` days from today (default search interval: tomorrow → +3 days). */
export function localDayAt10(days: number): string {
  return dayjs().add(days, 'day').hour(10).minute(0).second(0).format('YYYY-MM-DD HH:mm:ss')
}
