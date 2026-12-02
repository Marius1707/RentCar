// One shape for every error the API returns (RFC 7807 ProblemDetails, enriched by the backend with correlationId).

export interface ProblemBody {
  type?: string | null
  title?: string | null
  status?: number | null
  detail?: string | null
  instance?: string | null
  correlationId?: string
  traceId?: string
  errors?: Record<string, string[]>
  retryAfterUtc?: string
}

export class ApiError extends Error {
  readonly status: number
  /** Business error code from the backend (ProblemDetails.title), e.g. "Booking.VehicleNotAvailable". */
  readonly code: string | null
  readonly detail: string | null
  readonly fieldErrors: Record<string, string[]>
  readonly correlationId: string | null
  /** Seconds to wait (429: Retry-After header or retryAfterUtc). */
  readonly retryAfterSeconds: number | null

  constructor(status: number, body: ProblemBody | null, correlationId: string | null, retryAfterSeconds: number | null) {
    super(body?.detail ?? body?.title ?? `HTTP ${status}`)
    this.name = 'ApiError'
    this.status = status
    this.code = body?.title ?? null
    this.detail = body?.detail ?? null
    this.fieldErrors = body?.errors ?? {}
    this.correlationId = correlationId
    this.retryAfterSeconds = retryAfterSeconds
  }

  /** Builds the error from a failed response; `body` is the already parsed JSON when the caller has it. */
  static async from(response: Response, body?: unknown): Promise<ApiError> {
    let problem: ProblemBody | null = null
    if (body && typeof body === 'object') {
      problem = body as ProblemBody
    } else {
      try {
        const text = await response.clone().text()
        problem = text ? (JSON.parse(text) as ProblemBody) : null
      } catch {
        problem = null
      }
    }

    const correlationId = problem?.correlationId ?? response.headers.get('X-Correlation-Id')
    let retryAfter: number | null = null
    const header = response.headers.get('Retry-After')
    if (header && /^\d+$/.test(header)) retryAfter = Number(header)
    else if (problem?.retryAfterUtc) retryAfter = Math.max(0, Math.ceil((Date.parse(problem.retryAfterUtc) - Date.now()) / 1000))

    return new ApiError(response.status, problem, correlationId, retryAfter)
  }

  /** First message per field, keys in camelCase as the forms use them ("PickupAt" → "pickupAt"). */
  fieldMessages(): Record<string, string> {
    const result: Record<string, string> = {}
    for (const [key, messages] of Object.entries(this.fieldErrors)) {
      if (!messages.length) continue
      const field = key.replace(/^\$\./, '').replace(/^[A-Z]/, (c) => c.toLowerCase())
      result[field] = messages[0]
    }
    return result
  }
}

export function isApiError(error: unknown): error is ApiError {
  return error instanceof ApiError
}

/** A network failure (backend down, offline) as an ApiError with status 0, so the UI treats every failure the same way. */
export function networkError(cause: unknown): ApiError {
  const error = new ApiError(0, { title: 'Network', detail: cause instanceof Error ? cause.message : String(cause) }, null, null)
  return error
}
