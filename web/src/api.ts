import type { BasketRef } from './basketLink'

export type Product = { barcode: string; name: string; manufacturer: string | null; imageUrl: string | null; chains: number; minPrice: number; maxPrice: number }
export type SearchResult = { products: Product[]; corrected: string | null; narrow: string[] }
export type BasketItem = { barcode: string; name: string; manufacturer: string | null; imageUrl: string | null; quantity: number }
export type Store = { id: number; chainId: string; chain: string; clubName: string | null; name: string; address: string | null; pricesAsOf: string }
export type Promo = { description: string; quantity: number; amount: number; times: number; saving: number; clubOnly: boolean }
export type StoreTotal = { store: Store; rank: number; total: number; missing: string[]; prices: Record<string, number>; promos: Promo[] }

export class ApiError extends Error {
  constructor(readonly status: number) {
    super(`The server answered ${status}`)
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(`/api${path}`, init)
  if (!response.ok) throw new ApiError(response.status)
  return response.status === 204 ? (undefined as T) : response.json()
}

const item = (basket: BasketRef, barcode: string) => `/baskets/${encodeURIComponent(basket.id)}/items/${encodeURIComponent(barcode)}`

export const api = {
  search: (q: string, signal: AbortSignal) => request<SearchResult>(`/products?q=${encodeURIComponent(q)}`, { signal }),
  createBasket: () => request<Required<BasketRef>>('/baskets', { method: 'POST' }),
  items: (id: string) => request<BasketItem[]>(`/baskets/${encodeURIComponent(id)}`),
  compare: (id: string, clubs: string[]) =>
    request<StoreTotal[]>(`/baskets/${encodeURIComponent(id)}/comparison?${new URLSearchParams(clubs.map((c) => ['clubs', c]))}`),
  setQuantity: (basket: BasketRef, barcode: string, quantity: number) =>
    request<void>(item(basket, barcode), {
      method: quantity > 0 ? 'PUT' : 'DELETE',
      headers: { 'Content-Type': 'application/json', 'X-Edit-Token': basket.editToken ?? '' },
      body: quantity > 0 ? JSON.stringify({ quantity }) : undefined,
    }),
}
