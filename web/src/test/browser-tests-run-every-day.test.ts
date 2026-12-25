/// <reference types="node" />
import { existsSync, readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import ts from 'typescript'
import { expect, it } from 'vitest'

// A browser test that leaves itself out on some days passes on them having looked at nothing, and the fault is found on another day. It makes
// what it needs instead: opens the shop, books the next open day, sets the clock.

// What a run is told from outside, and does not change with the day.
const fixed = /^!?\(?(browserName|isMobile|hasTouch|channel)\b/

const isTest = (call: ts.CallExpression) => /^(test|it)(\.(only|slow))?$/.test(call.expression.getText())

function leftOut(file: string, text: string): string[] {
  const source = ts.createSourceFile(file, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TS)
  const found: string[] = []
  const visit = (node: ts.Node) => {
    if (ts.isCallExpression(node) && /^(test|it)(\.describe)?\.(skip|fixme)$/.test(node.expression.getText())) {
      const first = node.arguments[0]?.getText() ?? ''
      if (!fixed.test(first)) found.push(`${file} · ${first.slice(0, 60) || 'the whole test'} · leaves the test out`)
    }
    if (ts.isReturnStatement(node)) {
      let around: ts.Node = node.parent
      while (around.parent && !ts.isFunctionLike(around)) around = around.parent
      if (around.parent && ts.isCallExpression(around.parent) && isTest(around.parent))
        found.push(`${file} · ${around.parent.arguments[0]!.getText().slice(0, 60)} · returns before it has looked`)
    }
    ts.forEachChild(node, visit)
  }
  visit(source)
  return found
}

const specs = (dir: string): string[] =>
  readdirSync(dir, { withFileTypes: true }).flatMap((entry) =>
    entry.isDirectory() ? specs(join(dir, entry.name)) : entry.name.endsWith('.spec.ts') ? [join(dir, entry.name)] : [],
  )

it('every browser test runs whatever the day or the hour', () => {
  const files = existsSync('e2e') ? specs('e2e') : []
  expect(files.length).toBeGreaterThan(0)
  expect(files.flatMap((file) => leftOut(file, readFileSync(file, 'utf8')))).toEqual([])
})

it('is caught leaving itself out', () => {
  const spec = `
    test('the front desk', async ({ page }) => {
      const closed = await closedToday()
      test.skip(closed !== null, 'closed today')
      await page.goto('/')
    })
    test('the evening', async () => { if (new Date().getHours() < 17) return; await look() })
    test.fixme('later', async () => {})
    test.describe.skip('a season', () => {})
    test('one engine', async ({ browserName }) => { test.skip(browserName !== 'chromium', 'uses its printing'); await look() })
    test('a helper may return', async () => { const read = async () => { return 1 }; await read() })
    const find = () => { if (!row) return null; return row }`
  expect(leftOut('desk.spec.ts', spec)).toEqual([
    'desk.spec.ts · closed !== null · leaves the test out',
    "desk.spec.ts · 'the evening' · returns before it has looked",
    "desk.spec.ts · 'later' · leaves the test out",
    "desk.spec.ts · 'a season' · leaves the test out",
  ])
})
