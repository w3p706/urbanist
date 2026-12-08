import { describe, expect, it } from 'vitest'
import {
  MAX_EXTERNAL_URL_LENGTH,
  formatExternalUrlLabel,
  isSafeExternalUrl,
  normalizeExternalUrl,
} from '@/utils/externalUrl'

describe('externalUrl helpers', () => {
  describe('normalizeExternalUrl', () => {
    it('maps empty or whitespace strings to null', () => {
      expect(normalizeExternalUrl('')).toEqual({ ok: true, value: null })
      expect(normalizeExternalUrl('   \t ')).toEqual({ ok: true, value: null })
    })

    it('keeps valid http:// and https:// URLs trimmed without unwanted re-encoding', () => {
      expect(normalizeExternalUrl('  https://wiki.firma.ch/systems/sap-s4hana?tab=1#top  ')).toEqual({
        ok: true,
        value: 'https://wiki.firma.ch/systems/sap-s4hana?tab=1#top',
      })
      expect(normalizeExternalUrl('http://intranet.local:8080/docs')).toEqual({
        ok: true,
        value: 'http://intranet.local:8080/docs',
      })
    })

    it('prepends https:// automatically when no scheme is present', () => {
      expect(normalizeExternalUrl('wiki.firma.ch/app-1')).toEqual({
        ok: true,
        value: 'https://wiki.firma.ch/app-1',
      })
      expect(normalizeExternalUrl('jira.firma.ch/browse/EA-42')).toEqual({
        ok: true,
        value: 'https://jira.firma.ch/browse/EA-42',
      })
    })

    it.each([
      'javascript:alert(1)',
      'JAVASCRIPT:alert(1)',
      'data:text/html,<script>alert(1)</script>',
      'file:///etc/passwd',
      'ftp://files.firma.ch/archive.zip',
      'vbscript:msgbox(1)',
    ])('rejects unsafe scheme %s', (raw) => {
      const res = normalizeExternalUrl(raw)
      expect(res.ok).toBe(false)
    })

    it.each(['https://', 'http://', 'http:///no-host', 'not a valid url', 'https://example.com/\nfoo'])(
      'rejects malformed URL %s',
      (raw) => {
        const res = normalizeExternalUrl(raw)
        expect(res.ok).toBe(false)
      },
    )

    it('enforces the 2048 character length limit including auto-prepended https://', () => {
      const prefix = 'https://example.com/'
      const exact2048 = prefix + 'a'.repeat(MAX_EXTERNAL_URL_LENGTH - prefix.length)
      const tooLong2049 = prefix + 'a'.repeat(MAX_EXTERNAL_URL_LENGTH + 1 - prefix.length)
      const autoSchemeTooLong = 'example.com/' + 'a'.repeat(MAX_EXTERNAL_URL_LENGTH - 'https://example.com/'.length + 1)

      expect(normalizeExternalUrl(exact2048)).toEqual({ ok: true, value: exact2048 })
      expect(normalizeExternalUrl(tooLong2049).ok).toBe(false)
      expect(normalizeExternalUrl(autoSchemeTooLong).ok).toBe(false)
    })
  })

  describe('isSafeExternalUrl', () => {
    it('accepts http and https URLs and blocks everything else', () => {
      expect(isSafeExternalUrl('https://wiki.firma.ch/systems/sap-s4hana')).toBe(true)
      expect(isSafeExternalUrl('http://localhost:8080')).toBe(true)
      expect(isSafeExternalUrl(null)).toBe(false)
      expect(isSafeExternalUrl(undefined)).toBe(false)
      expect(isSafeExternalUrl('')).toBe(false)
      expect(isSafeExternalUrl('javascript:alert(1)')).toBe(false)
      expect(isSafeExternalUrl('data:text/html,hi')).toBe(false)
      expect(isSafeExternalUrl('ftp://example.com')).toBe(false)
      expect(isSafeExternalUrl('https://example.com/' + 'a'.repeat(2040))).toBe(false)
    })
  })

  describe('formatExternalUrlLabel', () => {
    it('strips leading http(s):// and a single trailing slash', () => {
      expect(formatExternalUrlLabel('https://wiki.firma.ch/systems/sap-s4hana')).toBe(
        'wiki.firma.ch/systems/sap-s4hana',
      )
      expect(formatExternalUrlLabel('http://wiki.firma.ch/')).toBe('wiki.firma.ch')
      expect(formatExternalUrlLabel('HTTPS://Example.COM/path/')).toBe('Example.COM/path')
      expect(formatExternalUrlLabel('https://example.com/a//')).toBe('example.com/a/')
    })
  })
})
