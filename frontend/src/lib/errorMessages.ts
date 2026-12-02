import type { TFunction } from 'i18next'
import { isApiError } from '../api/errors'

export interface ErrorText {
  title: string
  message: string
  correlationId: string | null
}

/** The user-facing text of any failure: a generic line per status, plus the backend's detail when it is specific. */
export function describeError(error: unknown, t: TFunction): ErrorText {
  if (!isApiError(error)) {
    return { title: t('errors.title'), message: error instanceof Error ? error.message : String(error), correlationId: null }
  }

  const detail = error.detail && error.detail !== error.code ? error.detail : null
  let message: string
  switch (error.status) {
    case 0:
      message = t('errors.network')
      break
    case 400:
      message = detail ?? t('errors.validation')
      break
    case 401:
      message = t('errors.unauthorized')
      break
    case 403:
      message = t('errors.forbidden')
      break
    case 404:
      message = detail ?? t('errors.notFound')
      break
    case 409:
      message = detail ?? t('errors.conflict')
      break
    case 429:
      message = error.retryAfterSeconds != null ? t('errors.rateLimited', { seconds: error.retryAfterSeconds }) : t('errors.rateLimitedNoTime')
      break
    default:
      message = error.status >= 500 ? t('errors.server') : detail ?? t('errors.title')
  }

  // Validation errors per field that the form could not show: list them
  const fields = Object.values(error.fieldErrors).flat()
  if (error.status === 400 && fields.length && !detail) message = fields.slice(0, 3).join(' ')

  return { title: t('errors.title'), message, correlationId: error.correlationId }
}
