import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { ConfirmButton } from '@/components/ui/confirm'
import { Checkbox, Field, Input } from '@/components/ui/field'
import { HeroFigure, SplitBar, Statement } from '@/components/ui/figures'
import { Form } from '@/components/ui/form'
import { Card, EmptyState, PageHeader } from '@/components/ui/primitives'
import { Queue, QueueRow, Waited } from '@/components/ui/queue'
import { type PickedRecord, RecordPicker } from '@/components/ui/record-picker'
import { DigitsInput, MoneyInput } from '@/components/ui/typed-input'
import { useSentOnce } from '@/lib/sent-once'
import { ApiError, call, client } from '@/lib/api'
import { money } from '@/lib/format'
import { everyPage } from '@/lib/paged'
import { resourceScopes, signInWithScopes } from '@/lib/auth'
import { useSession } from '@/lib/session'
import type { Full, Schemas } from '@/lib/types'
import { Customers } from './Customers'
import { asPicked, findCustomers, NewCustomer } from './customer'

// A derived project removes this folder with the sample domain (docs/DERIVATION-PRUNING.md).
// It drives the Customer/Product/Order sample and shows what the API answers, so the identity
// seam (scopes, the step-up challenge, 201s and problem details) can be seen end to end.

interface Outcome {
  method: string
  path: string
  status: number
  body: unknown
}

const suffix = crypto.randomUUID().replaceAll('-', '').slice(0, 8)

function Result({ step, outcome }: { step: string; outcome: Outcome | null }) {
  return (
    <pre
      data-testid={`${step}-result`}
      className="mt-3 min-h-10 rounded-md bg-surface-sunken p-3 font-mono text-xs whitespace-pre-wrap text-ink-secondary"
    >
      {outcome
        ? `${outcome.method} ${outcome.path}\n${outcome.status}\n\n${JSON.stringify(outcome.body, null, 2)}`
        : 'Nothing sent yet.'}
    </pre>
  )
}

// Runs one typed call and keeps what the API answered, success or problem, for the page to show; a refusal goes on to the form.
async function send<T>(
  method: string,
  path: string,
  keep: (outcome: Outcome) => void,
  run: () => Promise<T>,
): Promise<T> {
  try {
    const data = await run()
    keep({ method, path, status: method === 'POST' ? 201 : 200, body: data })
    return data
  } catch (error) {
    if (error instanceof ApiError) keep({ method, path, status: error.status, body: error.problem ?? null })
    throw error
  }
}

