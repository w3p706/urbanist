#!/usr/bin/env node
// REQ-IA-07 / BG-07: Prüft sichtbare Texte auf Begriffe aus der Spalte "Nicht verwenden"
// von docs/glossar.md sowie auf die Schreibweisen SW-01 bis SW-03.
//
// Geprüft werden nur Zeichenketten (und Template-Texte in .vue), keine Bezeichner und keine Kommentare:
//   frontend/src/**/*.{vue,ts}   (ohne Tests)
//   backend/src/**/*.cs          (ohne Migrations, bin, obj)
//   README.md, FEATURES.md       (Fliesstext; Code-Spans in Backticks und Codeblöcke werden übersprungen)
//
// Ein Treffer ist erlaubt, wenn er in scripts/terms-allowlist.json steht (mit Begründung).
// Aufruf: npm --prefix frontend run lint:terms
// Optionen: --json   Treffer als JSON ausgeben

import { readdirSync, readFileSync, statSync } from 'node:fs'
import { dirname, join, relative, sep } from 'node:path'
import { fileURLToPath } from 'node:url'

const ROOT = process.env.CHECK_TERMS_ROOT ?? join(dirname(fileURLToPath(import.meta.url)), '..')
const ALLOWLIST_PATH = join(ROOT, 'scripts', 'terms-allowlist.json')
const asJson = process.argv.includes('--json')

