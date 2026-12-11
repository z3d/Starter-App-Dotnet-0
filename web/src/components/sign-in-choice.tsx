import { useEffect, useState } from 'react'
import { FullPageStatus } from '@/components/full-page-status'
import { Button } from '@/components/ui/button'
import { signIn } from '@/lib/auth'
import { type SignInIssuer, signInIssuers } from '@/lib/sign-in-issuers'

// Signs in straight away when there is one way to, as it always did; with several, the person picks.
export function SignInChoice({ returnTo }: { returnTo?: string }) {
  const [issuers, setIssuers] = useState<SignInIssuer[] | null>(null)

  useEffect(() => {
    let current = true
    void signInIssuers().then((found) => {
      if (!current) return
      if (found.length > 1) setIssuers(found)
      else signIn(returnTo)
    })
    return () => {
      current = false
    }
  }, [returnTo])

  if (!issuers) return <FullPageStatus title="Redirecting to sign in…" />

  return (
    <main className="flex min-h-svh items-center justify-center bg-canvas p-6 text-ink">
      <div className="max-w-sm text-center">
        <p className="font-display text-2xl">Sign in</p>
        <p className="mt-2 text-sm text-ink-secondary">Choose how you sign in.</p>
        <div className="mt-4 flex flex-col gap-2">
          {issuers.map((issuer) => (
            <Button key={issuer.name} onClick={() => signIn(returnTo, {}, issuer.name)}>
              {issuer.displayName}
            </Button>
          ))}
        </div>
      </div>
    </main>
  )
}
