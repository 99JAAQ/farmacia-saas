import { useQuery } from '@tanstack/react-query'
import { useAuth } from '@/features/auth/useAuth'
import { withKeptCopy } from '@/lib/offline/keptCopy'
import { getPharmacy, pharmacyKeys } from './api'

/**
 * The current pharmacy, loaded once per session (the layout asks for it, so it is already cached when a ticket is
 * printed). The platform administrator has no pharmacy, so it does not ask.
 */
export function usePharmacy() {
  const { user } = useAuth()
  return useQuery({
    queryKey: pharmacyKeys.current,
    // Without internet, the copy kept last time: a ticket printed offline still carries the pharmacy's name and NIT.
    queryFn: ({ signal }) => withKeptCopy(`pharmacy:${user?.pharmacyId}`, () => getPharmacy(signal)),
    networkMode: 'always',
    enabled: user?.pharmacyId != null,
    staleTime: 10 * 60 * 1000,
  })
}
