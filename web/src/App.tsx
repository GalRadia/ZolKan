import { useEffect, useRef, useState } from 'react'
import { api, ApiError, type BasketItem, type Product, type StoreTotal } from './api'
import { loadOwn, makeLink, parseLink, saveOwn, type BasketRef } from './basketLink'

const MAX_QUANTITY = 99

export function App() {
  const [linked, setLinked] = useState(() => parseLink(location.hash))
  const [own, setOwn] = useState(loadOwn)
  const basket = linked ?? own

  useEffect(() => {
    const onHash = () => setLinked(parseLink(location.hash))
    addEventListener('hashchange', onHash)
    return () => removeEventListener('hashchange', onHash)
  }, [])

  const keep = (created: BasketRef | null) => {
    saveOwn(created)
    setOwn(created)
  }

  return (
    <>
      <header>
        <h1>זול כאן</h1>
        <p>איפה בבת ים כל הסל עולה הכי פחות</p>
      </header>
      {/* The key resets the page when another basket's link is opened. */}
      <BasketPage key={linked?.id ?? 'own'} basket={basket} isLinked={linked !== null} onCreate={keep} onGone={() => keep(null)} />
      <footer>
        המחירים מגיעים מהקבצים שהרשתות מחויבות לפרסם. מבצעים ומוצרים במשקל לא נכללים. המחיר הקובע הוא המחיר בחנות.
      </footer>
    </>
  )
}

type PageProps = { basket: BasketRef | null; isLinked: boolean; onCreate: (b: BasketRef) => void; onGone: () => void }

function BasketPage({ basket, isLinked, onCreate, onGone }: PageProps) {
  const [items, setItems] = useState<BasketItem[] | null>(basket ? null : [])
  const [totals, setTotals] = useState<StoreTotal[]>([])
  const [error, setError] = useState<string | null>(null)
  const current = useRef(basket)
  const queue = useRef(Promise.resolve())
  const pending = useRef(0)
  const canEdit = !isLinked || Boolean(basket?.editToken)

  async function refresh() {
    const id = current.current?.id
    if (!id) return
    const [nextItems, nextTotals] = await Promise.all([api.items(id), api.compare(id)])
    if (pending.current > 1) return // a newer change is waiting and will bring fresher results
    setItems(nextItems)
    setTotals(nextTotals)
  }

  function fail(e: unknown) {
    if (e instanceof ApiError && e.status === 404 && !isLinked) {
      current.current = null
      onGone()
      setItems([])
      setTotals([])
      setError('הסל השמור כבר לא קיים. אפשר להתחיל סל חדש.')
    } else if (e instanceof ApiError && e.status === 404) {
      setItems([])
      setError('הקישור לא מוביל לסל קיים. כדאי לבקש קישור חדש ממי ששלח אותו.')
    } else if (e instanceof ApiError && e.status === 400) {
      setError('אפשר להוסיף עד 100 מוצרים לסל.')
    } else {
      setError('אין חיבור לשרת. בדקו את האינטרנט ונסו שוב.')
    }
  }

  // Changes go out one at a time, so quick taps on + cannot arrive out of order.
  function enqueue(work: () => Promise<void>) {
    pending.current++
    queue.current = queue.current
      .then(work)
      .then(refresh)
      .then(() => setError(null))
      .catch(async (e) => {
        fail(e)
        await refresh().catch(() => {}) // undo the change shown early
      })
      .finally(() => pending.current--)
  }

  useEffect(() => {
    if (current.current) enqueue(async () => {})
  }, [])

  function setQuantity(product: { barcode: string; name: string; manufacturer: string | null }, quantity: number) {
    setItems((list) => {
      const rest = (list ?? []).filter((i) => i.barcode !== product.barcode)
      if (quantity === 0) return rest
      const existing = list?.some((i) => i.barcode === product.barcode)
      return existing
        ? list!.map((i) => (i.barcode === product.barcode ? { ...i, quantity } : i))
        : [...rest, { barcode: product.barcode, name: product.name, manufacturer: product.manufacturer, quantity }]
    })
    enqueue(async () => {
      if (!current.current) {
        const { id, editToken } = await api.createBasket()
        current.current = { id, editToken }
        onCreate(current.current)
      }
      await api.setQuantity(current.current, product.barcode, quantity)
    })
  }

  const quantities = new Map(items?.map((i) => [i.barcode, i.quantity]))

  return (
    <main>
      <section className="list" aria-labelledby="list-title">
        {canEdit && (
          <Search quantities={quantities} onAdd={(p) => setQuantity(p, Math.min((quantities.get(p.barcode) ?? 0) + 1, MAX_QUANTITY))} />
        )}
        {error && <p role="alert" className="error">{error}</p>}
        <h2 id="list-title">{isLinked ? 'סל ששותף איתך' : 'הסל שלי'}</h2>
        {isLinked && <p className="note">{canEdit ? 'כל שינוי כאן נשמר לכל מי שיש לו את הקישור.' : 'אפשר לצפות בסל, לא לשנות אותו.'} <a href="#">לסל שלי</a></p>}
        {items === null ? (
          <p className="note">טוען את הסל…</p>
        ) : items.length === 0 ? (
          <p className="note">{canEdit ? 'הסל ריק. חפשו מוצר כדי להתחיל.' : 'הסל הזה ריק.'}</p>
        ) : (
          <ul className="items">
            {items.map((item) => (
              <li key={item.barcode}>
                <span className="name">{item.name}{item.manufacturer && <small>{item.manufacturer}</small>}</span>
                {canEdit ? <Stepper item={item} onChange={(q) => setQuantity(item, q)} /> : <span className="count">{item.quantity} יח׳</span>}
              </li>
            ))}
          </ul>
        )}
        {current.current && items !== null && items.length > 0 && <Share basket={current.current} />}
      </section>
      <Shelf totals={items?.length ? totals : []} items={items ?? []} />
    </main>
  )
}