export function SamplePage() {
  const { session, scopes: granted } = useSession()
  const queryClient = useQueryClient()
  const [scopes, setScopes] = useState<string[]>(resourceScopes.filter((s) => granted.includes(s)))

  const [productName, setProductName] = useState(`Demo Widget ${suffix.toUpperCase()}`)
  const [price, setPrice] = useState('199.99')
  const [stock, setStock] = useState('10')
  const [product, setProduct] = useState<PickedRecord | null>(null)
  const [productOutcome, setProductOutcome] = useState<Outcome | null>(null)
  const products = useQuery({
    queryKey: ['products', 'every'],
    queryFn: () =>
      everyPage((page) => call(client.GET('/api/v1/products', { params: { query: { page, pageSize: 100 } } }))),
  })

  const [customer, setCustomer] = useState<PickedRecord | null>(null)
  const [customerOutcome, setCustomerOutcome] = useState<Outcome | null>(null)

  const [quantity, setQuantity] = useState('1')
  const [order, setOrder] = useState<Full<Schemas['OrderDto']> | null>(null)
  const [orderOutcome, setOrderOutcome] = useState<Outcome | null>(null)

  const createProduct = async () => {
    const body: Schemas['CreateProductCommand'] = {
      name: productName,
      description: 'Created from the sample page',
      price: Number(price),
      currency: 'AUD',
      stock: Number(stock),
    }
    const made = await send('POST', '/api/v1/products', setProductOutcome, () =>
      call(client.POST('/api/v1/products', { body })),
    )
    setProduct({ id: String(made.id), label: made.name })
    void queryClient.invalidateQueries({ queryKey: ['products'] })
  }

  const once = useSentOnce('place-order')
  const placeOrder = async () => {
    const wanted = products.data?.find((p) => String(p.id) === product!.id)
    const body: Schemas['CreateOrderCommand'] = {
      customerId: Number(customer!.id),
      items: [{ productId: Number(product!.id), quantity: Number(quantity) }],
    }
    await once(
      body,
      async (key, body) => {
        setOrder(
          await send('POST', '/api/v1/orders', setOrderOutcome, () =>
            call(client.POST('/api/v1/orders', { params: { header: { 'Idempotency-Key': key } }, body })),
          ),
        )
        // Not after a lost answer: the API knows whether that order was placed, and stock that has moved only says that it may have been.
        void queryClient.invalidateQueries({ queryKey: ['products'] })
      },
      wanted?.stock,
      wanted
        ? `An order of ${quantity} × ${wanted.name}, ${money(wanted.priceAmount * Number(quantity), { cents: true })} before GST,`
        : 'This order',
    )
  }

  const readOrder = async (id: string) =>
    setOrder(
      await send('GET', `/api/v1/orders/${id}`, setOrderOutcome, () =>
        call(client.GET('/api/v1/orders/{id}', { params: { path: { id } } })),
      ),
    )

  const confirmOrder = async (id: string) => {
    await send('PUT', `/api/v1/orders/${id}/status`, setOrderOutcome, () =>
      call(
        client.PUT('/api/v1/orders/{id}/status', {
          params: { path: { id } },
          body: { orderId: id, status: 'Confirmed' },
        }),
      ),
    )
    await readOrder(id)
  }

  const cancelOrder = async (id: string) => {
    await send('POST', `/api/v1/orders/${id}/cancel`, setOrderOutcome, () =>
      call(client.POST('/api/v1/orders/{id}/cancel', { params: { path: { id } } })),
    )
    toast.success('Order cancelled')
    await readOrder(id)
  }

  return (
    <div className="space-y-6">
      <PageHeader
        title="The identity seam, end to end"
        description="A product, a customer and an order through the API, with what it answers. The token decides each write."
      />

      <Card className="p-5">
        <h2 className="font-display text-xl">Who you are</h2>
        <p className="mt-1 text-sm text-ink-secondary">
          The claims the API verifies on every call: the signature, issuer, audience and expiry it checks itself, and
          the scopes and authentication methods it decides each write from.
        </p>
        <pre
          data-testid="claims"
          className="mt-3 rounded-md bg-surface-sunken p-3 font-mono text-xs whitespace-pre-wrap"
        >
          {JSON.stringify(
            {
              sub: session?.subject,
              tid: session?.tenantId,
              scope: session?.scope,
              amr: session?.authenticationMethods,
              exp: session?.accessExpiresAt ?? undefined,
            },
            null,
            2,
          )}
        </pre>
        <fieldset className="mt-3 flex flex-wrap gap-4 text-sm">
          <legend className="mb-1 text-xs text-ink-secondary">Scopes to ask for next time</legend>
          {resourceScopes.map((scope) => (
            <Checkbox
              key={scope}
              label={scope}
              checked={scopes.includes(scope)}
              onChange={(e) => setScopes(e.target.checked ? [...scopes, scope] : scopes.filter((s) => s !== scope))}
            />
          ))}
        </fieldset>
        <Button className="mt-3" onClick={() => signInWithScopes(scopes)}>
          Sign in again with these scopes
        </Button>
      </Card>

      <Card className="p-5">
        <h2 className="font-display text-xl">A product</h2>
        <p className="mt-1 text-sm text-ink-secondary">
          A synchronous write: validate, one EF Core insert, 201 with the new id. Needs products:write and mfa.
        </p>
        <Form
          className="mt-3"
          focusFirst={false}
          tone="accent"
          values={{ name: productName, price, stock }}
          problems={{
            name: !productName.trim() && 'Give the product a name.',
            price: !price && 'Give the price, such as 199.99.',
            stock: !stock && 'Say how many there are, or 0.',
          }}
          onSubmit={createProduct}
          action="Create the product"
        >
          <div className="grid gap-3 sm:grid-cols-3">
            <Field label="Name" name="name">
              <Input data-testid="product-name" value={productName} onChange={(e) => setProductName(e.target.value)} />
            </Field>
            <Field label="Price (AUD)" name="price">
              <MoneyInput value={price} onValueChange={setPrice} />
            </Field>
            <Field label="Stock" name="stock">
              <DigitsInput value={stock} onValueChange={setStock} />
            </Field>
          </div>
        </Form>
        <Result step="product" outcome={productOutcome} />
      </Card>

      <Card className="p-5">
        <h2 className="font-display text-xl">A customer</h2>
        <p className="mt-1 text-sm text-ink-secondary">
          The other synchronous write; the email is the natural key, so the page randomises it per load. The same form
          opens from the order below when the customer is not there yet.
        </p>
        <NewCustomer
          className="mt-3"
          focusFirst={false}
          name="Demo Customer"
          email={`demo.${suffix}@example.test`}
          send={(run) => send('POST', '/api/v1/customers', setCustomerOutcome, run)}
          made={(created) => setCustomer(asPicked(created))}
        />
        <Result step="customer" outcome={customerOutcome} />
      </Card>

      <Customers />

      <Card className="p-5">
        <h2 className="font-display text-xl">An order</h2>
        <p className="mt-1 text-sm text-ink-secondary">
          One commit writes the order and its OrderCreated event; the outbox publishes it to the Service Bus topic and
          the Functions consume it. Confirming it raises OrderStatusChanged the same way. Needs orders:write: sign in
          again without it to see the API refuse the order from the token alone.
        </p>
        <Form
          className="mt-3"
          focusFirst={false}
          tone="accent"
          values={{ customerId: customer?.id, productId: product?.id, quantity }}
          problems={{
            customerId: !customer && 'Choose the customer, or add them.',
            productId: !product && 'Choose the product.',
            quantity: !Number(quantity) && 'Say how many.',
          }}
          onSubmit={placeOrder}
          action="Place the order"
        >
          <div className="grid gap-3 sm:grid-cols-3">
            <RecordPicker
              label="Customer"
              name="customerId"
              value={customer}
              onChange={setCustomer}
              search={findCustomers}
              queryKey={['customers']}
              hint="Any part of the name or email"
              add={{
                label: 'Add a customer',
                form: (typed, made, cancel) => (
                  <NewCustomer name={typed} made={(created) => made(asPicked(created))} onCancel={cancel} />
                ),
              }}
            />
            <RecordPicker
              label="Product"
              name="productId"
              value={product}
              onChange={setProduct}
              records={{
                data: products.data?.map((p) => ({
                  id: String(p.id),
                  label: p.name,
                  detail: `${money(p.priceAmount, { cents: true })} · ${p.stock} in stock`,
                })),
                error: products.error,
              }}
            />
            <Field label="Quantity" name="quantity">
              <DigitsInput value={quantity} onValueChange={setQuantity} />
            </Field>
          </div>
        </Form>
        {order?.status === 'Pending' ? (
          <Queue className="mt-3" data-testid="order-queue">
            <QueueRow
              title={`Order for ${customer?.label ?? 'the customer'}`}
              detail={`${String(order.items.length)} line${order.items.length === 1 ? '' : 's'}`}
              aside={money(order.totalIncludingGst, { cents: true })}
              next="Confirm the order"
              reason="It stays pending until someone confirms it"
              waited={<Waited days={0} />}
            />
          </Queue>
        ) : null}
        {order && order.status !== 'Cancelled' ? (
          <div className="mt-3 flex justify-end gap-2">
            {order.status === 'Pending' ? (
              <Button onClick={() => void confirmOrder(order.id)}>Confirm the order</Button>
            ) : null}
            <ConfirmButton
              who={customer?.label ?? 'The customer'}
              amount={money(order.totalIncludingGst, { cents: true })}
              consequence="The order stops here. A cancelled order cannot be opened again; place a new one."
              action="Cancel the order"
              keep="Keep the order"
              onConfirm={() => cancelOrder(order.id)}
            >
              Cancel the order
            </ConfirmButton>
          </div>
        ) : null}
        <div className="mt-3">
          {order ? (
            <Statement data-testid="order-statement">
              <HeroFigure
                label={`Order total, ${order.status.toLowerCase()}`}
                value={money(order.totalIncludingGst, { cents: true })}
                hint={`${String(order.items.length)} line${order.items.length === 1 ? '' : 's'}, GST included.`}
              />
              <div className="mt-6">
                <SplitBar
                  dark
                  label="The order total"
                  segments={[
                    {
                      label: 'Excluding GST',
                      value: Number(order.totalExcludingGst),
                      display: money(order.totalExcludingGst, { cents: true }),
                      tone: 'accent',
                    },
                    {
                      label: 'GST',
                      value: Number(order.totalGstAmount),
                      display: money(order.totalGstAmount, { cents: true }),
                      tone: 'info',
                    },
                  ]}
                />
              </div>
            </Statement>
          ) : (
            <EmptyState compact title="No order yet" description="Place one to see its total and the GST in it." />
          )}
        </div>
        <Result step="order" outcome={orderOutcome} />
      </Card>
    </div>
  )
}
