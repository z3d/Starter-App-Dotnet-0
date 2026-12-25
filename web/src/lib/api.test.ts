import { afterEach, describe, expect, it, vi } from 'vitest'

// The provider's redirects are stood in for; the client's own behaviour is what is tested.
const signInAgain = vi.fn()
const stepUp = vi.fn(() => true)
const signOut = vi.fn(async () => {})
vi.mock('./auth', async (importOriginal) => ({
  ...(await importOriginal<typeof import('./auth')>()),
  signInAgain,
  stepUp,
  signOut,
}))
const { ApiError, call, client } = await import('./api')
type ApiError = InstanceType<typeof ApiError>
const { browser, csrfToken, setCsrfToken, setShownTo } = await import('./auth')

// A signed-in tab: the session cookie is the browser's; the tab holds only the CSRF token.
function signIn(csrf = 'csrf-123') {
  setCsrfToken(csrf)
}

function jsonResponse(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json', ...headers },
  })
}

// The request openapi-fetch hands to fetch.
const sent = (mock: { mock: { calls: unknown[][] } }, i = 0) => mock.mock.calls[i]![0] as Request

describe('API client', () => {
  afterEach(() => {
    vi.restoreAllMocks()
    signInAgain.mockClear()
    stepUp.mockClear()
    signOut.mockClear()
    setCsrfToken(null)
    setShownTo(null)
    window.sessionStorage.clear()
  })

  it('sends no token, and the CSRF token only on a change', async () => {
    signIn()
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async () => jsonResponse(200, []))
    await call(client.GET('/api/v1/customers'))
    expect(sent(fetchMock).headers.get('Authorization')).toBeNull()
    expect(sent(fetchMock).headers.get('X-CSRF-Token')).toBeNull()

    await call(client.POST('/api/v1/customers', { body: { name: 'x', email: 'x@example.test' } }))
    expect(sent(fetchMock, 1).headers.get('Authorization')).toBeNull()
    expect(sent(fetchMock, 1).headers.get('X-CSRF-Token')).toBe('csrf-123')
  })

  it('signs out through the API when the session ended for being idle, naming why', async () => {
    signIn()
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      jsonResponse(401, { title: 'Unauthorized' }, { 'X-Session-Ended': 'idle' }),
    )
    await expect(call(client.GET('/api/v1/customers'))).rejects.toBeInstanceOf(ApiError)
    expect(signOut).toHaveBeenCalledWith('idle')
    expect(signInAgain).not.toHaveBeenCalled()
  })

  it("treats the session probe's 401 as an answer, not a lost session", async () => {
    signIn()
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(jsonResponse(401, { title: 'Unauthorized' }))
    await client.GET('/api/auth/session')
    expect(signInAgain).not.toHaveBeenCalled()
  })

  it('signs the person in again when their token is refused', async () => {
    signIn()
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(jsonResponse(401, { title: 'Unauthorized' }))
    await expect(call(client.GET('/api/v1/customers'))).rejects.toBeInstanceOf(ApiError)
    expect(signInAgain).toHaveBeenCalled()
  })

  it('leaves a signed-out 401 alone: the layout route is already sending them to sign in', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(jsonResponse(401, { title: 'Unauthorized' }))
    await expect(call(client.GET('/api/v1/customers'))).rejects.toBeInstanceOf(ApiError)
    expect(signInAgain).not.toHaveBeenCalled()
  })

  it('asks for the second factor when a write is refused with the step-up challenge', async () => {
    signIn()
    const challenge = 'Bearer error="insufficient_user_authentication", acr_values="urn:starterapp:loa:mfa"'
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      jsonResponse(403, { title: 'Forbidden' }, { 'WWW-Authenticate': challenge }),
    )
    await expect(
      call(client.POST('/api/v1/customers', { body: { name: 'x', email: 'x@example.test' } })),
    ).rejects.toBeInstanceOf(ApiError)
    expect(stepUp).toHaveBeenCalledWith(challenge)
  })

  describe('a change refused with 403', () => {
    const customer = { name: 'x', email: 'x@example.test' }
    const posts = (mock: { mock: { calls: unknown[][] } }) =>
      mock.mock.calls.map(([request]) => request as Request).filter((request) => request.method === 'POST')

    function answering(post: () => Response, session: () => Response) {
      return vi
        .spyOn(globalThis, 'fetch')
        .mockImplementation(async (request) =>
          typeof request === 'string' || !(request instanceof Request) ? session() : post(),
        )
    }

    it('is sent once more with the CSRF token another tab left the session with', async () => {
      signIn('csrf-old')
      const answers = [jsonResponse(403, { title: 'Forbidden' }), jsonResponse(201, { id: 'c1' })]
      const fetchMock = answering(
        () => answers.shift()!,
        () => jsonResponse(200, { csrfToken: 'csrf-new' }),
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).resolves.toEqual({ id: 'c1' })
      expect(posts(fetchMock).map((request) => request.headers.get('X-CSRF-Token'))).toEqual(['csrf-old', 'csrf-new'])
      expect(await posts(fetchMock)[1]!.json()).toEqual(customer)
      expect(stepUp).not.toHaveBeenCalled()
    })

    it.each([
      ['somebody else', { subject: 'erik', tenantId: 'shop' }],
      ['the same person for another organisation', { subject: 'kim', tenantId: 'farm' }],
    ])('is not sent in the name of %s who has signed in since, and the page starts again', async (_, now) => {
      signIn('csrf-old')
      setShownTo('shop/kim')
      const fetchMock = answering(
        () => jsonResponse(403, { title: 'Forbidden' }),
        () => jsonResponse(200, { csrfToken: 'csrf-theirs', ...now }),
      )
      const go = vi.spyOn(browser, 'go').mockImplementation(() => {})
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(posts(fetchMock)).toHaveLength(1)
      expect(csrfToken()).toBe('csrf-old')
      expect(go).toHaveBeenCalledWith('/')
    })

    it('is not sent a third time', async () => {
      signIn('csrf-old')
      const fetchMock = answering(
        () => jsonResponse(403, { title: 'Forbidden' }),
        () => jsonResponse(200, { csrfToken: 'csrf-new' }),
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(posts(fetchMock)).toHaveLength(2)
    })

    it('is not sent again when the CSRF token has not changed', async () => {
      signIn('csrf-old')
      const fetchMock = answering(
        () => jsonResponse(403, { title: 'Forbidden' }),
        () => jsonResponse(200, { csrfToken: 'csrf-old' }),
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(posts(fetchMock)).toHaveLength(1)
    })

    it('is left to the step-up when the API asks for a second factor', async () => {
      signIn('csrf-old')
      const fetchMock = answering(
        () =>
          jsonResponse(
            403,
            { title: 'Forbidden' },
            { 'WWW-Authenticate': 'Bearer error="insufficient_user_authentication", acr_values="mfa"' },
          ),
        () => jsonResponse(200, { csrfToken: 'csrf-new' }),
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(fetchMock).toHaveBeenCalledTimes(1)
      expect(stepUp).toHaveBeenCalledTimes(1)
    })

    it('signs the person in again when the session has ended', async () => {
      signIn('csrf-old')
      const fetchMock = answering(
        () => jsonResponse(403, { title: 'Forbidden' }),
        () => jsonResponse(401, { title: 'Unauthorized' }),
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(posts(fetchMock)).toHaveLength(1)
      expect(signInAgain).toHaveBeenCalledTimes(1)
    })

    it('is not sent again when the session cannot be read', async () => {
      signIn('csrf-old')
      const fetchMock = answering(
        () => jsonResponse(403, { title: 'Forbidden' }),
        () => {
          throw new Error('offline')
        },
      )
      await expect(call(client.POST('/api/v1/customers', { body: customer }))).rejects.toMatchObject({ status: 403 })
      expect(posts(fetchMock)).toHaveLength(1)
    })

    it('does not touch a read', async () => {
      signIn('csrf-old')
      const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(jsonResponse(403, { title: 'Forbidden' }))
      await expect(call(client.GET('/api/v1/customers'))).rejects.toMatchObject({ status: 403 })
      expect(fetchMock).toHaveBeenCalledTimes(1)
    })
  })

  it('sends JSON, a correlation id, and no Authorization or CSRF header when signed out', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(jsonResponse(201, { id: 1, name: 'x' }))

    const result = await call(client.POST('/api/v1/customers', { body: { name: 'x', email: 'x@example.test' } }))

    expect(result).toEqual({ id: 1, name: 'x' })
    const request = sent(fetchMock)
    expect(new URL(request.url).pathname).toBe('/api/v1/customers')
    expect(request.headers.get('X-Correlation-ID')).toMatch(/^[0-9a-f-]{36}$/)
    expect(request.headers.get('Content-Type')).toBe('application/json')
    expect(request.headers.get('Authorization')).toBeNull()
    expect(request.headers.get('X-CSRF-Token')).toBeNull()
    expect(await request.json()).toEqual({ name: 'x', email: 'x@example.test' })
  })

  it('surfaces ProblemDetails as ApiError with the echoed correlation id', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(
      jsonResponse(
        400,
        { title: 'Validation failed', status: 400, errors: { Name: ['Required'] } },
        { 'X-Correlation-ID': 'corr-2' },
      ),
    )

    const error = await call(client.GET('/api/v1/customers')).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    const apiError = error as ApiError
    expect(apiError.status).toBe(400)
    expect(apiError.isValidation).toBe(true)
    expect(apiError.problem?.errors).toEqual({ Name: ['Required'] })
    expect(apiError.correlationId).toBe('corr-2')
    expect(apiError.message).toBe('Required')
  })

  it('returns undefined for 204 responses', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(null, { status: 204 }))
    await expect(call(client.DELETE('/api/v1/products/{id}', { params: { path: { id: 1 } } }))).resolves.toBeUndefined()
  })
})
