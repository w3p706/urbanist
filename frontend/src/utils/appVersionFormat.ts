export interface BuildVersionInfo {
  version: string
  commitSha: string
}

export interface ResolveAppVersionOptions {
  baseVersion: string
  env?: Record<string, string | undefined>
  getGitCommitCount?: () => string | null
  getGitCommitSha?: () => string | null
}

function normalizeVersionTag(raw: string): string {
  const trimmed = raw.trim()
  if (!trimmed) return 'v0.0.0'
  return trimmed.startsWith('v') || trimmed.startsWith('V') ? `v${trimmed.slice(1)}` : `v${trimmed}`
}

export function formatAppVersion(
  baseVersion: string,
  commitCount: number | null,
  overrideVersion?: string,
): string {
  if (overrideVersion && overrideVersion.trim().length > 0) {
    return normalizeVersionTag(overrideVersion)
  }

  const cleanBase = baseVersion.trim().replace(/^[vV]/, '')
  const parts = cleanBase.split('.')
  const major = /^\d+$/.test(parts[0] ?? '') ? parts[0] : '1'
  const minor = /^\d+$/.test(parts[1] ?? '') ? parts[1] : '0'

  if (typeof commitCount === 'number' && Number.isInteger(commitCount) && commitCount >= 0) {
    return `v${major}.${minor}.${commitCount}`
  }

  return normalizeVersionTag(cleanBase || '1.0.0')
}

export function resolveAppVersionFromSources(options: ResolveAppVersionOptions): BuildVersionInfo {
  const env = options.env ?? {}
  const overrideVersion = env.VITE_APP_VERSION?.trim() || env.APP_VERSION?.trim() || undefined

  let commitCount: number | null = null
  const envBuildNum = env.APP_BUILD_NUMBER?.trim()
  if (envBuildNum && /^\d+$/.test(envBuildNum)) {
    commitCount = Number.parseInt(envBuildNum, 10)
  } else if (!overrideVersion) {
    const rawCount = options.getGitCommitCount?.()?.trim()
    if (rawCount && /^\d+$/.test(rawCount)) {
      commitCount = Number.parseInt(rawCount, 10)
    }
  }

  const commitSha =
    env.VITE_APP_COMMIT_SHA?.trim() ||
    env.APP_COMMIT_SHA?.trim() ||
    options.getGitCommitSha?.()?.trim() ||
    ''

  return {
    version: formatAppVersion(options.baseVersion, commitCount, overrideVersion),
    commitSha,
  }
}

export function formatAppVersionTooltip(version: string, commitSha: string): string {
  return commitSha ? `Urbanist ${version} (${commitSha})` : `Urbanist ${version}`
}
