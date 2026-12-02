import { describe, expect, it } from 'vitest'
import {
  formatAppVersion,
  formatAppVersionTooltip,
  resolveAppVersionFromSources,
} from '@/utils/appVersionFormat'
import { APP_VERSION, APP_VERSION_TOOLTIP } from '@/utils/appVersion'

describe('appVersion', () => {
  it('combines package major.minor with git commit count', () => {
    expect(formatAppVersion('1.0.0', 38)).toBe('v1.0.38')
    expect(formatAppVersion('2.4.9', 120)).toBe('v2.4.120')
    expect(formatAppVersion('v1.2.0', 0)).toBe('v1.2.0')
  })

  it('falls back to base package version when commit count is unavailable', () => {
    expect(formatAppVersion('1.0.0', null)).toBe('v1.0.0')
  })

  it('prefers explicit override version and normalizes leading v', () => {
    expect(formatAppVersion('1.0.0', 38, '1.5.99')).toBe('v1.5.99')
    expect(formatAppVersion('1.0.0', 38, 'v2.0.1')).toBe('v2.0.1')
  })

  it('uses APP_BUILD_NUMBER and APP_COMMIT_SHA from env when provided', () => {
    const info = resolveAppVersionFromSources({
      baseVersion: '1.3.0',
      env: { APP_BUILD_NUMBER: '42', APP_COMMIT_SHA: 'abc1234' },
      getGitCommitCount: () => {
        throw new Error('git should not be called when APP_BUILD_NUMBER is set')
      },
      getGitCommitSha: () => {
        throw new Error('git should not be called when APP_COMMIT_SHA is set')
      },
    })
    expect(info).toEqual({ version: 'v1.3.42', commitSha: 'abc1234' })
    expect(formatAppVersionTooltip(info.version, info.commitSha)).toBe('Urbanist v1.3.42 (abc1234)')
  })

  it('falls back gracefully when git is unavailable', () => {
    const info = resolveAppVersionFromSources({
      baseVersion: '1.0.0',
      env: {},
      getGitCommitCount: () => null,
      getGitCommitSha: () => null,
    })
    expect(info).toEqual({ version: 'v1.0.0', commitSha: '' })
    expect(formatAppVersionTooltip(info.version, info.commitSha)).toBe('Urbanist v1.0.0')
  })

  it('injects APP_VERSION into frontend bundle', () => {
    expect(APP_VERSION).toMatch(/^v\d+\.\d+\.\d+/)
    expect(APP_VERSION_TOOLTIP).toContain(APP_VERSION)
  })
})
