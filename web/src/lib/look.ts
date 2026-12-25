import { useEffect, useRef, useState } from 'react'

const boxes = 'input:not([type=hidden]), select, textarea'

export function reveal(element: Element | null | undefined) {
  if (!element?.scrollIntoView) return
  const { top, bottom } = element.getBoundingClientRect()
  if (top < 0) element.scrollIntoView({ block: 'start' })
  else if (bottom > window.innerHeight)
    element.scrollIntoView({ block: bottom - top > window.innerHeight ? 'start' : 'nearest' })
}

const usable = (box: HTMLElement) => !box.matches(':disabled, [readonly], [aria-hidden=true]')

export function firstEmptyBox(within: HTMLElement): HTMLElement | undefined {
  const all = [...within.querySelectorAll<HTMLInputElement>(boxes)].filter(usable)
  return all.find((box) => box.type !== 'checkbox' && box.type !== 'radio' && box.value === '') ?? all[0]
}

export function focusOn(element: HTMLElement | null | undefined) {
  if (!element) return
  element.focus({ preventScroll: true })
  reveal(element)
}

export const boxIn = (field: HTMLElement) => field.querySelector<HTMLElement>(boxes)

// Where the focus was when this opened, given back when it closes unless the person has already moved on.
export function useOpener() {
  const [opener] = useState(() => (document.activeElement instanceof HTMLElement ? document.activeElement : null))
  return () => {
    const lost = !document.activeElement || document.activeElement === document.body
    if (lost && opener?.isConnected) focusOn(opener)
  }
}

export function useAppears<T extends HTMLElement>() {
  const ref = useRef<T>(null)
  const giveBack = useRef(useOpener())
  useEffect(() => {
    const element = ref.current
    const back = giveBack.current
    if (element && !element.contains(document.activeElement)) element.focus({ preventScroll: true })
    reveal(element)
    return back
  }, [])
  return ref
}