// ---------------------------------------------------------------------------
// Begriffe. `skipExact`: Zeichenketten, die nur aus diesem einen Wort bestehen, sind meist
// technische Werte (z. B. 'Editor' als Rollenwert) und werden nicht gemeldet.
// ---------------------------------------------------------------------------
const TERMS = [
  // 2.1 Struktur und Orte
  { id: 'Arbeitsbereich', re: /\bArbeitsbereich\w*/g, use: 'Workspace' },
  { id: 'Tenant', re: /\bTenants?\b/g, use: 'Mandant', skipExact: true },
  { id: 'Model Root', re: /\bModel ?Roots?\b|\bModellwurzel\w*/g, use: 'Modell', skipExact: true },
  { id: 'Ordner', re: /\bOrdner\b/g, use: 'Package' },
  { id: 'Paket', re: /\bPakete?s?\b/g, use: 'Package' },
  { id: 'Diagramm-View', re: /\bDiagramm-?Views?\b/g, use: 'View' },
  { id: 'Diagramm', re: /\bDiagramm(?:e|en|s)?\b(?!-?typ)/g, use: 'View (Diagramm nur im Wort Diagrammtyp und in erklärendem Fliesstext)' },
  { id: 'Relation', re: /\bRelations?\b|\bRelationen\b/g, use: 'Beziehung', skipExact: true },
  { id: 'Studio-Modus', re: /\bStudio-Modus\b/g, use: 'Bereich' },
  // 2.2 Zugriff und Zusammenarbeit
  { id: 'Katalogfreigabe', re: /\bKatalogfreigabe\w*/g, use: 'Veröffentlichung' },
  { id: 'Team-Freigabe', re: /\bTeam-Freigabe\w*|\bAbteilungs-Zugriff\b/g, use: 'Freigabe' },
  { id: 'Freigabe(Abnahme)', re: /\b[Ff]reigabeverantwortlich\w*|\bFreigabeperson\b/g, use: 'abnahmeverantwortliche Person' },
  { id: 'Rolle (englisch)', re: /\b(?:Editor|Commenter|Viewer)\b/g, use: 'Bearbeiten / Kommentieren / Lesen', skipExact: true },
  { id: 'Mention', re: /\bMentions?\b/g, use: 'Erwähnung', skipExact: true },
  { id: 'Diskussion', re: /\bDiskussion\w*/g, use: 'Kommentar / Thread' },
  // 2.3 Verantwortung und Qualität
  { id: 'Verantwortlichkeit', re: /\bVerantwortlichkeit\w*|\bZuständigkeit\w*|\bEigentümer\w*/g, use: 'Owner (Element/View) bzw. Pflegehoheit (Package)' },
  { id: 'Governance', re: /\bGovernance\b/g, use: 'Qualität' },
  { id: 'Datenqualität', re: /\bDatenqualität\b/g, use: 'Qualität' },
  { id: 'Modellreview', re: /\bModell-?[Rr]eviews?\b/g, use: 'Review' },
  { id: 'Konsistenzprüfung', re: /\bKonsistenzprüfung\w*|\bRegelverletzung\w*/g, use: 'Konsistenz-Check / Befund' },
  // 2.4 Analyse
  { id: 'Impact', re: /\bImpact(?:-\w+)?\b|\bLive-Impact\w*/g, use: 'Auswirkung', skipExact: true },
  { id: 'Blast Radius', re: /\bBlast[ -]Radius\b/g, use: 'Wirkungsbereich' },
  { id: 'Overlay', re: /\bOverlay\b|\bLive-Overlay\b/g, use: 'Hervorhebung' },
  { id: 'Unterbau', re: /\bUnterbau\b|\bUpstream\b/g, use: 'Abhängigkeiten' },
  // 2.5 Portfolio und Transformation
  { id: 'Sync-Punkt', re: /\bSync-?Punkt\w*|\bMeilenstein\w*/g, use: 'Synchronisationspunkt' },
  // Auch Zusammensetzungen (Anwendungskomponente, Anwendungslandschaft); „Anwendungsfall“ ist der UML-Fachbegriff für Use Case.
  { id: 'Anwendung', re: /\bAnwendung(?:en|s(?!f[aä]ll)\w*)?\b/g, use: 'Applikation' },
  // 3 Schreibweisen
  { id: 'SW-01 Sie-Anrede', re: /\b(?:Sie|Ihnen|Ihr|Ihre|Ihrer|Ihren|Ihrem|Ihres)\b/g, use: 'du / dein' },
  { id: 'SW-02 ß', re: /ß/g, use: 'ss (Schweizer Rechtschreibung)' },
  { id: 'SW-03 Auslassungspunkte', re: /(?<=[\p{L}\d)])\.\.\.(?![\p{L}\d_./\[({])|(?<=[\p{L}\d)])…/gu, use: 'Leerzeichen und „…“ (z. B. „wird geladen …“)' },
]

// ---------------------------------------------------------------------------
// Dateien sammeln
// ---------------------------------------------------------------------------
function walk(dir, accept, skipDir, out = []) {
  for (const name of readdirSync(dir)) {
    const p = join(dir, name)
    const st = statSync(p)
    if (st.isDirectory()) {
      if (!skipDir(name)) walk(p, accept, skipDir, out)
    } else if (accept(p)) out.push(p)
  }
  return out
}

const isTest = (p) => /\.(spec|test)\.ts$/.test(p) || p.includes(`${sep}__tests__${sep}`)
const files = [
  ...walk(
    join(ROOT, 'frontend', 'src'),
    (p) => /\.(vue|ts)$/.test(p) && !isTest(p) && !p.endsWith('.d.ts'),
    (n) => n === 'node_modules' || n === '__tests__',
  ),
  ...walk(
    join(ROOT, 'backend', 'src'),
    (p) => p.endsWith('.cs'),
    (n) => ['bin', 'obj', 'Migrations', 'node_modules'].includes(n),
  ),
  join(ROOT, 'landing', 'src', 'data', 'content.ts'),
]

// Markdown-Dokumentation (BG-05). Technische Bezeichner stehen in Backticks und werden ignoriert.
const DOC_FILES = ['README.md', 'FEATURES.md'].map((f) => join(ROOT, f))
// „Diagramm“ ist in erklärendem Fliesstext erlaubt (Regel 2.6); „Editor“ steht in Produktwörtern wie „View-Editor“ (Rollenwerte stehen in Backticks).
const DOC_SKIP_TERMS = new Set(['Diagramm', 'Rolle (englisch)'])

function extractMarkdown(src) {
  const out = []
  let inFence = false
  src.split('\n').forEach((raw, idx) => {
    if (/^\s*(```|~~~)/.test(raw)) { inFence = !inFence; return }
    if (inFence) return
    const text = raw.replace(/`[^`]*`/g, ' ').replace(/\]\([^)]*\)/g, ']').replace(/https?:\/\/\S+/g, ' ')
    if (text.trim()) out.push({ text, line: idx + 1 })
  })
  return out
}

// ---------------------------------------------------------------------------
// Zeichenketten aus Quelltext holen (kleiner Zustandsautomat für JS/TS und C#)
// ---------------------------------------------------------------------------
function extractStrings(src, lang, baseLine = 1) {
  const out = []
  let i = 0
  let line = baseLine
  const n = src.length
  const push = (text, startLine) => out.push({ text, line: startLine })

  while (i < n) {
    const c = src[i]
    const d = src[i + 1]
    if (c === '\n') { line++; i++; continue }
    // Kommentare überspringen
    if (c === '/' && d === '/') { while (i < n && src[i] !== '\n') i++; continue }
    if (c === '/' && d === '*') {
      i += 2
      while (i < n && !(src[i] === '*' && src[i + 1] === '/')) { if (src[i] === '\n') line++; i++ }
      i += 2
      continue
    }
    if (lang === 'cs') {
      // @"..." (verbatim), $"..." / $@"..." / @$"..." (interpoliert), "...", """..."""
      let j = i
      let verbatim = false
      while (src[j] === '$' || src[j] === '@') { if (src[j] === '@') verbatim = true; j++ }
      if (src[j] === '"') {
        if (src.startsWith('"""', j)) {
          const end = src.indexOf('"""', j + 3)
          const stop = end === -1 ? n : end
          const body = src.slice(j + 3, stop)
          push(body, line)
          line += (body.match(/\n/g) ?? []).length
          i = stop + 3
          continue
        }
        const start = line
        let k = j + 1
        let buf = ''
        while (k < n) {
          if (verbatim) {
            if (src[k] === '"' && src[k + 1] === '"') { buf += '"'; k += 2; continue }
            if (src[k] === '"') break
          } else {
            if (src[k] === '\\') { buf += src[k + 1] ?? ''; k += 2; continue }
            if (src[k] === '"') break
          }
          if (src[k] === '\n') line++
          buf += src[k]
          k++
        }
        push(buf, start)
        i = k + 1
        continue
      }
      if (c === "'") { // char literal
        let k = i + 1
        while (k < n && src[k] !== "'") { if (src[k] === '\\') k++; k++ }
        i = k + 1
        continue
      }
      i++
      continue
    }
    // JS/TS
    if (c === "'" || c === '"') {
      const start = line
      let k = i + 1
      let buf = ''
      while (k < n && src[k] !== c && src[k] !== '\n') {
        if (src[k] === '\\') { buf += src[k + 1] ?? ''; k += 2; continue }
        buf += src[k]
        k++
      }
      push(buf, start)
      i = k + 1
      continue
    }
    if (c === '`') {
      const start = line
      let k = i + 1
      let buf = ''
      while (k < n && src[k] !== '`') {
        if (src[k] === '\\') { buf += src[k + 1] ?? ''; k += 2; continue }
        if (src[k] === '$' && src[k + 1] === '{') {
          // Ausdruck im Template-Literal: rekursiv auswerten
          let depth = 1
          let m = k + 2
          while (m < n && depth > 0) {
            if (src[m] === '{') depth++
            else if (src[m] === '}') depth--
            m++
          }
          const expr = src.slice(k + 2, m - 1)
          for (const s of extractStrings(expr, lang, line)) out.push(s)
          buf += ' '
          line += (src.slice(k, m).match(/\n/g) ?? []).length
          k = m
          continue
        }
        if (src[k] === '\n') line++
        buf += src[k]
        k++
      }
      push(buf, start)
      i = k + 1
      continue
    }
    i++
  }
  return out
}

// .vue: Template-Text und Attribute + Strings aus Script
function extractVue(src) {
  const out = []
  const lineAt = (idx) => src.slice(0, idx).split('\n').length
  const scriptRe = /<script\b[^>]*>([\s\S]*?)<\/script>/g
  let m
  while ((m = scriptRe.exec(src))) {
    const bodyStart = m.index + m[0].indexOf('>') + 1
    for (const s of extractStrings(m[1], 'ts', lineAt(bodyStart))) out.push(s)
  }
  const tpl = src.match(/<template\b[^>]*>/)
  if (!tpl) return out
  const tStart = tpl.index + tpl[0].length
  const tEnd = src.lastIndexOf('</template>')
  let body = src.slice(tStart, tEnd === -1 ? src.length : tEnd)
  // HTML-Kommentare mit Zeilenumbrüchen ersetzen, damit Zeilennummern stimmen
  body = body.replace(/<!--[\s\S]*?-->/g, (c) => c.replace(/[^\n]/g, ' '))
  const tagRe = /<\/?[A-Za-z][^>"']*(?:(?:"[^"]*"|'[^']*')[^>"']*)*>/g
  let last = 0
  const textPart = (text, offset) => {
    const re = /\{\{([\s\S]*?)\}\}/g
    let pos = 0
    let mm
    while ((mm = re.exec(text))) {
      const t = text.slice(pos, mm.index)
      if (t.trim()) out.push({ text: t, line: lineAt(tStart + offset + pos) })
      for (const s of extractStrings(mm[1], 'ts', lineAt(tStart + offset + mm.index))) out.push(s)
      pos = mm.index + mm[0].length
    }
    const tail = text.slice(pos)
    if (tail.trim()) out.push({ text: tail, line: lineAt(tStart + offset + pos) })
  }
  let tm
  while ((tm = tagRe.exec(body))) {
    if (tm.index > last) textPart(body.slice(last, tm.index), last)
    const tag = tm[0]
    const attrRe = /([:@#\w.\-\[\]]+)\s*=\s*(?:"([^"]*)"|'([^']*)')/g
    let am
    while ((am = attrRe.exec(tag))) {
      const name = am[1]
      const val = am[2] ?? am[3] ?? ''
      const ln = lineAt(tStart + tm.index + am.index)
      const dynamic = name.startsWith(':') || name.startsWith('@') || name.startsWith('v-') || name.startsWith('#')
      if (dynamic) {
        for (const s of extractStrings(val, 'ts', ln)) out.push(s)
      } else if (!['class', 'id', 'for', 'type', 'name', 'value', 'href', 'src', 'ref', 'key', 'role', 'style', 'accept', 'viewBox', 'd'].includes(name)) {
        out.push({ text: val, line: ln })
      }
    }
    last = tm.index + tm[0].length
  }
  if (last < body.length) textPart(body.slice(last), last)
  return out
}

// ---------------------------------------------------------------------------
// Ausnahmeliste
// ---------------------------------------------------------------------------
let allow = []
try {
  allow = JSON.parse(readFileSync(ALLOWLIST_PATH, 'utf8'))
} catch {
  allow = []
}
const badEntries = allow.filter((e) => !e.term || !e.file || !e.reason)
if (badEntries.length) {
  console.error('terms-allowlist.json: Jeder Eintrag braucht "term", "file" und "reason".')
  process.exit(2)
}
const isAllowed = (file, term, text) =>
  allow.some(
    (e) =>
      e.term === term &&
      file.replaceAll(sep, '/').includes(e.file) &&
      (!e.contains || text.includes(e.contains)),
  )

// ---------------------------------------------------------------------------
// Prüfen
// ---------------------------------------------------------------------------
const hits = []
for (const file of [...files, ...DOC_FILES]) {
  const rel = relative(ROOT, file).split(sep).join('/')
  const isDoc = file.endsWith('.md')
  let src
  try {
    src = readFileSync(file, 'utf8')
  } catch {
    continue
  }
  const strings = isDoc
    ? extractMarkdown(src)
    : file.endsWith('.vue') ? extractVue(src) : extractStrings(src, file.endsWith('.cs') ? 'cs' : 'ts')
  for (const s of strings) {
    const text = s.text.replace(/\s+/g, ' ').trim()
    if (!text) continue
    for (const term of TERMS) {
      if (isDoc && DOC_SKIP_TERMS.has(term.id)) continue
      term.re.lastIndex = 0
      const found = [...text.matchAll(term.re)]
      if (!found.length) continue
      if (term.skipExact && /^[\w.]+$|^X-[\w-]+$/.test(text)) continue
      if (isAllowed(rel, term.id, text)) continue
      hits.push({ file: rel, line: s.line, term: term.id, match: found[0][0], use: term.use, text: text.slice(0, 140) })
    }
  }
}

if (asJson) {
  console.log(JSON.stringify(hits, null, 2))
} else if (hits.length) {
  for (const h of hits) {
    console.error(`${h.file}:${h.line}  [${h.term}] „${h.match}“ → ${h.use}\n    ${h.text}`)
  }
  console.error(`\n${hits.length} Treffer. Begriffe: docs/glossar.md. Ausnahmen mit Begründung: scripts/terms-allowlist.json`)
} else {
  console.log(`Begriffe in Ordnung (${files.length + DOC_FILES.length} Dateien geprüft).`)
}
process.exitCode = hits.length ? 1 : 0
