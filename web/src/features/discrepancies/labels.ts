import type { DiscrepancyType } from './api'

export const discrepancyTypeLabels: Record<DiscrepancyType, string> = {
  PriceDifference: 'Precio distinto',
  StockShortage: 'Stock insuficiente',
  InactiveProduct: 'Producto descontinuado',
  ClosedShift: 'Llegó con el turno cerrado',
}

/** What the owner can do about each kind: the sale itself is already recorded and is not changed. */
export const discrepancyAdvice: Record<DiscrepancyType, string> = {
  PriceDifference:
    'La venta quedó con el precio que se cobró. Si el precio del catálogo es el correcto, no hay nada que corregir: el equipo tenía el precio anterior mientras estuvo sin conexión.',
  StockShortage:
    'Otra caja vendió lo mismo mientras este equipo estaba sin conexión, o el stock del sistema no coincidía con el estante. Cuente el producto y ajuste el lote desde el catálogo.',
  InactiveProduct: 'Se vendió un producto descontinuado mientras el equipo no tenía conexión. Revise si hay que reactivarlo.',
  ClosedShift:
    'El efectivo de esta venta no estaba en lo esperado del cierre: explica una diferencia de ese valor en el conteo del turno.',
}

/** "1 inconsistencia por revisar", "3 inconsistencias por revisar". */
export function describePending(count: number): string {
  if (count === 0) return 'No hay inconsistencias por revisar.'
  return count === 1 ? '1 inconsistencia por revisar' : `${count} inconsistencias por revisar`
}
