import type { WebSocketRoute } from '@playwright/test'
import {
  canvasNode,
  createIsolatedWorkspace,
  createNodeWithElement,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Extended real-time collaboration (TP-S8-04, TP-S8-05)', () => {
  test('Bob sees Alice\'s new comment thread live in the Kommentare area without reloading', async ({
    aliceApi,
    aliceSession,
    bobSession,
    openSessionPage,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Live-Kommentar'),
      packageName: 'Landschaft',
      viewName: 'Sicht',
      viewType: 'ArchiMateApplication',
    })
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Abrechnung',
      x: 100,
      y: 100,
    })

    const [alice, bob] = await Promise.all([openSessionPage(aliceSession), openSessionPage(bobSession)])
    await Promise.all([alice.goto(ws.viewUrl!), bob.goto(ws.viewUrl!)])
    await Promise.all([waitForStudioReady(alice), waitForStudioReady(bob)])

    // Bob waits in the comment overview
    await openWorkspaceArea(bob, 'Kommentare')
    const overview = bob.getByRole('region', { name: 'Kommentar-Übersicht' })
    await expect(overview).toBeVisible()

    // Alice comments on the element
    const text = `Live-Kommentar ${crypto.randomUUID().slice(0, 6)}`
    await canvasNode(alice, 'Abrechnung').click()
    await alice.getByRole('tab', { name: /Kommentare/ }).click()
    await alice.getByPlaceholder(/Neuen Kommentar schreiben/).fill(text)
    await alice.getByRole('button', { name: 'Kommentieren', exact: true }).click()
    await expect(alice.locator('.thread-card').first()).toContainText(text)

    // Bob's overview updates via the project:{id}:comments group within a few seconds
    await expect(overview).toContainText(text, { timeout: 8_000 })
  })

  test('the connection indicator reports a dropped connection and recovers once the server is reachable again', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(90_000)

    // Simulate an outage of the hub: drop the open WebSockets and refuse every new transport. SignalR would otherwise
    // fall back to Server-Sent Events / long polling and reconnect immediately, so HTTP is blocked as well.
    let hubReachable = true
    const sockets: WebSocketRoute[] = []
    await page.routeWebSocket(/\/hubs\/collaboration/, (ws) => {
      if (!hubReachable) {
        void ws.close()
        return
      }
      sockets.push(ws)
      ws.connectToServer()
    })
    await page.route(/\/hubs\/collaboration/, (route) =>
      hubReachable ? route.continue() : route.abort('connectionrefused'),
    )

    const ws = await createIsolatedWorkspace(aliceApi, { name: uniqueName('E2E Reconnect') })
    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)
    expect(sockets.length).toBeGreaterThan(0)

    hubReachable = false
    await Promise.all(sockets.map((s) => s.close()))

    // After the short debounce the indicator tells the user that nothing is synchronised
    await expect(page.getByText(/Wird verbunden …|Getrennt – Änderungen werden nicht synchronisiert/).first()).toBeVisible({
      timeout: 20_000,
    })
    await expect(page.getByRole('img', { name: 'Echtzeit-Synchronisation aktiv' })).toHaveCount(0)

    // Hub reachable again: SignalR reconnects, re-joins the workspace room and the indicator turns green
    hubReachable = true
    await expect(page.getByRole('img', { name: 'Echtzeit-Synchronisation aktiv' })).toBeVisible({
      timeout: 45_000,
    })
  })
})
