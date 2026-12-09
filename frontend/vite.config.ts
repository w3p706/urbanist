import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import path from 'node:path'
import { fileURLToPath, URL } from 'node:url'
import { defineConfig, type Plugin } from 'vite'
import vue from '@vitejs/plugin-vue'
import { resolveAppVersionFromSources } from './src/utils/appVersionFormat'

function readPackageVersion(): string {
  try {
    const pkgPath = fileURLToPath(new URL('./package.json', import.meta.url))
    const parsed = JSON.parse(readFileSync(pkgPath, 'utf8')) as { version?: string }
    return parsed.version?.trim() || '1.0.0'
  } catch {
    return '1.0.0'
  }
}

function runGit(args: string[], cwd: string): string | null {
  try {
    const output = execFileSync('git', ['-c', 'safe.directory=*', ...args], {
      cwd,
      encoding: 'utf8',
      stdio: ['ignore', 'pipe', 'ignore'],
      timeout: 3000,
    }).trim()
    return output.length > 0 ? output : null
  } catch {
    return null
  }
}

const repoRoot = path.resolve(fileURLToPath(new URL('.', import.meta.url)), '..')
const buildVersion = resolveAppVersionFromSources({
  baseVersion: readPackageVersion(),
  env: process.env,
  getGitCommitCount: () => runGit(['rev-list', '--count', 'HEAD'], repoRoot),
  getGitCommitSha: () => runGit(['rev-parse', '--short', 'HEAD'], repoRoot),
})

/** Emits `version.json` so open tabs can detect a newer deployment (REQ-SYS-01). */
function versionFilePlugin(): Plugin {
  return {
    name: 'ea-version-file',
    apply: 'build',
    generateBundle() {
      this.emitFile({
        type: 'asset',
        fileName: 'version.json',
        source: JSON.stringify({ version: buildVersion.version, commitSha: buildVersion.commitSha }),
      })
    },
  }
}

export default defineConfig({
  plugins: [vue(), versionFilePlugin()],
  define: {
    __APP_VERSION__: JSON.stringify(buildVersion.version),
    __APP_COMMIT_SHA__: JSON.stringify(buildVersion.commitSha),
  },
  resolve: {
    alias: {
      '@': fileURLToPath(new URL('./src', import.meta.url)),
    },
  },
  server: {
    port: 5173,
    proxy: {
      '/api': {
        target: 'http://localhost:5080',
        changeOrigin: true,
      },
      '/hubs': {
        target: 'http://localhost:5080',
        changeOrigin: true,
        ws: true,
      },
    },
  },
})
