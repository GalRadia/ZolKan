import { expect, test } from 'vitest'
import { makeLink, parseLink } from './basketLink'

test('an edit link round-trips', () => {
  const basket = { id: 'aB-_9', editToken: 'tok_-1' }
  expect(parseLink(new URL(makeLink(basket, 'https://x.test')).hash)).toEqual(basket)
})

test('a view link carries no edit token', () => {
  const link = makeLink({ id: 'abc' }, 'https://x.test')
  expect(link).toBe('https://x.test/#/basket/abc')
  expect(parseLink(new URL(link).hash)?.editToken).toBeUndefined()
})

test.each(['', '#', '#/basket/', '#/basket/a/b/c', '#/basket/a?x', '#/other/a'])('ignores %j', (hash) => {
  expect(parseLink(hash)).toBeNull()
})
