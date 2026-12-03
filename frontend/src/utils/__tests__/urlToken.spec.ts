import { beforeEach, describe, expect, it, vi } from 'vitest'
import { consumeLocationToken, parseTokenFromHash } from '@/utils/urlToken'

describe('urlToken', () => {
  let currentHref = 'https://urbanist.example.com/reset-password'
  const replaceStateMock = vi.fn((_state: unknown, _title: string, nextUrl?: string | URL | null) => {
    if (typeof nextUrl === 'string') {
      currentHref = new URL(nextUrl, 'https://urbanist.example.com').toString()
    }
  })

  beforeEach(() => {
    replaceStateMock.mockClear()
    currentHref = 'https://urbanist.example.com/reset-password'
    Object.defineProperty(globalThis, 'window', {
      value: {
        location: {
          get href() {
            return currentHref
          },
        },
        history: {
          state: null,
          replaceState: replaceStateMock,
        },
      },
      configurable: true,
    })
  })

  it('extracts #token= from fragment and scrubs it from window.location', () => {
    currentHref = 'https://urbanist.example.com/reset-password#token=secret_123'
    expect(parseTokenFromHash('#token=secret_123')).toBe('secret_123')

    const token = consumeLocationToken()
    expect(token).toBe('secret_123')
    expect(replaceStateMock).toHaveBeenCalledWith(null, '', '/reset-password')
    expect(currentHref).toBe('https://urbanist.example.com/reset-password')
  })

  it('preserves unrelated query parameters like autoExport while scrubbing fragment token', () => {
    currentHref = 'https://urbanist.example.com/export/view?autoExport=png#token=exp_abc'
    const token = consumeLocationToken()
    expect(token).toBe('exp_abc')
    expect(replaceStateMock).toHaveBeenCalledWith(null, '', '/export/view?autoExport=png')
  })

  it('falls back to legacy ?token= query param and scrubs it', () => {
    currentHref = 'https://urbanist.example.com/accept-invite?token=inv_456&foo=bar'
    const token = consumeLocationToken()
    expect(token).toBe('inv_456')
    expect(replaceStateMock).toHaveBeenCalledWith(null, '', '/accept-invite?foo=bar')
  })

  it('normalizes legacy /export/view/:token path and preserves query params', () => {
    currentHref = 'https://urbanist.example.com/export/view/exp_legacy?autoExport=pdf'
    const token = consumeLocationToken({ legacyPathToken: 'exp_legacy' })
    expect(token).toBe('exp_legacy')
    expect(replaceStateMock).toHaveBeenCalledWith(null, '', '/export/view?autoExport=pdf')
  })
})
