import { createContext, useContext } from 'react'

export const FormErrors = createContext<(name: string) => string | undefined>(() => undefined)

export function useFormError(name: string | undefined) {
  const errorOf = useContext(FormErrors)
  return name ? errorOf(name) : undefined
}
