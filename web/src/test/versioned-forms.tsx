import { screen } from '@testing-library/react'
import type { UserEvent } from '@testing-library/user-event'
import type { ReactNode } from 'react'
import { OneCustomer } from '@/sample/Customers'

// The forms that send a version, for versioned-forms.test.tsx. A derived project owns this file and lists its own; the test is the template's.
// A page that needs a session, a router or a permission to show has it mocked here, with vi.mock.

// A record as it is on file: which version, and what a box holds in it. A colleague's change moves both.
export interface OnFile {
  version: string
  held: string
}

export interface VersionedForm {
  // As it is written in the page.
  route: string
  page: () => ReactNode
  // What the page reads the record from, and the record's id as the API names it.
  read: string
  id: string | null
  // Two things the box may hold.
  held: [string, string]
  record: (now: OnFile) => unknown
  open?: (user: UserEvent) => Promise<unknown>
  // Opening it chooses something in it, which is typing.
  openingIsTyping?: true
  // Another box of the same form, typed in without touching the first.
  type: (user: UserEvent) => Promise<unknown>
  save: (user: UserEvent) => Promise<unknown>
  // What is sent for the box; undefined where the form sends no box of the record.
  sent: (body: Record<string, any>) => unknown
  // What is sent for the second of the two, where it is not the same words.
  theirs?: string
  // Its version is not the row version that a save answers with, so another save never moves it.
  ownVersion?: true
}

export const forms: VersionedForm[] = [
  {
    route: "client.PUT('/api/v1/customers/{id}'",
    page: () => <OneCustomer key={7} id={7} onClose={() => undefined} />,
    read: '/api/v1/customers/7',
    id: '7',
    held: ['Riverbend Pty Ltd', 'Riverbend Holdings'],
    record: (now) => ({
      id: 7,
      version: now.version,
      name: now.held,
      email: 'riverbend@example.test',
      dateCreated: '2026-02-01T00:00:00Z',
      isActive: true,
    }),
    open: (user) => user.click(screen.getByRole('button', { name: 'Correct the details' })),
    type: async (user) => {
      await user.clear(screen.getByLabelText(/Email/))
      await user.type(screen.getByLabelText(/Email/), 'accounts@example.test')
    },
    save: (user) => user.click(screen.getByRole('button', { name: 'Save the customer' })),
    sent: (body) => body.name,
  },
]

// Acts that send a version and have no box to type in, by route.
export const noBoxes: string[] = []

// Lines that hand a version on, from what drew the boxes to what sends it. Never one that takes it from anywhere else.
export const handsOn: RegExp[] = []

// What else the pages read. Left out, it is an empty page of a list.
export const elsewhere = (_path: string): unknown => undefined
