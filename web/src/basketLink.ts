/** Without an edit token the basket can only be viewed. */
export type BasketRef = { id: string; editToken?: string }

// Everything sits after the #, which browsers never send to a server, so links stay out of access logs.
export function parseLink(hash: string): BasketRef | null {
  const match = /^#\/basket\/([\w-]+)(?:\/([\w-]+))?$/.exec(hash)
  return match ? { id: match[1]!, editToken: match[2] } : null
}

export function makeLink(basket: BasketRef, origin: string): string {
  return `${origin}/#/basket/${basket.id}${basket.editToken ? `/${basket.editToken}` : ''}`
}

const KEY = 'salzol.basket'

export function loadOwn(): BasketRef | null {
  try {
    const saved = JSON.parse(localStorage.getItem(KEY) ?? 'null')
    return typeof saved?.id === 'string' && typeof saved.editToken === 'string' ? saved : null
  } catch {
    return null // storage can be blocked or hold something old; start fresh
  }
}

export function saveOwn(basket: BasketRef | null) {
  try {
    if (basket) localStorage.setItem(KEY, JSON.stringify(basket))
    else localStorage.removeItem(KEY)
  } catch {
    // The basket still works until the tab closes.
  }
}
