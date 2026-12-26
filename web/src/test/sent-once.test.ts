/// <reference types="node" />
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import ts from 'typescript'
import { describe, expect, it } from 'vitest'

// A route that takes an Idempotency-Key is always sent one, and it is the one useSentOnce gives. A call without a key, or with one made at
// the press, is done twice when the first answer is lost; a key kept by hand has to be renewed by hand. Which routes take one is read from
// the client generated from the API, where the key may be left out, so the compiler says nothing.

function files(dir: string): string[] {
  return readdirSync(dir, { withFileTypes: true }).flatMap((entry) => {
    const path = join(dir, entry.name)
    if (entry.isDirectory()) return files(path)
    return /\.tsx?$/.test(entry.name) && !/\.(test|generated)\./.test(entry.name) ? [path] : []
  })
}

// "POST /api/v1/orders" for each operation of the generated client whose header may hold the key.
function takingAKey(generated: string): Set<string> {
  const source = ts.createSourceFile('api.generated.ts', generated, ts.ScriptTarget.Latest, true)
  const members = (name: string) =>
    source.statements.filter(ts.isInterfaceDeclaration).find((type) => type.name.text === name)?.members ?? []
  const named = (node: ts.TypeElement) =>
    node.name && ts.isStringLiteral(node.name) ? node.name.text : node.name?.getText()
  const keyed = new Set(
    [...members('operations')].filter((operation) => /"Idempotency-Key"\??:/.test(operation.getText())).map(named),
  )
  return new Set(
    [...members('paths')].flatMap((path) =>
      [...path.getText().matchAll(/\b(get|put|post|delete|patch): operations\["([^"]+)"\]/g)]
        .filter(([, , operation]) => keyed.has(operation))
        .map(([, method]) => `${method!.toUpperCase()} ${named(path)}`),
    ),
  )
}

const isKey = (node: ts.Node): node is ts.PropertyAssignment | ts.ShorthandPropertyAssignment =>
  (ts.isPropertyAssignment(node) || ts.isShorthandPropertyAssignment(node)) &&
  /^['"]?idempotency-?key['"]?$/i.test(node.name.getText())

function wrong(file: string, text: string, keyed: Set<string>): string[] {
  const source = ts.createSourceFile(file, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX)
  const givers = new Set<string>()
  const found: string[] = []
  const visit = (node: ts.Node, each: (node: ts.Node) => void) => {
    each(node)
    ts.forEachChild(node, (child) => visit(child, each))
  }
  const at = (node: ts.Node) => `${file}:${source.getLineAndCharacterOfPosition(node.getStart()).line + 1}`
  visit(source, (node) => {
    if (
      ts.isVariableDeclaration(node) &&
      ts.isIdentifier(node.name) &&
      node.initializer &&
      ts.isCallExpression(node.initializer) &&
      node.initializer.expression.getText() === 'useSentOnce'
    )
      givers.add(node.name.text)
  })
  // The key is the parameter of the function handed to what useSentOnce gave: once(asked, (key) => ...).
  const given = (from: ts.Node, name: string): boolean => {
    for (let node = from.parent; node; node = node.parent)
      if (ts.isArrowFunction(node) && node.parameters[0]?.name.getText() === name)
        return (
          ts.isCallExpression(node.parent) &&
          givers.has(node.parent.expression.getText()) &&
          node.parent.arguments[1] === node
        )
    return false
  }
  visit(source, (node) => {
    if (isKey(node)) {
      const value = ts.isPropertyAssignment(node) ? node.initializer : node.name
      if (!ts.isIdentifier(value) || !given(node, value.text))
        found.push(`${at(node)} · the key is not the one useSentOnce gives`)
    }
    if (ts.isCallExpression(node) && /^client\.[A-Z]+$/.test(node.expression.getText())) {
      const [path] = node.arguments
      const route = `${node.expression.getText().slice(7)} ${path && ts.isStringLiteralLike(path) ? path.text : ''}`
      let sent = false
      visit(node, (inside) => {
        if (isKey(inside)) sent = true
      })
      if (keyed.has(route) && !sent)
        found.push(`${at(node)} · ${route} takes an Idempotency-Key and is sent none: use useSentOnce`)
    }
  })
  return found
}

describe('a change that must happen once', () => {
  // Two changes under one name that say the same thing would share a key, and the second would not be done.
  it('has a name of its own', () => {
    const calls = files('src')
      .filter((path) => !path.endsWith('lib/sent-once.ts'))
      .flatMap((path) => readFileSync(path, 'utf8').match(/= useSentOnce\([^)]*\)/g) ?? [])
    const names = calls.map((call) => /\('([a-z-]+)'\)/.exec(call)?.[1])
    expect(names.length).toBeGreaterThan(0)
    expect(names).not.toContain(undefined)
    expect(new Set(names).size).toBe(names.length)
  })

  const keyed = takingAKey(readFileSync('src/lib/api.generated.ts', 'utf8'))

  it('sends the key useSentOnce gives it, wherever the API takes one', () => {
    expect(keyed.size).toBeGreaterThan(0)
    const pages = files('src').map((path) => path.replaceAll('\\', '/'))
    expect(pages.flatMap((path) => wrong(path, readFileSync(path, 'utf8'), keyed))).toEqual([])
  })

  const header = (key: string) => `client.POST('/pay', { params: { header: { 'Idempotency-Key': ${key} } }, body })`
  it.each([
    ['one left out', `const m = () => client.POST('/pay', { body })`, 1],
    ['one made at the press', `const m = () => ${header('crypto.randomUUID()')}`, 1],
    ['one kept by hand', `const [k] = useState(newKey); const m = () => ${header('k')}`, 1],
    ['another function’s parameter', `const once = useSentOnce('a'); const m = (key) => ${header('key')}`, 1],
    ['the one given', `const once = useSentOnce('a'); const m = () => once(asked, (key) => call(${header('key')}))`, 0],
    ['a route that takes none', `const m = () => client.POST('/say', { body })`, 0],
  ])('sees %s', (_, text, count) => {
    expect(wrong('page.tsx', text, new Set(['POST /pay']))).toHaveLength(count)
  })

  it('reads from the generated client which routes take one', () => {
    const generated = `export interface paths { "/pay": { get?: never; post: operations["Pay"] }; "/say": { post: operations["Say"] } }
      export interface operations { Pay: { parameters: { header?: { "Idempotency-Key"?: string } } }; Say: { parameters: { header?: never } } }`
    expect([...takingAKey(generated)]).toEqual(['POST /pay'])
  })
})
