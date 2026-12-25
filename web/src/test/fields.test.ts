/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import ts from 'typescript'
import { describe, expect, it } from 'vitest'
import { notYet } from './fields-not-yet'

// What a form owes the person filling it in, read from the source of every page.

// About a person or an account: the browser is told which it is ("email", "postal-code"), or told "off" where the next person at the
// counter would be offered it. Staff typing somebody else's address want "off"; a person's own form wants the token.
const personal =
  /\b(e-?mail|phone|mobile|given names?|first name|family name|surname|last name|full name|date of birth|address|street|suburb|postcode|bsb|account number|tax file number|card number|payee's name)\b/i
const numeric = /\b(amount|bsb|account number|postcode|abn|acn|tax file number|phone|mobile)\b/i
// Words, though the label holds one of the above.
const notABox = /\b(reason|why|note|kind|type|evidence|history)\b/i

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

function problems(file: string, text: string): string[] {
  const source = ts.createSourceFile(file, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
  const found = new Set<string>()
  const mutations = new Set<string>()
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
  })

  visit(source, (node) => {
    if (
      (ts.isJsxOpeningElement(node) || ts.isJsxSelfClosingElement(node)) &&
      /^(Input|input)$/.test(node.tagName.getText())
    ) {
      const label = labelOf(node)
      const type = words(node, 'type')
      const spread = node.attributes.properties.some(ts.isJsxSpreadAttribute)
      if (!label || spread || type === 'checkbox' || type === 'radio' || type === 'file' || notABox.test(label)) return
      if (personal.test(label) && !attribute(node, 'autoComplete'))
        found.add(`${file} · ${label} · no autoComplete: name what it is, or "off" at a counter`)
      if (numeric.test(label) && !attribute(node, 'inputMode') && type !== 'number' && type !== 'tel')
        found.add(`${file} · ${label} · no number pad: MoneyInput, DigitsInput or inputMode`)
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
    const found = files('src').flatMap((file) => problems(file.replaceAll('\\', '/'), readFileSync(file, 'utf8')))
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
})
