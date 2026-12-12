import { call, client } from './api'
import type { components } from './api.generated'

export type SignInIssuer = components['schemas']['SignInIssuerResponse']

// The issuers this deployment signs people in with. Nothing, or one, means the plain sign-in.
export async function signInIssuers(): Promise<SignInIssuer[]> {
  return call(client.GET('/api/auth/issuers'))
}