function Search({ quantities, onAdd }: { quantities: Map<string, number>; onAdd: (p: Product) => void }) {
  const [text, setText] = useState('')
  const [results, setResults] = useState<Product[] | null>(null)
  const [failed, setFailed] = useState(false)
  const query = text.trim()

  useEffect(() => {
    setFailed(false)
    if (query.length < 2) {
      setResults(null)
      return
    }
    const abort = new AbortController()
    const timer = setTimeout(() => {
      api.search(query, abort.signal).then(setResults, () => {
        if (!abort.signal.aborted) setFailed(true)
      })
    }, 200)
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
  }, [query])

  return (
    <search>
      <label htmlFor="q">מה צריך לקנות?</label>
      <input id="q" type="search" value={text} onChange={(e) => setText(e.target.value)} placeholder="חלב 3%, פסטה, או ברקוד" autoComplete="off" maxLength={100} />
      <p role="status" className={results?.length === 0 || failed ? 'note' : 'hidden'}>
        {failed ? 'החיפוש נכשל. נסו שוב בעוד רגע.' : results?.length === 0 ? 'לא נמצא מוצר כזה. נסו מילה אחת, בלי גודל או מותג.' : results ? `${results.length} תוצאות` : ''}
      </p>
      {results && results.length > 0 && !failed && (
        <ul className="results">
          {results.map((p) => (
            <li key={p.barcode}>
              <button type="button" onClick={() => onAdd(p)}>
                <span className="name">{p.name}{p.manufacturer && <small>{p.manufacturer}</small>}</span>
                <span className="range">
                  <bdi>{shekels(p.minPrice)}{p.maxPrice > p.minPrice && ` עד ${shekels(p.maxPrice)}`}</bdi>
                  <small>{p.chains === 1 ? 'רשת אחת בלבד' : `${p.chains} רשתות`}</small>
                </span>
                <span className="add">{quantities.has(p.barcode) ? `בסל: ${quantities.get(p.barcode)}` : 'הוספה'}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </search>
  )
}

function Stepper({ item, onChange }: { item: BasketItem; onChange: (quantity: number) => void }) {
  return (
    <span className="stepper" role="group" aria-label={`כמות של ${item.name}`}>
      <button type="button" onClick={() => onChange(item.quantity + 1)} disabled={item.quantity >= MAX_QUANTITY} aria-label="עוד אחד">+</button>
      <output>{item.quantity}</output>
      <button type="button" onClick={() => onChange(item.quantity - 1)} aria-label={item.quantity === 1 ? 'הסרה מהסל' : 'אחד פחות'}>−</button>
    </span>
  )
}

function Share({ basket }: { basket: BasketRef }) {
  const [copied, setCopied] = useState('')
  async function copy(link: string, done: string) {
    try {
      await navigator.clipboard.writeText(link)
      setCopied(done)
    } catch {
      setCopied(link) // clipboard access can be refused, so show the link to copy by hand
    }
  }
  return (
    <div className="share">
      <button type="button" onClick={() => copy(makeLink({ id: basket.id }, location.origin), 'קישור הצפייה הועתק')}>העתקת קישור לצפייה</button>
      {basket.editToken && (
        <button type="button" onClick={() => copy(makeLink(basket, location.origin), 'קישור העריכה הועתק')}>העתקת קישור לעריכה</button>
      )}
      <p role="status">{copied}</p>
    </div>
  )
}

function Shelf({ totals, items }: { totals: StoreTotal[]; items: BasketItem[] }) {
  return (
    <section className="shelf" aria-labelledby="shelf-title">
      <h2 id="shelf-title">כמה זה עולה בכל סופר</h2>
      {totals.length === 0 ? (
        <p className="note">מחיר הסל בכל סופר יופיע כאן.</p>
      ) : (
        <ol className="tags">
          {totals.map(({ store, rank, total, missing, prices }) => (
            <li key={store.id} className={rank === 1 && missing.length === 0 ? 'tag best' : 'tag'}>
              <div className="tag-head">
                <div>
                  <h3>{store.chain}</h3>
                  <p>{store.name}</p>
                  {missing.length > 0 && (
                    <p className="missing">{missing.length === items.length ? 'אף מוצר מהסל לא נמכר כאן' : missing.length === 1 ? 'חסר מוצר אחד' : `חסרים ${missing.length} מוצרים`}</p>
                  )}
                  {rank === 1 && missing.length === 0 && <p className="verdict">הסל המלא הכי זול</p>}
                  <small>מחירים מ־{when(store.pricesAsOf)}</small>
                </div>
                {missing.length < items.length && <Price amount={total} />}
              </div>
              {missing.length < items.length && (
                <details>
                  <summary>מחיר של כל מוצר</summary>
                  <ul className="lines">
                    {items.map((item) => <Line key={item.barcode} item={item} price={prices[item.barcode]} />)}
                  </ul>
                </details>
              )}
            </li>
          ))}
        </ol>
      )}
    </section>
  )
}

function Line({ item, price }: { item: BasketItem; price: number | undefined }) {
  return (
    <li>
      <span className="name">{item.name}</span>
      {price === undefined ? (
        <span className="missing">לא נמכר כאן</span>
      ) : (
        <span className="line-price">
          <bdi>{shekels(price * item.quantity)}</bdi>
          {item.quantity > 1 && <small>{item.quantity} יח׳, <bdi>{shekels(price)}</bdi> ליחידה</small>}
        </span>
      )}
    </li>
  )
}

/** Set like a shelf label: big shekels, small raised agorot. */
function Price({ amount }: { amount: number }) {
  const [whole, agorot] = amount.toFixed(2).split('.')
  return (
    <p className="price">
      <span className="hidden">{shekels(amount)}</span>
      <span aria-hidden="true" dir="ltr">{whole}<sup>{agorot}</sup><b>₪</b></span>
    </p>
  )
}

const shekels = (amount: number) => `₪${amount.toFixed(2)}`
const when = (iso: string) =>
  new Date(iso).toLocaleString('he-IL', { timeZone: 'Asia/Jerusalem', day: 'numeric', month: 'numeric', hour: '2-digit', minute: '2-digit' })
