import { client } from './api'
import type { components } from './api.generated'

export type SignInIssuer = components['schemas']['SignInIssuerResponse']

// The issuers this deployment signs people in with. Nothing, or one, means the plain sign-in.
export async function signInIssuers(): Promise<SignInIssuer[]> {
  try {
    const { data, response } = await client.GET('/api/auth/issuers')
    return response.ok && data ? data : []
  } catch {
    return []
  }
}
