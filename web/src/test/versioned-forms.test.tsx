import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { elsewhere, forms, handsOn, noBoxes, type OnFile, type VersionedForm } from './versioned-forms'

vi.mock('sonner', () => ({ toast: { success: vi.fn(), error: vi.fn(), warning: vi.fn() } }))

afterEach(() => {
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

let versions = 100

// Every single value of a record, changed one at a time, but for what names a row or says which version or stage it is at.
const named = /^(id|.+Ids?|number|status|version|.+Version|hasMore)$/
const change = (value: unknown) =>
  typeof value === 'boolean'
    ? !value
    : typeof value === 'number'
      ? value + 1
      : typeof value === 'string' && /\d$/.test(value)
        ? value.replace(/\d$/, (d) => (d === '1' ? '2' : '1'))
        : `${(value as string | null) ?? ''}x`

function changedOneByOne(value: unknown, at = ''): { at: string; record: unknown }[] {
  if (value === null || typeof value !== 'object') return [{ at, record: change(value) }]
  return Object.entries(value)
    .filter(([key]) => !named.test(key))
    .flatMap(([key, inside]) =>
      changedOneByOne(inside, at ? `${at}.${key}` : key).map((one) => ({
        at: one.at,
        record: Array.isArray(value)
          ? value.map((item: unknown, index) => (String(index) === key ? one.record : item))
          : { ...value, [key]: one.record },
      })),
    )
}

// Something more in the box that is being typed in, which that kind of box can hold.
const typedOn = ({ type, value }: HTMLInputElement) =>
  type === 'time' ? '15:45' : type === 'date' ? '2026-01-29' : /^[\d.]+$/.test(value) ? `${value}.5` : `${value}, more`

async function show(form: VersionedForm, untouched = false, record: (now: OnFile) => unknown = form.record) {
  versions += 10
  const first = String(versions)
  const second = String(versions + 1)
  let now: OnFile = { version: first, held: form.held[0] }
  const sent: Record<string, any>[] = []
  const answers: { status?: number; headers: Record<string, string>; lands?: OnFile; after?: Promise<unknown> }[] = []
  vi.stubGlobal('fetch', async (request: Request) => {
    const path = new URL(request.url).pathname
    const json = (body: unknown, headers: Record<string, string> = {}) =>
      new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json', ...headers } })
    if (request.method !== 'GET') {
      sent.push((await request.json()) as Record<string, any>)
      const { status = 200, headers, lands, after } = answers.shift() ?? { headers: {} }
      await after
      if (lands) now = lands
      return new Response(JSON.stringify({ id: 'x' }), {
        status,
        headers: { 'Content-Type': 'application/json', ...headers },
      })
    }
    return json(path === form.read ? record(now) : (elsewhere(path) ?? { data: [], hasMore: false }))
  })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  const user = userEvent.setup()
  render(<QueryClientProvider client={client}>{form.page()}</QueryClientProvider>)
  await waitFor(() => expect(client.isFetching()).toBe(0))
  if (form.open && !(untouched && form.openingIsTyping)) await form.open(user)
  const readAgain = () =>
    act(async () => {
      await client.invalidateQueries()
      await new Promise((done) => setTimeout(done, 5))
    })
  return {
    user,
    sent,
    first,
    second,
    readAgain,
    // Somebody else's, which only another reading can tell the page of.
    aColleagueChanges: async () => {
      now = { version: second, held: form.held[1] }
      await readAgain()
    },
    // Another part of the same record, saved from this page by the client every page uses.
    ourOwnSave: async (from: string, to: string, held: string) => {
      const { client: api } = await import('@/lib/api')
      answers.push({ headers: { 'Record-Versions': `${form.id}:${from}:${to}` } })
      await act(async () => void (await api.POST('/api/v1/any' as never, { body: {} } as never)))
      sent.pop()
      now = { version: to, held }
      await readAgain()
    },
    // What the API will answer this form's own next save with, and what is on file then.
    nextSave: (answer: (typeof answers)[number]) => answers.push(answer),
    saved: async () => {
      await form.save(user)
      await waitFor(() => expect(sent).toHaveLength(1))
      return sent[0]!
    },
  }
}

describe.each(forms.map((form) => [form.route.replace(/^client\.|'/g, ''), form] as const))('%s', (_, form) => {
  it('sends the version its boxes were drawn from, and says so when somebody changes the record under what is typed', async () => {
    const page = await show(form)
    await form.type(page.user)
    await page.aColleagueChanges()

    expect(screen.getByTestId('changed-by-another')).toHaveTextContent('Somebody has changed this since you opened it')
    await page.user.click(screen.getByRole('button', { name: 'See what changed' }))
    expect(screen.getByTestId('what-changed')).toHaveTextContent(/, now /)
    const body = await page.saved()
    expect(body.seenVersion).toBe(page.first)
    expect(String(form.sent(body) ?? '')).not.toContain(form.held[1])
  })

  it('is drawn again, version and boxes together, when nobody has typed in it', async () => {
    const page = await show(form, true)
    await page.aColleagueChanges()
    expect(screen.queryByTestId('changed-by-another')).toBeNull()
    if (form.openingIsTyping) await form.open!(page.user)
    await form.type(page.user)
    const body = await page.saved()
    expect(body.seenVersion).toBe(page.second)
    if (form.sent(body) !== undefined) expect(form.sent(body)).toBe(form.theirs ?? form.held[1])
  })

  it.skipIf(form.id === null || form.ownVersion)(
    'goes on over this page’s own save of another part, and not over a colleague’s that it took in',
    async () => {
      const page = await show(form)
      await form.type(page.user)
      await page.ourOwnSave(page.first, page.second, form.held[0])
      expect(screen.queryByTestId('changed-by-another')).toBeNull()
      expect((await page.saved()).seenVersion).toBe(page.second)
    },
  )

  it.skipIf(form.id === null)('is not moved by an own save that came after a colleague’s change', async () => {
    const page = await show(form)
    await form.type(page.user)
    const between = `${page.first}5`
    await page.ourOwnSave(between, `${page.first}6`, form.held[1])
    expect(screen.getByTestId('changed-by-another')).toBeInTheDocument()
    expect((await page.saved()).seenVersion).toBe(page.first)
  })

  it.skipIf(form.id === null || form.ownVersion)(
    'does not call its own save somebody else’s when somebody types on while it is on its way',
    async () => {
      const page = await show(form)
      await form.type(page.user)
      const typedIn = document.activeElement as HTMLInputElement
      // No two readings of the clock are the same, so nothing passes because all of it fell within one millisecond.
      const began = Date.now()
      let ticks = 0
      vi.spyOn(Date, 'now').mockImplementation(() => began + ++ticks)
      let land = () => {}
      page.nextSave({
        headers: { 'Record-Versions': `${form.id}:${page.first}:${page.second}` },
        lands: { version: page.second, held: form.held[1] },
        after: new Promise<void>((done) => (land = done)),
      })
      await page.saved()
      if (typedIn.isConnected && 'value' in typedIn) fireEvent.change(typedIn, { target: { value: typedOn(typedIn) } })
      await act(async () => {
        land()
        await new Promise((done) => setTimeout(done, 50))
      })
      expect(screen.queryByTestId('changed-by-another')).toBeNull()
    },
  )

  it.skipIf(form.id === null)('believes no version that a refused save names', async () => {
    const page = await show(form)
    await form.type(page.user)
    page.nextSave({ status: 409, headers: { 'Record-Versions': `${form.id}:${page.first}:${page.second}9` } })
    await page.saved()
    page.sent.length = 0
    await act(() => new Promise((done) => setTimeout(done, 20)))
    expect((await page.saved()).seenVersion).toBe(page.first)
  })
})

// What a save writes over is what somebody has to be told has changed, whether or not it has a box.
describe.each(forms.map((form) => [form.route.replace(/^client\.|'/g, ''), form] as const))('%s', (_, form) => {
  // Null when the form would not send it, which the record's change then decided.
  const bodyFrom = async (record: unknown, typing: boolean) => {
    try {
      const page = await show(form, false, () => record)
      if (typing) await form.type(page.user)
      await form.save(page.user)
      await waitFor(() => expect(page.sent).toHaveLength(1), { timeout: 300 })
      return JSON.stringify({ ...page.sent[0], seenVersion: null })
    } catch {
      return null
    } finally {
      cleanup()
    }
  }

  it('names every change to what its save would write over', { timeout: 120_000 }, async () => {
    const now = { version: '1', held: form.held[0] }
    // With the box that is typed in left as it was too, or that one would never be looked at.
    const before = await bodyFrom(form.record(now), true)
    const untyped = await bodyFrom(form.record(now), false)
    expect(before).not.toBeNull()
    const unsaid: string[] = []
    for (const { at, record } of changedOneByOne(form.record(now))) {
      if ((await bodyFrom(record, true)) === before && (await bodyFrom(record, false)) === untyped) continue
      const as = (version: string) =>
        JSON.parse(JSON.stringify(record), (key, value: unknown) =>
          /^(version|.+Version)$/.test(key) && typeof value === 'string' ? version : value,
        ) as unknown
      const page = await show(form, false, (on) => (on.held === form.held[0] ? form.record(on) : as(on.version)))
      await form.type(page.user)
      await page.aColleagueChanges()
      const look = screen.queryByRole('button', { name: 'See what changed' })
      if (look) await page.user.click(look)
      if (!/, now /.test(screen.queryByTestId('what-changed')?.textContent ?? '')) unsaid.push(at)
      cleanup()
    }
    expect(unsaid).toEqual([])
  })
})

describe('every form with a version', () => {
  const sources = readdirSync('src', { recursive: true, encoding: 'utf8' })
    .filter(
      (file) => /\.tsx?$/.test(file) && !/\.test\.tsx?$|^test[\\/]/.test(file) && !file.endsWith('api.generated.ts'),
    )
    .map((file) => [file.replaceAll('\\', '/'), readFileSync(join('src', file), 'utf8')] as const)
  // Wherever the formatter breaks a call or a value onto a line of its own.
  const joined = (text: string) => text.replace(/([(:])\s*\n\s*/g, '$1').replace(/seenVersion:(?=\S)/g, 'seenVersion: ')
  const callsIn = (text: string, route: string) => joined(text).split(route).length - 1
  const calls = (route: string) => sources.reduce((sum, [, text]) => sum + callsIn(text, route), 0)
  const versionsElsewhere = (text: string) =>
    joined(text)
      .split('\n')
      .filter(
        (line) =>
          /\bseenVersion\b/.test(line) &&
          !/seenVersion: (drawn\.version|string \| null)/.test(line) &&
          !handsOn.some((passes) => passes.test(line)),
      )
      .map((line) => line.trim())

  it.each([
    ['a call on one line', `call(client.PUT('/a/{id}', { body }))`, 1],
    ['a path on a line of its own', `call(\n  client.PUT(\n    '/a/{id}',\n    { body },\n  ),\n)`, 1],
    ['two forms on one route', `client.PUT('/a/{id}', one)\nclient.PUT('/a/{id}', two)`, 2],
    ['another route', `client.PUT('/a/{id}/parts', one)\nclient.POST('/a/{id}', two)`, 0],
  ])('counts %s', (_, text, times) => {
    expect(callsIn(text, "client.PUT('/a/{id}'")).toBe(times)
  })

  it.each([
    ['what drew the boxes', `body: { seenVersion: drawn.version }`, 0],
    ['that, on a line of its own', `seenVersion:\n  drawn.version,`, 0],
    ['what was read last', `body: { seenVersion: customer.version }`, 1],
    ['that, on a line of its own', `seenVersion:\n  customer.version,`, 1],
    ['a variable of the same name', `body: { name, seenVersion }`, 1],
  ])('sees a version from %s', (_, text, wrong) => {
    expect(versionsElsewhere(text)).toHaveLength(wrong)
  })

  it('takes it from what drew its boxes', () => {
    const wrong = sources
      .filter(([file]) => file !== 'components/assistant-form.tsx')
      .flatMap(([file, text]) => versionsElsewhere(text).map((line) => `${file}: ${line}`))
    expect(wrong).toEqual([])
  })

  it('is tried above', () => {
    const generated = readFileSync('src/lib/api.generated.ts', 'utf8')
    const commands = [...generated.matchAll(/^ {8}(\w+Command): \{([\s\S]*?)^ {8}\};/gm)]
      .filter(([, , body]) => body!.includes('seenVersion?'))
      .map(([, name]) => name!)
    // Each operation that takes one of those bodies, by the path it is under and its method.
    const routes = [...generated.matchAll(/^ {4}"(\/api[^"]+)": \{([\s\S]*?)^ {4}\};/gm)].flatMap(([, path, block]) =>
      [...block!.matchAll(/^ {8}(put|post|delete): operations\["(\w+)"\]/gm)]
        .filter(([, , operation]) => {
          const body = generated.slice(generated.indexOf(`\n    ${operation}: {`)).split('responses:')[0]!
          return commands.some((command) => body.includes(`schemas"]["${command}"]`))
        })
        .map(([, method]) => `client.${method!.toUpperCase()}('${path}'`),
    )
    const called = routes.filter((route) => calls(route) > 0)
    const tried = [...forms.map((form) => form.route), ...noBoxes]
    expect(called.filter((route) => !tried.includes(route))).toEqual([])
    expect(tried.filter((route) => !called.includes(route))).toEqual([])
    // Two forms on one route are two entries.
    expect(called.filter((route) => calls(route) !== tried.filter((one) => one === route).length)).toEqual([])
  })
})
