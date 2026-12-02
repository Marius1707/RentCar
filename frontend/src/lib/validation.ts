import { z } from 'zod'
import type { TFunction } from 'i18next'
import type { FieldValues, Path, UseFormSetError } from 'react-hook-form'
import { isApiError } from '../api/errors'

/** The backend's password policy (Identity/Application/Validators.cs), checked before sending. */
export function passwordSchema(t: TFunction) {
  return z
    .string()
    .min(10, t('validation.passwordLength'))
    .regex(/[A-Z]/, t('validation.passwordUpper'))
    .regex(/[a-z]/, t('validation.passwordLower'))
    .regex(/[0-9]/, t('validation.passwordDigit'))
    .regex(/[^A-Za-z0-9]/, t('validation.passwordSymbol'))
}

/** Puts the server's per-field validation errors on the form; returns true when at least one field matched. */
export function applyServerErrors<T extends FieldValues>(error: unknown, setError: UseFormSetError<T>, fields: readonly string[]): boolean {
  if (!isApiError(error) || error.status !== 400) return false
  let matched = false
  for (const [field, message] of Object.entries(error.fieldMessages())) {
    if (fields.includes(field)) {
      setError(field as Path<T>, { type: 'server', message })
      matched = true
    }
  }
  return matched
}
