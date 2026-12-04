import { expect, test } from '@playwright/test'
import { deleteProductsNamed, result, signInAtKeycloak, users } from '../lib/fixtures'

// The deployed shape: the API serves the built site and /api on one origin, and sign-in runs through the API,
// so the site knows no identity provider.
test('signing in goes through the identity provider and a write goes to the API on the same origin', async ({
  page,
}) => {
  await page.goto('/')
  // Polled, not waitForURL: the app leaves for the sign-in as the page loads, and a navigation that one replaces fails the wait.
  await expect(page).toHaveURL(/\/realms\/starterapp\/protocol\/openid-connect\/auth/)
  await signInAtKeycloak(page, users.dev)
  await page.waitForURL(/\/$/)
  await expect(page.getByRole('heading', { level: 1, name: 'The identity seam, end to end' })).toBeVisible()

  const name = await page.getByTestId('product-name').inputValue()
  try {
    await page.getByRole('button', { name: 'Create the product' }).click()
    await expect(result(page, 'product')).toContainText('POST /api/v1/products\n201')
  } finally {
    await deleteProductsNamed(name)
  }
})

// Under the site's content security policy (form-action 'self', connect-src 'self'), which the dev server does not send.
test('signing out ends the session here and at the identity provider', async ({ page }) => {
  await page.goto('/')
  await expect(page).toHaveURL(/openid-connect\/auth/)
  await signInAtKeycloak(page, users.dev)
  await expect(page.getByRole('heading', { level: 1, name: 'The identity seam, end to end' })).toBeVisible()

  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.waitForURL(/\/signed-out\?reason=signed-out/)
  await expect(page.getByText('You are signed out')).toBeVisible()

  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.locator('#username'), 'the identity provider ended its session too').toBeVisible()
})

test('the shell and client routes carry the security headers', async ({ request }) => {
  for (const path of ['/', '/index.html', '/some/client/route']) {
    const headers = (await request.get(path)).headers()
    expect(headers['x-frame-options'], path).toBe('DENY')
    expect(headers['x-content-type-options'], path).toBe('nosniff')
    expect(headers['content-security-policy'], path).toContain("frame-ancestors 'none'")
    expect(headers['content-security-policy'], path).toContain("script-src 'self'")
  }
})

test('the hashed assets are cached hard, the shell never, and an unknown API path is never the shell', async ({
  request,
}) => {
  const shell = await request.get('/')
  expect(shell.headers()['cache-control']).toBe('no-store')
  const asset = (await shell.text()).match(/\/assets\/[^"]+\.js/)?.[0]
  expect(asset, 'the shell names a hashed script').toBeTruthy()
  expect((await request.get(asset!)).headers()['cache-control']).toBe('public, max-age=31536000, immutable')
  // Without a session the API refuses it as unauthenticated, as it always did; what matters is that it is not the shell.
  const unknown = await request.get('/api/v1/no-such-route')
  expect([401, 404]).toContain(unknown.status())
  expect(unknown.headers()['content-type'] ?? '').not.toContain('text/html')
})
