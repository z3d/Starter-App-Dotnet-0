import { expect, it } from 'vitest'
import { ApiError } from './api'
import { NetworkError } from './connection'
import { refusalText } from './refusal'

it('says why the API refused before doing anything, and that it is unclear when no reason came back', () => {
  const off = { title: 'Service Unavailable', detail: 'Refunds are turned off.' }
  expect(refusalText(new ApiError(503, off, null))).toBe('Refunds are turned off.')
  for (const unclear of [
    new ApiError(503, undefined, null),
    new ApiError(500, { detail: 'x' }, null),
    new NetworkError('offline'),
  ])
    expect(refusalText(unclear)).toMatch(/may or may not have been saved/)
})
