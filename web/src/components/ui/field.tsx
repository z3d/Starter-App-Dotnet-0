import { Children, cloneElement, type ComponentProps, isValidElement, type ReactNode } from 'react'
import { cn } from '@/lib/utils'
import { useFormError } from './form-errors'

export function Field({
  label,
  error: given,
  children,
  hint,
  name,
}: {
  label: string
  error?: string
  hint?: string
  // The box's name in the Form around it, which then says here what is wrong with it.
  name?: string
  children: ReactNode
}) {
  const told = useFormError(name)
  const error = given ?? told
  const box = Children.count(children) === 1 && isValidElement<{ 'aria-invalid'?: boolean }>(children) ? children : null
  return (
    <label className="block space-y-1.5 text-sm" data-field={name}>
      <span className="font-medium text-ink">{label}</span>
      {box && error ? cloneElement(box, { 'aria-invalid': true }) : children}
      {hint && !error ? <span className="block text-xs text-ink-tertiary">{hint}</span> : null}
      {error ? (
        <span role="alert" className="block text-xs text-negative">
          {error}
        </span>
      ) : null}
    </label>
  )
}

export function Fieldset({ legend, children, className }: { legend: string; children: ReactNode; className?: string }) {
  return (
    <fieldset className={cn('space-y-4 border-t border-line pt-5', className)}>
      <legend className="pr-3 text-2xs font-medium tracking-[0.08em] text-ink-tertiary uppercase">{legend}</legend>
      {children}
    </fieldset>
  )
}

const control =
  'w-full rounded-md border border-line bg-surface px-3 py-2 text-sm text-ink placeholder:text-ink-tertiary transition-[border-color,box-shadow] duration-150 hover:border-line-strong focus:border-accent focus:outline-none focus:ring-2 focus:ring-focus disabled:opacity-50 aria-invalid:border-negative'

export function Input({ className, ...props }: ComponentProps<'input'>) {
  return <input className={cn(control, props.type === 'number' && 'tnum', className)} {...props} />
}

export function Select({ className, ...props }: ComponentProps<'select'>) {
  return <select className={cn(control, 'select-chevron', className)} {...props} />
}

export function Textarea({ className, ...props }: ComponentProps<'textarea'>) {
  return <textarea className={cn(control, 'min-h-24 resize-y', className)} {...props} />
}

export function Checkbox({ label, className, ...props }: ComponentProps<'input'> & { label: ReactNode }) {
  return (
    <label className={cn('inline-flex cursor-pointer items-center gap-2 text-sm text-ink', className)}>
      <input type="checkbox" className="size-4 accent-accent" {...props} />
      {label}
    </label>
  )
}
