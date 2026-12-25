import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { UnsavedQuestion } from '@/components/unsaved-question'
import { ApiError } from '@/lib/api'
import { ConfirmButton } from './confirm'
import { Dialog } from './dialog'
import { Field, Input } from './field'
import { Form } from './form'
import { Panel } from './panel'

const blocker = vi.hoisted(() => ({ status: 'idle' as string, proceed: vi.fn(), reset: vi.fn(), options: {} as never }))
vi.mock('@tanstack/react-router', () => ({
  useBlocker: (options: never) => {
    blocker.options = options
    return blocker
  },
}))
afterEach(() => {
  blocker.status = 'idle'
})

function Page({ kind }: { kind: 'form' | 'words' | 'dialog' }) {
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const form = (
    <Form values={{ name }} onSubmit={() => Promise.resolve()} action="Save" data-testid="form">
      <Field label="Name" name="name">
        <Input value={name} onChange={(e) => setName(e.target.value)} />
      </Field>
    </Form>
  )
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>
        Open
      </button>
      {kind === 'dialog' ? (
        <Dialog open={open} onOpenChange={setOpen} title="A dialog">
          {form}
        </Dialog>
      ) : open ? (
        <Panel title="A panel" onClose={() => setOpen(false)}>
          {kind === 'form' ? form : <p>Read me</p>}
        </Panel>
      ) : null}
      <UnsavedQuestion />
    </>
  )
}
const open = () => userEvent.click(screen.getByRole('button', { name: 'Open' }))
const shown = (name: string) => screen.queryByRole(name === 'A panel' ? 'region' : 'dialog', { name })

describe('what opens on a page', () => {
  it.each([
    ['above the screen', { top: -900, bottom: -700 }, true],
    ['below it', { top: 794, bottom: 1200 }, true],
    ['in view already', { top: 100, bottom: 300 }, false],
  ])('comes to the person when it is %s', async (_, box, moved) => {
    const scrolled = vi.fn()
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(box as DOMRect)
    HTMLElement.prototype.scrollIntoView = scrolled
    render(<Page kind="words" />)
    await open()
    expect(scrolled.mock.contexts.includes(shown('A panel'))).toBe(moved)
    vi.restoreAllMocks()
    Reflect.deleteProperty(HTMLElement.prototype, 'scrollIntoView')
  })

  it.each([
    ['form', 'A panel'],
    ['words', 'A panel'],
    ['dialog', 'A dialog'],
  ] as const)('takes the focus and gives it back: %s', async (kind, name) => {
    render(<Page kind={kind} />)
    await open()
    if (kind === 'words') expect(shown(name)).toHaveFocus()
    else expect(screen.getByRole('textbox')).toHaveFocus()

    await userEvent.keyboard('{Escape}')
    await waitFor(() => expect(shown(name)).not.toBeInTheDocument())
    await waitFor(() => expect(screen.getByRole('button', { name: 'Open' })).toHaveFocus())
  })

  it.each([
    ['form', 'A panel'],
    ['dialog', 'A dialog'],
  ] as const)('asks before typing is thrown away: %s', async (kind, name) => {
    render(<Page kind={kind} />)
    await open()
    await userEvent.type(screen.getByRole('textbox'), 'Kim{Escape}')
    await userEvent.click(await screen.findByRole('button', { name: 'Go back to it' }))
    await waitFor(() => expect(screen.queryByText('Leave without saving?')).not.toBeInTheDocument())
    expect(screen.getByRole('textbox')).toHaveValue('Kim')

    await userEvent.keyboard('{Escape}')
    await userEvent.click(await screen.findByRole('button', { name: 'Leave and lose it' }))
    await waitFor(() => expect(shown(name)).not.toBeInTheDocument())
  })

  it('asks before another page, Back or the closing of the tab takes a typed form away', async () => {
    const { rerender } = render(<Page kind="form" />)
    const options = () => blocker.options as { shouldBlockFn: () => boolean; enableBeforeUnload: () => boolean }
    await open()
    expect(options().shouldBlockFn()).toBe(false)
    await userEvent.type(screen.getByRole('textbox'), 'Kim')
    expect(options().shouldBlockFn()).toBe(true)
    expect(options().enableBeforeUnload()).toBe(true)

    blocker.status = 'blocked'
    rerender(<Page kind="form" />)
    await userEvent.click(screen.getByRole('button', { name: 'Leave and lose it' }))
    expect(blocker.proceed).toHaveBeenCalledOnce()
    expect(blocker.reset).not.toHaveBeenCalled()
  })
})

