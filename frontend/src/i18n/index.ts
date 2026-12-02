import i18n from 'i18next'
import { initReactI18next } from 'react-i18next'
import dayjs from 'dayjs'
import 'dayjs/locale/ro'
import 'dayjs/locale/ru'
import 'dayjs/locale/en'
import ro from './ro'
import ru from './ru'
import en from './en'

export const LANGUAGES = [
  { value: 'ro', label: 'Română' },
  { value: 'ru', label: 'Русский' },
  { value: 'en', label: 'English' },
] as const

export type Language = (typeof LANGUAGES)[number]['value']

const STORAGE_KEY = 'rentcar.language'

export function isLanguage(value: string | null | undefined): value is Language {
  return value === 'ro' || value === 'ru' || value === 'en'
}

/** The UI language: saved choice, then Romanian (the platform default). A signed-in user's PreferredLanguage wins (AuthProvider). */
export function initialLanguage(): Language {
  const saved = localStorage.getItem(STORAGE_KEY)
  return isLanguage(saved) ? saved : 'ro'
}

export function setLanguage(language: Language): void {
  localStorage.setItem(STORAGE_KEY, language)
  dayjs.locale(language)
  document.documentElement.lang = language
  void i18n.changeLanguage(language)
}

export function createI18n(language: Language = initialLanguage()) {
  dayjs.locale(language)
  void i18n.use(initReactI18next).init({
    resources: { ro: { translation: ro }, ru: { translation: ru }, en: { translation: en } },
    lng: language,
    fallbackLng: 'ro',
    interpolation: { escapeValue: false },
    returnNull: false,
  })
  return i18n
}
