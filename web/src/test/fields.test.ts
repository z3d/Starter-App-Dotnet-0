/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import ts from 'typescript'
import { describe, expect, it } from 'vitest'
import { notYet } from './fields-not-yet'

// What a page owes the person working on it, read from the source of every page. The shared controls under src/components hold the form
// and list rules themselves, with tests of their own, so those rules read everything else.

// About a person or an account: the browser is told which it is ("email", "postal-code"), or told "off" where the next person at the
// counter would be offered it. Staff typing somebody else's address want "off"; a person's own form wants the token.
const personal =
  /\b(e-?mail|phone|mobile|given names?|first name|family name|surname|last name|full name|date of birth|address|street|suburb|postcode|bsb|account number|tax file number|card number|payee's name)\b/i
const numeric = /\b(amount|bsb|account number|postcode|abn|acn|tax file number|phone|mobile)\b/i
// Words, though the label holds one of the above.
const notABox = /\b(reason|why|note|kind|type|evidence|history)\b/i
const anId = /\b(ids?|uuid|guid|identifier)\b/i
// What cannot be taken back, or takes something back that somebody has been told: the last word of its route.
const undoes = /\/(void|cancel|cancellation|reversal|reverse|withdraw|withdrawal|revoke|revocation)$/

function files(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name)
    if (entry.isDirectory()) return files(path)
    return /\.tsx?$/.test(entry.name) && !/\.(test|generated)\./.test(entry.name) ? [path] : []
  })
}

type Jsx = ts.JsxOpeningElement | ts.JsxSelfClosingElement
const attribute = (tag: Jsx, name: string) =>
  tag.attributes.properties.find((p): p is ts.JsxAttribute => ts.isJsxAttribute(p) && p.name.getText() === name)
const words = (tag: Jsx, name: string) => {
  const initializer = attribute(tag, name)?.initializer
  if (!initializer) return undefined
  if (ts.isStringLiteral(initializer)) return initializer.text
  const inner = ts.isJsxExpression(initializer) ? initializer.expression : undefined
  return inner && ts.isStringLiteralLike(inner) ? inner.text : undefined
}

const said = (tag: Jsx) =>
  (ts.isJsxElement(tag.parent) ? tag.parent.children.map((child) => child.getText()).join('') : tag.getText())
    .replace(/<[^>]*>/g, ' ')
    .replace(/\s+/g, ' ')
    .trim()
    .slice(0, 60)

function calledClient(node: ts.Node): string | undefined {
  for (let at = node.parent; at; at = at.parent)
    if (ts.isCallExpression(at) && at.expression.getText().startsWith('client.'))
      return at.arguments[0] && ts.isStringLiteralLike(at.arguments[0]) ? at.arguments[0].text : at.expression.getText()
  return undefined
}

