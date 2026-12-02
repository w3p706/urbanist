/**
 * Lightweight, XSS-safe Markdown-to-HTML renderer for element notes.
 * Escapes all raw HTML first, then parses block and inline Markdown syntax.
 */

function escapeHtml(text: string): string {
  return text
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;')
}

function sanitizeUrl(rawUrl: string): string | null {
  const trimmed = rawUrl.trim()
  if (/^(https?:\/\/|mailto:)/i.test(trimmed)) {
    return trimmed
  }
  return null
}

function renderInline(raw: string): string {
  // Protect inline code spans first so formatting inside backticks isn't transformed
  const codeTokens: string[] = []
  let text = raw.replace(/`([^`\n]+)`/g, (_match, code: string) => {
    const idx = codeTokens.length
    codeTokens.push(`<code>${escapeHtml(code)}</code>`)
    return `\u0000CODE${idx}\u0000`
  })

  text = escapeHtml(text)

  // Links: [label](url)
  text = text.replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (_match, label: string, url: string) => {
    const safeUrl = sanitizeUrl(url.replace(/&amp;/g, '&'))
    if (!safeUrl) {
      return `${label} (${url})`
    }
    return `<a href="${escapeHtml(safeUrl)}" target="_blank" rel="noopener noreferrer">${label}</a>`
  })

  // Bold + Italic (***text***)
  text = text.replace(/\*\*\*([^*\n]+)\*\*\*/g, '<strong><em>$1</em></strong>')
  // Bold (**text** or __text__)
  text = text.replace(/\*\*([^*\n]+)\*\*/g, '<strong>$1</strong>')
  text = text.replace(/__([^_\n]+)__/g, '<strong>$1</strong>')
  // Strikethrough (~~text~~)
  text = text.replace(/~~([^~\n]+)~~/g, '<del>$1</del>')
  // Italic (*text* or _text_)
  text = text.replace(/\*([^*\n]+)\*/g, '<em>$1</em>')
  text = text.replace(/(^|[\s(])_([^_\n]+)_(?=[\s).,!?:;]|$)/g, '$1<em>$2</em>')

  // Restore inline code tokens
  text = text.replace(/\u0000CODE(\d+)\u0000/g, (_match, idxStr: string) => {
    return codeTokens[Number(idxStr)] ?? ''
  })

  return text
}

function isTableSeparator(line: string): boolean {
  const trimmed = line.trim()
  if (!trimmed.includes('|')) return false
  const stripped = trimmed.replace(/^\|/, '').replace(/\|$/, '')
  const cells = stripped.split('|')
  return cells.length >= 1 && cells.every((c) => /^\s*:?-{3,}:?\s*$/.test(c))
}

function splitTableRow(line: string): string[] {
  const trimmed = line.trim().replace(/^\|/, '').replace(/\|$/, '')
  return trimmed.split('|').map((c) => c.trim())
}

export function renderMarkdown(source: string): string {
  if (!source || !source.trim()) {
    return ''
  }

  const lines = source.replace(/\r\n?/g, '\n').split('\n')
  const html: string[] = []
  let i = 0

  while (i < lines.length) {
    const line = lines[i]

    // Blank line
    if (!line.trim()) {
      i++
      continue
    }

    // Fenced code block
    const fenceMatch = line.match(/^```(\w*)\s*$/)
    if (fenceMatch) {
      const lang = fenceMatch[1]
      const codeLines: string[] = []
      i++
      while (i < lines.length && !/^```\s*$/.test(lines[i])) {
        codeLines.push(lines[i])
        i++
      }
      if (i < lines.length) i++ // consume closing fence
      const langAttr = lang ? ` class="lang-${escapeHtml(lang)}"` : ''
      html.push(`<pre><code${langAttr}>${escapeHtml(codeLines.join('\n'))}</code></pre>`)
      continue
    }

    // Horizontal rule
    if (/^\s*(?:[-*_]\s*){3,}$/.test(line)) {
      html.push('<hr />')
      i++
      continue
    }

    // Headings (#..######)
    const headingMatch = line.match(/^(#{1,6})\s+(.+?)\s*#*\s*$/)
    if (headingMatch) {
      const level = headingMatch[1].length
      html.push(`<h${level}>${renderInline(headingMatch[2])}</h${level}>`)
      i++
      continue
    }

    // Blockquote
    if (/^\s*>\s?/.test(line)) {
      const quoteLines: string[] = []
      while (i < lines.length && /^\s*>\s?/.test(lines[i])) {
        quoteLines.push(lines[i].replace(/^\s*>\s?/, ''))
        i++
      }
      html.push(`<blockquote>${renderMarkdown(quoteLines.join('\n'))}</blockquote>`)
      continue
    }

    // GFM Table
    if (line.includes('|') && i + 1 < lines.length && isTableSeparator(lines[i + 1])) {
      const headers = splitTableRow(line)
      i += 2
      const rows: string[][] = []
      while (i < lines.length && lines[i].trim() && lines[i].includes('|')) {
        rows.push(splitTableRow(lines[i]))
        i++
      }
      const headHtml = headers.map((h) => `<th>${renderInline(h)}</th>`).join('')
      const bodyHtml = rows
        .map(
          (row) =>
            `<tr>${headers
              .map((_, colIdx) => `<td>${renderInline(row[colIdx] ?? '')}</td>`)
              .join('')}</tr>`,
        )
        .join('')
      html.push(`<table><thead><tr>${headHtml}</tr></thead><tbody>${bodyHtml}</tbody></table>`)
      continue
    }

    // Unordered list (including GFM task list items)
    if (/^\s*[-*+]\s+/.test(line)) {
      const items: string[] = []
      let hasTask = false
      while (i < lines.length && /^\s*[-*+]\s+/.test(lines[i])) {
        const content = lines[i].replace(/^\s*[-*+]\s+/, '')
        const taskMatch = content.match(/^\[([ xX])\]\s+(.*)$/)
        if (taskMatch) {
          hasTask = true
          const checked = taskMatch[1].toLowerCase() === 'x'
          items.push(
            `<li class="md-task-item"><input type="checkbox" disabled${checked ? ' checked' : ''} /> <span>${renderInline(taskMatch[2])}</span></li>`,
          )
        } else {
          items.push(`<li>${renderInline(content)}</li>`)
        }
        i++
      }
      const cls = hasTask ? ' class="md-task-list"' : ''
      html.push(`<ul${cls}>${items.join('')}</ul>`)
      continue
    }

    // Ordered list
    if (/^\s*\d+\.\s+/.test(line)) {
      const items: string[] = []
      while (i < lines.length && /^\s*\d+\.\s+/.test(lines[i])) {
        const content = lines[i].replace(/^\s*\d+\.\s+/, '')
        items.push(`<li>${renderInline(content)}</li>`)
        i++
      }
      html.push(`<ol>${items.join('')}</ol>`)
      continue
    }

    // Paragraph (collect consecutive non-special lines)
    const paraLines: string[] = []
    while (
      i < lines.length &&
      lines[i].trim() &&
      !/^```/.test(lines[i]) &&
      !/^#{1,6}\s+/.test(lines[i]) &&
      !/^\s*>\s?/.test(lines[i]) &&
      !/^\s*[-*+]\s+/.test(lines[i]) &&
      !/^\s*\d+\.\s+/.test(lines[i]) &&
      !/^\s*(?:[-*_]\s*){3,}$/.test(lines[i]) &&
      !(lines[i].includes('|') && i + 1 < lines.length && isTableSeparator(lines[i + 1]))
    ) {
      paraLines.push(lines[i])
      i++
    }
    html.push(`<p>${paraLines.map((l) => renderInline(l)).join('<br />')}</p>`)
  }

  return html.join('\n')
}
