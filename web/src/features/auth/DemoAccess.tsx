import { useMutation, useQuery } from '@tanstack/react-query'
import { Store } from 'lucide-react'
import { Alert, AlertDescription } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { ApiError } from '@/lib/api/http'
import { demoLogin, getDemoAccounts } from './api'
import { demoRoles } from './demo'
import { roleLabels } from './roles'

/**
 * The public demo's entry (ADR 0022): one button per role, no password. Shown only when the API says the demo is on
 * (it lists no accounts in every real deployment, and then this renders nothing). Once the session starts, the login page
 * itself moves on (to demoStartPath): it re-renders as soon as the session changes, before this could navigate.
 */
export function DemoAccess() {
  const accounts = useQuery({ queryKey: ['demo-accounts'], queryFn: getDemoAccounts, retry: false, staleTime: Infinity })

  const enter = useMutation({ mutationFn: demoLogin })

  if (!accounts.data?.length) return null

  return (
    <Card className="w-full max-w-sm">
      <CardHeader>
        <CardTitle className="text-lg">Conocer la demostración</CardTitle>
        <CardDescription>
          Una droguería de ejemplo con una semana de movimiento. Entre con un rol, sin contraseña. Los datos vuelven a
          empezar cada día.
        </CardDescription>
      </CardHeader>
      <CardContent className="grid gap-2">
        {enter.isError && (
          <Alert variant="destructive" role="alert">
            <AlertDescription>
              {enter.error instanceof ApiError ? enter.error.message : 'No se pudo entrar. Intente de nuevo.'}
            </AlertDescription>
          </Alert>
        )}
        {accounts.data.map((account) => {
          const info = demoRoles[account.role]
          const Icon = info?.icon ?? Store
          return (
            <Button
              key={account.role}
              variant="outline"
              className="h-auto justify-start gap-3 py-3 text-left whitespace-normal"
              disabled={enter.isPending}
              onClick={() => enter.mutate(account.role)}
            >
              <Icon className="size-5 shrink-0 text-primary" />
              <span className="grid gap-0.5">
                <span className="font-medium">
                  Entrar como {roleLabels[account.role].toLowerCase()}
                  {enter.isPending && enter.variables === account.role && '…'}
                </span>
                {info && <span className="text-xs font-normal text-muted-foreground">{info.does}</span>}
              </span>
            </Button>
          )
        })}
        {enter.isPending && (
          <p className="text-xs text-muted-foreground" role="status">
            La primera visita del día prepara los datos: puede tardar unos segundos.
          </p>
        )}
      </CardContent>
    </Card>
  )
}