// Whether a condition is true of any failed read, held record or not. `!x.data && x.error` is not, nor is one particular answer (a 409).
const anyFailure = (condition: ts.Expression): string | undefined => {
  if (ts.isParenthesizedExpression(condition)) return anyFailure(condition.expression)
  if (ts.isBinaryExpression(condition) && condition.operatorToken.kind === ts.SyntaxKind.BarBarToken)
    return anyFailure(condition.left) ?? anyFailure(condition.right)
  const text = condition.getText()
  if (/![\w(]|=== undefined|\.status ===/.test(text)) return undefined
  return /\b(\w+)\??\.(error|isError)\b/.exec(text)?.[1]
}

const draws = (node: ts.Node): boolean =>
  ts.isParenthesizedExpression(node)
    ? draws(node.expression)
    : ts.isJsxElement(node) || ts.isJsxSelfClosingElement(node) || ts.isJsxFragment(node)

const answers = (node: ts.Statement): boolean =>
  ts.isBlock(node)
    ? node.statements.some(answers)
    : ts.isReturnStatement(node) && !!node.expression && draws(node.expression)

// Under `if (!x)` or on the far side of `x.data ? … :`, where there is nothing held to take away.
const nothingHeld = (node: ts.Node): boolean => {
  for (let at = node; at.parent && !ts.isFunctionLike(at); at = at.parent) {
    const { parent } = at
    if (ts.isIfStatement(parent) && parent.thenStatement === at && /^!\w/.test(parent.expression.getText())) return true
    if (ts.isConditionalExpression(parent)) {
      const asked = parent.condition.getText()
      if (parent.whenFalse === at && /^\w+(\.data)?$/.test(asked)) return true
      if (parent.whenTrue === at && /^!\w/.test(asked)) return true
    }
  }
  return false
}

function labelOf(tag: Jsx): string | undefined {
  const own = words(tag, 'aria-label') ?? words(tag, 'label')
  if (own) return own
  for (let node: ts.Node = tag.parent; node; node = node.parent) {
    if (ts.isJsxElement(node) && node.openingElement !== tag) {
      const label = words(node.openingElement, 'label')
      if (label) return label
    }
    if (ts.isFunctionLike(node)) return undefined
  }
  return undefined
}

const calls = (node: ts.Node, name: string): node is ts.CallExpression =>
  ts.isCallExpression(node) && ts.isIdentifier(node.expression) && node.expression.text === name

// The function a page or a part of one is written as: the outermost one around the node.
function part(node: ts.Node): ts.Node {
  let outer: ts.Node = node
  for (let at: ts.Node = node; at; at = at.parent) if (ts.isFunctionLike(at)) outer = at
  return outer
}

// The components that keep something of their own (what was typed, a refusal, an answer), or that show one that does.
function keepers(...texts: string[]): string[] {
  const parts = new Map<string, string>()
  for (const text of texts)
    for (const node of ts.createSourceFile('any.tsx', text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX).statements)
      if (ts.isFunctionDeclaration(node) && node.name && node.body) parts.set(node.name.text, node.body.getText())
  const keep = new Set(
    [...parts]
      .filter(([, body]) => /\b(useState|useRef|useReducer|useMutation|useSentOnce)\b[^(\n]*\(/.test(body))
      .map(([name]) => name),
  )
  for (let before = -1; before !== keep.size;) {
    before = keep.size
    for (const [name, body] of parts)
      if (!keep.has(name) && [...body.matchAll(/<([A-Z]\w*)/g)].some(([, tag]) => keep.has(tag!))) keep.add(name)
  }
  return [...keep]
}

function problems(file: string, text: string, keeping: readonly string[] = keepers(text)): string[] {
  const page = !file.startsWith('src/components/') && !file.startsWith('src/lib/')
  // A card is read again too; only the shared controls hold nothing of their own.
  const shown = !file.startsWith('src/components/ui/') && !file.startsWith('src/lib/')
  const source = ts.createSourceFile(file, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
  const found = new Set<string>()
  const mutations = new Set<string>()
  const inAddress = new Set<string>()
  const visit = (node: ts.Node, each: (node: ts.Node) => void) => {
    each(node)
    ts.forEachChild(node, (child) => visit(child, each))
  }

  visit(source, (node) => {
    if (
      ts.isVariableDeclaration(node) &&
      node.initializer &&
      calls(node.initializer, 'useMutation') &&
      ts.isIdentifier(node.name)
    )
      mutations.add(node.name.text)
    if (
      ts.isVariableDeclaration(node) &&
      node.initializer &&
      calls(node.initializer, 'useAddress') &&
      ts.isArrayBindingPattern(node.name)
    )
      inAddress.add(node.name.elements[0]!.getText())
  })

  visit(source, (node) => {
    if (
      (ts.isJsxOpeningElement(node) || ts.isJsxSelfClosingElement(node)) &&
      /^(Input|input)$/.test(node.tagName.getText())
    ) {
      const label = labelOf(node)
      const type = words(node, 'type')
      const spread = node.attributes.properties.some(ts.isJsxSpreadAttribute)
      if (label && anId.test(label) && !notABox.test(label))
        found.add(`${file} · ${label} · an id typed by hand: let the person find it by name, with RecordPicker`)
      if (!label || spread || type === 'checkbox' || type === 'radio' || type === 'file' || notABox.test(label)) return
      if (personal.test(label) && !attribute(node, 'autoComplete'))
        found.add(`${file} · ${label} · no autoComplete: name what it is, or "off" at a counter`)
      if (numeric.test(label) && !attribute(node, 'inputMode') && type !== 'number' && type !== 'tel')
        found.add(`${file} · ${label} · no number pad: MoneyInput, DigitsInput or inputMode`)
    }

    if (shown) {
      const failed =
        ts.isIfStatement(node) && answers(node.thenStatement)
          ? anyFailure(node.expression)
          : ts.isConditionalExpression(node) && draws(node.whenTrue) && draws(node.whenFalse)
            ? anyFailure(node.condition)
            : undefined
      if (failed && !nothingHeld(node))
        found.add(
          `${file} · ${failed} · one lost answer takes away what is held, and what is typed: use heldIn and NoRecord`,
        )
    }

    if (page && (ts.isJsxOpeningElement(node) || ts.isJsxSelfClosingElement(node))) {
      const tag = node.tagName.getText()
      if (tag === 'form')
        found.add(`${file} · <form> · a form of its own: use Form, which answers, asks and sends once`)
      if (tag === 'Button' && words(node, 'type') === 'submit' && attribute(node, 'disabled'))
        found.add(`${file} · ${said(node)} · goes grey without a word: use Form`)
      if (tag === 'Button' && attribute(node, 'onClick') && /^(primary|accent)$/.test(words(node, 'variant') ?? '')) {
        const around = part(node).getText()
        if (/<(Input|Textarea|MoneyInput|DigitsInput)\b/.test(around) && !/<Form\b/.test(around))
          found.add(`${file} · ${said(node)} · boxes with no form: use Form`)
      }

      if (tag === 'EmptyState') {
        const asked = part(node)
        const failure = asked.getText()
        const holds = new Map<string, string>()
        visit(asked, (inner) => {
          if (ts.isVariableDeclaration(inner) && ts.isIdentifier(inner.name) && inner.initializer) {
            const from = /^\(?(\w+)\.data\b/.exec(inner.initializer.getText())?.[1]
            if (from) holds.set(inner.name.text, from)
          }
        })
        for (let at: ts.Node = node; at !== asked; at = at.parent)
          if (ts.isConditionalExpression(at) && at.condition !== node) {
            const condition = at.condition.getText()
            const query =
              /\b(\w+)\.data\b/.exec(condition)?.[1] ??
              [...holds].find(([name]) => new RegExp(`\\b${name}\\b`).test(condition))?.[1]
            if (query && !new RegExp(`\\b${query}\\.(error|isError)\\b`).test(failure))
              found.add(
                `${file} · ${query} · says none when it was not read: use RecordList, or look at ${query}.error`,
              )
          }
      }
    }

    if (
      ts.isPropertyAssignment(node) &&
      node.name.getText() === 'pageSize' &&
      node.initializer.getText() !== '1' &&
      calledClient(node)
    ) {
      const whole = /\b(usePaged|everyPage|hasMore)\b|\bsearch(=|:)/.test(part(node).getText())
      if (!whole)
        found.add(`${file} · ${calledClient(node)} · cut short in silence: usePaged with RecordList, or everyPage`)
    }

    if (page && ts.isCallExpression(node) && /^client\.(POST|PUT|DELETE)$/.test(node.expression.getText())) {
      const route = node.arguments[0] && ts.isStringLiteralLike(node.arguments[0]) ? node.arguments[0].text : ''
      if ((undoes.test(route) || node.expression.getText() === 'client.DELETE') && !/<Confirm[A-Z]/.test(text))
        found.add(`${file} · ${route} · cannot be taken back and is not asked about: use ConfirmButton`)
    }

    // Number('') is 0, and a zero is an answer.
    if (page && calls(node, 'Number') && ts.isPropertyAssignment(node.parent) && calledClient(node)) {
      let inBody = false
      for (let at: ts.Node = node; at.parent; at = at.parent)
        if (ts.isPropertyAssignment(at) && at.name.getText() === 'body') inBody = true
      const typed = node.arguments[0]?.getText() ?? ''
      if (inBody && !/^\w+\.\w/.test(typed))
        found.add(`${file} · ${node.parent.name.getText()} · an empty box is sent as zero: amountSent`)
    }

    // One record's panel, given another record: what was typed about the first is still in it.
    if (ts.isJsxOpeningElement(node) || ts.isJsxSelfClosingElement(node)) {
      const tag = node.tagName.getText()
      const about = node.attributes.properties.find(
        (p): p is ts.JsxAttribute =>
          ts.isJsxAttribute(p) &&
          /^(id|\w+Id)$/.test(p.name.getText()) &&
          !/^(testId|formId|listId|noteId|labelId)$/.test(p.name.getText()) &&
          !!p.initializer &&
          ts.isJsxExpression(p.initializer),
      )
      const id = about && (about.initializer as ts.JsxExpression).expression!.getText()
      const aLabel = !!id && new RegExp(`\\b${id} = (useId\\(|\`)`).test(text)
      // Handed on from this part's own caller, who is the one to give the key.
      let owner: ts.Node = node
      while (owner.parent && !ts.isFunctionDeclaration(owner)) owner = owner.parent
      const handedOn =
        !!id &&
        ts.isFunctionDeclaration(owner) &&
        owner.parameters.some((p) => new RegExp(`\\b${id}\\b`).test(p.name.getText()))
      if (id && !aLabel && !handedOn && /^[\w.!]+$/.test(id) && keeping.includes(tag) && !attribute(node, 'key')) {
        found.add(`${file} · <${tag}> · keeps what was typed for the last one: give it key={${id}}`)
      }
    }

    // A name typed to find somebody, kept in the browser's history by the page's address.
    if (ts.isJsxAttribute(node) && /^(search|value)$/.test(node.name.getText()) && node.initializer) {
      const box = node.parent.parent as Jsx
      const typed =
        node.name.getText() === 'search'
          ? /\bvalue:\s*(\w+)/.exec(node.initializer.getText())?.[1]
          : box.tagName.getText() === 'SearchBox'
            ? /^\{(\w+)\}$/.exec(node.initializer.getText())?.[1]
            : undefined
      if (typed && inAddress.has(typed))
        found.add(`${file} · ${typed} · what was typed to find somebody is in the address: hold it with useState`)
    }

    // The first match of a search, taken without the person seeing which it was.
    if (ts.isElementAccessExpression(node) && node.argumentExpression.getText() === '0') {
      const from = node.expression.getText().replace(/[?!]+$/, '')
      let body: ts.Node = node
      while (body.parent && !ts.isFunctionLike(body)) body = body.parent
      let searches = false
      visit(body, (inner) => {
        if (
          (ts.isPropertyAssignment(inner) || ts.isShorthandPropertyAssignment(inner)) &&
          inner.name.getText() === 'search'
        )
          searches = true
      })
      if (from.endsWith('.data') && searches && ts.isFunctionLike(body))
        found.add(`${file} · ${from}[0] · the first match nobody saw: let the person choose, with RecordPicker`)
    }

    // One call built on the answer to another, which stands while the boxes behind it change.
    if (calls(node, 'useMutation'))
      visit(node, (inner) => {
        if (
          ts.isPropertyAccessExpression(inner) &&
          inner.name.text === 'data' &&
          ts.isIdentifier(inner.expression) &&
          mutations.has(inner.expression.text)
        )
          found.add(`${file} · ${inner.getText()} · an answer to earlier boxes: read it through answerFor`)
      })
  })
  return [...found]
}

describe('forms', () => {
  it('fill in what is known, bring up the right keyboard, and act only on what is on the screen', () => {
    const pages = files('src').map((file) => [file.replaceAll('\\', '/'), readFileSync(file, 'utf8')] as const)
    // The shared controls keep a little too (an open list, a question asked), which is about nobody.
    const keeping = keepers(...pages.filter(([file]) => !file.startsWith('src/components/')).map(([, text]) => text))
    const found = pages.flatMap(([file, text]) => problems(file, text, keeping))
    const listed = Object.entries(notYet)

    expect(found.filter((problem) => !(problem in notYet))).toEqual([])
    expect(listed.filter(([, why]) => why.trim() === '').map(([entry]) => `${entry}: listed without a reason`)).toEqual(
      [],
    )
    expect(
      listed.filter(([entry]) => !found.includes(entry)).map(([entry]) => `${entry}: mended or gone; remove the entry`),
    ).toEqual([])
  })

  it('are caught when they do not', () => {
    const page = `
      const check = useMutation({ mutationFn: () => ask({ bsb }) })
      const save = useMutation({ mutationFn: () => keep({ id: check.data!.id }) })
      const receive = useMutation({ mutationFn: async () => {
        const found = await call(client.GET('/people', { params: { query: { search: holder } } }))
        const party = found.data?.[0]
        return party
      } })
      const latest = rows.data[0]
      export const Page = () => <>
        <Field label="Email"><Input value={a} /></Field>
        <Field label="Postcode"><Input autoComplete="postal-code" /></Field>
        <Field label="BSB"><DigitsInput value={b} onValueChange={c} /></Field>
        <Field label="Amount"><Input inputMode="decimal" /></Field>
        <Field label="Reason for the address change"><Input /></Field>
        <Field label="Email me"><Input type="checkbox" /></Field>
        <Field label="Your mobile"><Input autoComplete="tel" inputMode="tel" /></Field>
      </>`

    expect(problems('page.tsx', page)).toEqual([
      'page.tsx · check.data · an answer to earlier boxes: read it through answerFor',
      'page.tsx · found.data[0] · the first match nobody saw: let the person choose, with RecordPicker',
      'page.tsx · Email · no autoComplete: name what it is, or "off" at a counter',
      'page.tsx · Postcode · no number pad: MoneyInput, DigitsInput or inputMode',
    ])
  })

  const caught: [string, string, string[]][] = [
    [
      'a form of its own whose button goes grey in silence',
      `const P = () => <form onSubmit={go}><Button type="submit" disabled={!ready}>Save</Button></form>`,
      [
        'page.tsx · <form> · a form of its own: use Form, which answers, asks and sends once',
        'page.tsx · Save · goes grey without a word: use Form',
      ],
    ],
    [
      'boxes and a main button with no form',
      `const P = () => <><Field label="Notes"><Textarea /></Field><Button variant="primary" onClick={go}>Save</Button></>
       const Q = () => <Form values={v} onSubmit={s} action="Go"><Input /><Button variant="primary" onClick={b}>B</Button></Form>
       const R = () => <Button variant="primary" onClick={go}>Open</Button>`,
      ['page.tsx · Save · boxes with no form: use Form'],
    ],
    [
      'an id typed by hand',
      `const P = () => <><Field label="Customer ID"><Input /></Field><Field label="Paid by"><Input /></Field></>`,
      ['page.tsx · Customer ID · an id typed by hand: let the person find it by name, with RecordPicker'],
    ],
    [
      'none said of a list that may not have been read',
      `const P = () => (bills.data ?? []).length === 0 ? <EmptyState title="No bills" /> : null
       const Q = () => { const rows = notes.data ?? []; return rows.length === 0 ? <EmptyState title="None" /> : null }
       const R = () => <>{acts.error ? <Oops /> : null}{acts.data.length === 0 ? <EmptyState title="None" /> : null}</>`,
      [
        'page.tsx · bills · says none when it was not read: use RecordList, or look at bills.error',
        'page.tsx · notes · says none when it was not read: use RecordList, or look at notes.error',
      ],
    ],
    [
      'a list cut short in silence',
      `const load = async () => (await call(client.GET('/claims', { params: { query: { pageSize: 50 } } }))).data
       const newest = async () => (await call(client.GET('/claims', { params: { query: { pageSize: 1 } } }))).data
       const useAll = () => everyPage((page) => call(client.GET('/bills', { params: { query: { page, pageSize: 200 } } })))
       const useSome = () => usePaged({ queryFn: (page) => call(client.GET('/acts', { params: { query: { page, pageSize: 9 } } })) })`,
      ['page.tsx · /claims · cut short in silence: usePaged with RecordList, or everyPage'],
    ],
    [
      'something undone at one press',
      `const undo = () => call(client.POST('/payments/{id}/reversal', { params }))
       const pay = () => call(client.POST('/payments', { body }))`,
      ['page.tsx · /payments/{id}/reversal · cannot be taken back and is not asked about: use ConfirmButton'],
    ],
    [
      'a name typed to find somebody, left in the address',
      `const P = () => { const [find, setFind] = useAddress('find'); const [name, setName] = useState('')
         const [state, setState] = useAddress('state')
         return <><RecordList list={l} search={{ label: 'Find', value: find, onChange: setFind }} /><SearchBox value={find} />
           <RecordList list={l} search={{ label: 'Find', value: name, onChange: setName }} /><Select value={state} /></> }`,
      ['page.tsx · find · what was typed to find somebody is in the address: hold it with useState'],
    ],
    [
      'an empty box sent as zero',
      `const save = () => call(client.POST('/loans/{id}/repayments', { params: { path: { id: Number(id) } }, body: {
         amount: Number(typed), fee: Number(fee || 0), interest: amountSent(interest), version: Number(loan.version) } }))`,
      [
        'page.tsx · amount · an empty box is sent as zero: amountSent',
        'page.tsx · fee · an empty box is sent as zero: amountSent',
      ],
    ],
    [
      'a panel that keeps what was typed about the record before it',
      `function Loan({ id }) { const [amount, setAmount] = useState(''); return <Pay amount={amount} loanId={id} /> }
       function Pay({ loanId }) { const pay = useMutation({ mutationFn: () => send(loanId) }); return null }
       function Name({ id }) { return <p>{id}</p> }
       function Outer({ id }) { return <section><Pay key={id} loanId={id} /></section> }
       const P = () => <><Loan id={selected} /><Loan key={selected} id={selected} /><Name id={selected} /><Outer id={selected} /><Input id="x" /></>`,
      [
        'page.tsx · <Loan> · keeps what was typed for the last one: give it key={selected}',
        'page.tsx · <Outer> · keeps what was typed for the last one: give it key={selected}',
      ],
    ],
    [
      'a page taken away by a read that failed after it was shown',
      `const P = () => { if (x.error || !x.data) return <EmptyState title="Not found" />; return <Page /> }
       const Q = () => { if (y.isError) { return <Oops /> } return <Page /> }
       const R = () => z.error ? <Oops /> : <Page />
       const S = () => { if (a.error && !a.data) return <Oops />; if (b.error?.status === 409) return <Two />
         const held = heldIn(c); if (!held) return <NoRecord read={c} />
         if (!d) return <div>{e.error ? <Oops /> : <Wait />}</div>
         return <>{f.error ? <Oops /> : null}{g.data ? <G /> : g.error ? <Oops /> : <Wait />}</> }`,
      [
        'page.tsx · x · one lost answer takes away what is held, and what is typed: use heldIn and NoRecord',
        'page.tsx · y · one lost answer takes away what is held, and what is typed: use heldIn and NoRecord',
        'page.tsx · z · one lost answer takes away what is held, and what is typed: use heldIn and NoRecord',
      ],
    ],
    [
      'nothing undone by the shared question',
      `const undo = () => call(client.DELETE('/payments/{id}', { params }))
       const P = () => <ConfirmButton who={w} amount={a} onConfirm={undo}>Undo</ConfirmButton>`,
      [],
    ],
  ]
  it('are caught in a card as well as in a page', () => {
    const card = `const P = () => x.isError ? <Oops /> : <Card />`
    expect(problems('src/components/a-card.tsx', card)).toHaveLength(1)
    expect(problems('src/components/ui/a-control.tsx', card)).toEqual([])
  })
  it.each(caught)('catch %s', (_, page, expected) => {
    expect(problems('page.tsx', page)).toEqual(expected)
  })
})
