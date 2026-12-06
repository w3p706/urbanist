declare const process: {
  env: Record<string, string | undefined>
}

declare module 'node:fs' {
  export function readFileSync(path: string | URL, encoding: 'utf8' | 'utf-8'): string
  export function readFileSync(path: string | URL): Uint8Array
}

declare module 'node:path' {
  export function resolve(...paths: string[]): string
  export function dirname(path: string): string
}

declare module 'node:url' {
  export function fileURLToPath(url: string | URL): string
}
