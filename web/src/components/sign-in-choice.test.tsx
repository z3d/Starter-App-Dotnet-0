import { fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import * as auth from '@/lib/auth'
import type { SignInIssuer } from '@/lib/sign-in-issuers'
import { SignInChoice } from './sign-in-choice'

const state = vi.hoisted(() => ({ issuers: [] as SignInIssuer[], failing: false }))

vi.mock('@/lib/sign-in-issuers', () => ({
  signInIssuers: () =>
    state.failing ? Promise.reject(new Error('Request failed with 500')) : Promise.resolve(state.issuers),
}))

let go: ReturnType<typeof vi.spyOn>
beforeEach(() => {
  window.sessionStorage.clear()
  state.failing = false
  window.history.replaceState({}, '', '/orders')
  go = vi.spyOn(auth.browser, 'go').mockImplementation(() => {})
})
afterEach(() => vi.restoreAllMocks())

const went = () => new URL(String(go.mock.calls.at(-1)?.[0]), 'https://app.test')

describe('SignInChoice', () => {
  it('signs in straight away, naming no issuer, when there is one way to sign in', async () => {
    state.issuers = [{ name: 'default', displayName: 'default' }]
    render(<SignInChoice />)
    await waitFor(() => expect(go).toHaveBeenCalledTimes(1))
    expect(went().pathname).toBe('/api/auth/login')
    expect(went().searchParams.has('issuer')).toBe(false)
    expect(went().searchParams.get('returnTo')).toBe('/orders')
  })

  it('offers each issuer by its display name when there are several, and signs in with the one picked', async () => {
    state.issuers = [
      { name: 'customers', displayName: 'Customers' },
      { name: 'staff', displayName: 'Staff' },
    ]
    render(<SignInChoice />)
    fireEvent.click(await screen.findByRole('button', { name: 'Staff' }))
    expect(screen.getByRole('button', { name: 'Customers' })).toBeTruthy()
    expect(went().searchParams.get('issuer')).toBe('staff')
    expect(went().searchParams.get('returnTo')).toBe('/orders')
    expect(go).toHaveBeenCalledTimes(1)
  })

  it('says the ways to sign in could not be loaded and starts no sign-in, then signs in once a retry answers', async () => {
    state.failing = true
    state.issuers = [{ name: 'default', displayName: 'default' }]
    render(<SignInChoice />)

    expect(await screen.findByText('The ways to sign in could not be loaded')).toBeInTheDocument()
    expect(go).not.toHaveBeenCalled()

    state.failing = false
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))

    await waitFor(() => expect(go).toHaveBeenCalledTimes(1))
    expect(went().searchParams.has('issuer')).toBe(false)
  })
})