describe('ConfirmButton', () => {
  const ask = (onConfirm: (reason: string) => Promise<unknown>, reason?: string) =>
    render(
      <ConfirmButton
        who="Kim Berley"
        amount="$280.00"
        consequence="Her payment is taken back."
        action="Reverse the payment"
        reason={reason}
        onConfirm={onConfirm}
      >
        Reverse
      </ConfirmButton>,
    )

  it('names the person and the amount, starts on keeping it, and does nothing until told', async () => {
    const onConfirm = vi.fn(() => Promise.resolve())
    ask(onConfirm)
    await userEvent.click(screen.getByRole('button', { name: 'Reverse' }))
    const dialog = screen.getByRole('dialog', { name: 'Reverse the payment?' })
    expect(dialog).toHaveTextContent('Kim Berley$280.00Her payment is taken back.')
    expect(screen.getByRole('button', { name: 'Keep it' })).toHaveFocus()
    await userEvent.keyboard('{Enter}')
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(onConfirm).not.toHaveBeenCalled()

    await userEvent.click(screen.getByRole('button', { name: 'Reverse' }))
    await userEvent.dblClick(screen.getByRole('button', { name: 'Reverse the payment' }))
    expect(onConfirm).toHaveBeenCalledOnce()
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
  })

  it('asks for what else it needs, and does not go on while that is wrong', async () => {
    const onConfirm = vi.fn(() => Promise.resolve())
    render(
      <ConfirmButton
        who="Kim"
        amount={null}
        consequence="It goes."
        action="Void it"
        also={{
          values: { day: '' },
          problems: { day: 'Give the day.' },
          boxes: (
            <Field label="Day" name="day">
              <Input value="" readOnly={false} onChange={() => {}} />
            </Field>
          ),
        }}
        onConfirm={onConfirm}
      >
        Void
      </ConfirmButton>,
    )
    await userEvent.click(screen.getByRole('button', { name: 'Void' }))
    await userEvent.click(screen.getByRole('button', { name: 'Void it' }))
    expect(screen.getByText('Give the day.')).toBeInTheDocument()
    expect(onConfirm).not.toHaveBeenCalled()
  })

  it('will not go on without the reason it asks for, and stays open when it is refused', async () => {
    const onConfirm = vi.fn(() =>
      Promise.reject(new ApiError(409, { detail: 'The payment is reversed already.' }, null)),
    )
    ask(onConfirm, 'Why')
    await userEvent.click(screen.getByRole('button', { name: 'Reverse' }))
    expect(screen.getByRole('textbox', { name: /^Why/ })).toHaveFocus()
    await userEvent.keyboard('{Enter}')
    expect(onConfirm).not.toHaveBeenCalled()
    expect(screen.getByText('Say why. It is kept with the record.')).toBeInTheDocument()

    await userEvent.type(screen.getByRole('textbox', { name: /^Why/ }), ' Paid twice {Enter}')
    expect(await screen.findByText('The payment is reversed already.')).toBeInTheDocument()
    expect(onConfirm).toHaveBeenCalledExactlyOnceWith('Paid twice')
    expect(screen.getByRole('textbox', { name: /^Why/ })).toHaveValue(' Paid twice ')
  })
})
