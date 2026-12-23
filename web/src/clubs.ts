const KEY = 'zolkan.clubs'

/** The chains whose club this shopper belongs to. Kept in the browser, so a shared basket never reveals it. */
export function loadClubs(): string[] {
  try {
    const saved: unknown = JSON.parse(localStorage.getItem(KEY) ?? '[]')
    return Array.isArray(saved) ? saved.filter((id) => typeof id === 'string') : []
  } catch {
    return []
  }
}

export function saveClubs(chainIds: string[]) {
  try {
    localStorage.setItem(KEY, JSON.stringify(chainIds))
  } catch {
    // The choice still counts until the tab closes.
  }
}
