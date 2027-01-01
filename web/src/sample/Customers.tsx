import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Users } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'
import { Button } from '@/components/ui/button'
import { ConfirmButton } from '@/components/ui/confirm'
import { NoRecord } from '@/components/ui/not-read'
import { Panel } from '@/components/ui/panel'
import { Card, DataTable, Skeleton, Td, Th, Tr } from '@/components/ui/primitives'
import { RecordList } from '@/components/ui/record-list'
import { useAddress } from '@/lib/address'
import { call, client } from '@/lib/api'
import { day } from '@/lib/format'
import { heldIn } from '@/lib/held'
import { usePaged } from '@/lib/paged'
import { type Customer, readCustomers } from './customer'

export function Customers() {
  const [find, setFind] = useState('')
  const [chosen, choose] = useAddress('customer', { back: true })
  const list = usePaged<Customer>({
    queryKey: ['customers', 'list', find],
    queryFn: (page) => readCustomers(page, find),
  })
  return (
    <>
      <Card className="p-5">
        <h2 className="font-display text-xl">The customers</h2>
        <p className="mt-1 mb-3 text-sm text-ink-secondary">
          Which one is open is in the page's address, so Back, a reload and a link keep it. The name searched for is
          not: an address is kept in the browser's history.
        </p>
        <RecordList
          list={list}
          search={{ label: 'Find a customer by name or email', value: find, onChange: setFind }}
          none={{ icon: Users, title: 'No customers yet', description: 'One created above shows here.' }}
        >
          {(rows) => (
            <DataTable data-testid="customers">
              <thead>
                <Tr>
                  <Th>Name</Th>
                  <Th>Email</Th>
                  <Th>{''}</Th>
                </Tr>
              </thead>
              <tbody>
                {rows.map((customer) => (
                  <Tr key={customer.id}>
                    <Td className="font-medium">{customer.name}</Td>
                    <Td>{customer.email}</Td>
                    <Td align="right">
                      <Button size="sm" variant="ghost" onClick={() => choose(String(customer.id))}>
                        Open
                      </Button>
                    </Td>
                  </Tr>
                ))}
              </tbody>
            </DataTable>
          )}
        </RecordList>
      </Card>
      {chosen ? <OneCustomer key={chosen} id={Number(chosen)} onClose={() => choose('')} /> : null}
    </>
  )
}

function OneCustomer({ id, onClose }: { id: number; onClose: () => void }) {
  const queryClient = useQueryClient()
  const customer = useQuery({
    queryKey: ['customers', 'one', id],
    queryFn: () => call(client.GET('/api/v1/customers/{id}', { params: { path: { id } } })),
  })
  const c = heldIn(customer)
  const remove = async () => {
    await call(client.DELETE('/api/v1/customers/{id}', { params: { path: { id } } }))
    toast.success('Customer deleted')
    onClose()
    void queryClient.invalidateQueries({ queryKey: ['customers'] })
  }
  return (
    <Panel title={c?.name ?? 'Customer'} onClose={onClose} data-testid="one-customer">
      {customer.isPending ? (
        <Skeleton />
      ) : !c ? (
        <NoRecord read={customer} title="Customer not found">
          The customer could not be read.
        </NoRecord>
      ) : (
        <div className="flex flex-wrap items-center justify-between gap-3 text-sm">
          <p>
            {c.email}, a customer since {day(c.dateCreated)}
          </p>
          <ConfirmButton
            who={c.name}
            amount={null}
            consequence="The customer is gone for good. One with orders cannot be deleted."
            action="Delete the customer"
            keep="Keep the customer"
            onConfirm={remove}
          >
            Delete
          </ConfirmButton>
        </div>
      )}
    </Panel>
  )
}
