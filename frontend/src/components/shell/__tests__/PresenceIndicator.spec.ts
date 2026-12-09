import { createSSRApp, h } from 'vue'
import { renderToString } from 'vue/server-renderer'
import { describe, expect, it } from 'vitest'
import PresenceIndicator from '@/components/shell/PresenceIndicator.vue'
import type { ConnectionStatus } from '@/services/signalr'

async function render(props: { status: ConnectionStatus; updateAvailable?: boolean }): Promise<string> {
  const app = createSSRApp({ render: () => h(PresenceIndicator, { users: [], activeViewId: null, ...props }) })
  return renderToString(app)
}

describe('PresenceIndicator update button', () => {
  it('shows no update button by default', async () => {
    const html = await render({ status: 'connected' })
    expect(html).not.toContain('Aktualisieren')
  })

  it('shows the update button with tooltip and aria-label when an update is available', async () => {
    const html = await render({ status: 'connected', updateAvailable: true })
    expect(html).toContain('Aktualisieren')
    expect(html).toContain('title="Neue Version verfügbar – Seite neu laden"')
    expect(html).toContain('aria-label="Neue Version verfügbar – Seite neu laden"')
  })

  it('has no update button without updateAvailable even while disconnected', async () => {
    const html = await render({ status: 'disconnected' })
    expect(html).not.toContain('Aktualisieren')
  })
})
