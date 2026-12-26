import { ApiError } from './api'
import { NetworkError } from './connection'
import { SentBefore } from './sent-before'

// No clear answer came back, so whatever was asked may have been done. The API answers 503 with a reason only before it has done anything:
// a part of it is turned off, or nobody can be signed in.
export const unclear = (error: unknown) =>
  error instanceof NetworkError ||
  (error instanceof ApiError && error.status >= 500 && !(error.status === 503 && !!error.problem?.detail))

// A refusal in words that say what to do. A status name such as "Conflict" says nothing, and a call with no answer may have been saved.
export function refusalText(error: unknown): string {
  if (unclear(error))
    return 'No clear answer came back, so it may or may not have been saved. Look for it before you send it again.'
  if (error instanceof ApiError && error.status === 503) return error.message
  if (error instanceof SentBefore) return error.message
  if (!(error instanceof ApiError)) return 'Something went wrong on this page. Nothing you typed is lost.'
  if (error.problem?.detail || error.isValidation) return error.message
  if (error.status === 403) return 'Your sign-in does not let you do this.'
  if (error.status === 404) return 'It is no longer there. Somebody may have removed it.'
  if (error.status === 409)
    return 'It was refused because it clashes with something already recorded. Nothing was saved.'
  return `It was refused, and nothing was saved. The service gave no reason (${error.status}).`
}

export const notAllowed = (error: unknown) =>
  error instanceof ApiError && (error.status === 401 || error.status === 403)
