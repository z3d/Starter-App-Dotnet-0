import { apiAs, deleteProductsNamed, expect, result, signInAs, signInAtKeycloak, test, users } from '../lib/fixtures'

test("a product, a customer and an order, then a refusal decided by the token's scopes", async ({ page }) => {
  await page.goto('/')
  const name = await page.getByTestId('product-name').inputValue()
  try {
    await page.getByRole('button', { name: 'Create the product' }).click()
    await expect(result(page, 'product')).toContainText('POST /api/v1/products\n201')

    await page.getByRole('button', { name: 'Create the customer' }).click()
    await expect(result(page, 'customer')).toContainText('POST /api/v1/customers\n201')

    await page.getByRole('button', { name: 'Place the order' }).click()
    await expect(result(page, 'order')).toContainText('POST /api/v1/orders\n201')
    await expect(page.getByTestId('order-statement')).toContainText('Order total, pending')
    await expect(page.getByTestId('order-queue')).toContainText('Confirm the orderIt stays pending')

    await page.getByRole('button', { name: 'Confirm the order' }).click()
    await expect(result(page, 'order')).toContainText('"status": "Confirmed"')
    await expect(page.getByTestId('order-statement')).toContainText('Order total, confirmed')
    await expect(page.getByTestId('order-queue')).toHaveCount(0)

    await page.getByLabel('orders:write').uncheck()
    await page.getByRole('button', { name: 'Sign in again with these scopes' }).click()
    await page.waitForURL(/openid-connect\/auth/)
    expect(new URL(page.url()).searchParams.get('scope')).not.toContain('orders:write')
    await signInAtKeycloak(page, users.dev)
    await page.waitForURL(/\/$/)
    await expect(page.getByTestId('claims')).not.toContainText('orders:write')

    await page.getByRole('button', { name: 'Create the product' }).click()
    await expect(result(page, 'product')).toContainText('201')
    await page.getByRole('button', { name: 'Create the customer' }).click()
    await expect(result(page, 'customer')).toContainText('201')
    await page.getByRole('button', { name: 'Place the order' }).click()
    await expect(result(page, 'order')).toContainText('POST /api/v1/orders\n403')
    await expect(result(page, 'order')).toContainText('orders:write')
  } finally {
    await deleteProductsNamed(name)
  }
})

test('an order for a customer who is not there yet, without a mouse, and cancelled only when asked twice', async ({
  page,
}) => {
  const stamp = Date.now().toString(36)
  await page.goto('/')
  const name = await page.getByTestId('product-name').inputValue()
  try {
    await page.getByRole('button', { name: 'Create the product' }).click()
    await expect(result(page, 'product')).toContainText('201')

    const customer = page.getByRole('combobox', { name: 'Customer' })
    await page.getByRole('textbox', { name: 'Quantity' }).fill('3')
    await page.getByRole('button', { name: 'Place the order' }).click()
    await expect(page.getByText('Choose the customer, or add them.')).toBeVisible()
    await expect(customer).toBeFocused()

    await page.keyboard.type(`Riverbend ${stamp}`)
    await expect(page.getByRole('option', { name: `Add a customer: “Riverbend ${stamp}”` })).toBeVisible()
    await page.keyboard.press('Enter')
    const adding = page.getByRole('dialog', { name: 'Add a customer' })
    await expect(adding.getByRole('textbox', { name: 'Name' })).toHaveValue(`Riverbend ${stamp}`)
    await expect(adding.getByRole('textbox', { name: 'Email' })).toBeFocused()
    await page.keyboard.type('riverbend')
    await page.keyboard.press('Enter')
    await expect(adding.locator('[data-field=email]').getByRole('alert')).toContainText(/email/i)
    await page.keyboard.type(`.${stamp}@example.test`)
    await page.keyboard.press('Enter')
    await expect(adding).toBeHidden()
    await expect(customer).toBeFocused()
    await expect(customer).toHaveValue(`Riverbend ${stamp}`)
    await expect(page.getByRole('textbox', { name: 'Quantity' })).toHaveValue('3')

    await page.keyboard.press('Enter')
    await expect(result(page, 'order')).toContainText('POST /api/v1/orders\n201')

    await page.getByRole('button', { name: 'Cancel the order' }).click()
    const question = page.getByRole('dialog', { name: 'Cancel the order?' })
    await expect(question).toContainText(new RegExp(`Riverbend ${stamp}\\$\\d`))
    await page.keyboard.press('Enter')
    await expect(question).toBeHidden()
    await expect(page.getByTestId('order-statement')).toContainText('Order total, pending')
    await page.getByRole('button', { name: 'Cancel the order' }).click()
    await question.getByRole('button', { name: 'Cancel the order' }).click()
    await expect(page.getByTestId('order-statement')).toContainText('Order total, cancelled')
  } finally {
    await deleteProductsNamed(name)
  }
})

test('a search and an open customer keep their place through Back and a reload, and typing is asked about', async ({
  browser,
}) => {
  const api = await apiAs(users.dev)
  const stamp = Date.now().toString(36)
  for (let n = 1; n <= 12; n++)
    await api.post('/api/v1/customers', { name: `Listed ${stamp} ${n}`, email: `listed.${stamp}.${n}@example.test` })
  const context = await browser.newContext({ viewport: { width: 390, height: 844 } })
  const page = await context.newPage()
  await signInAs(page, users.dev)
  try {
    await page.goto('/')
    await page.getByRole('searchbox', { name: /Find a customer/ }).fill(`ed ${stamp}`)
    await page.waitForURL(/find=/)
    await expect(page.getByText(`Listed ${stamp} 1`, { exact: true })).toBeVisible()
    await expect(page.getByText('The first 10 are shown. There are more.')).toBeVisible()
    await page.getByRole('button', { name: 'Show more' }).click()
    await expect(page.getByTestId('customers').getByRole('row')).toHaveCount(13)

    await page.getByTestId('customers').getByRole('button', { name: 'Open' }).first().click()
    const open = page.getByTestId('one-customer')
    await expect(open).toContainText(`listed.${stamp}.1@example.test`)
    await expect(open).toBeInViewport({ ratio: 1 })
    await expect(open).toBeFocused()

    await page.reload()
    await expect(open).toContainText(`listed.${stamp}.1@example.test`)
    await expect(page.getByRole('searchbox', { name: /Find a customer/ })).toHaveValue(`ed ${stamp}`)

    await page.getByTestId('product-name').fill('Half typed')
    await page.goBack()
    const question = page.getByRole('dialog', { name: 'Leave without saving?' })
    await question.getByRole('button', { name: 'Go back to it' }).click()
    await expect(page.getByTestId('product-name')).toHaveValue('Half typed')
    await expect(open).toBeVisible()
    await page.goBack()
    await question.getByRole('button', { name: 'Leave and lose it' }).click()
    await expect(open).toBeHidden()
    await expect(page.getByRole('searchbox', { name: /Find a customer/ })).toHaveValue(`ed ${stamp}`)
  } finally {
    await context.close()
  }
})
