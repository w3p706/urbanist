import { readFileSync } from 'node:fs'
import {
  canvasNode,
  createIsolatedWorkspace,
  expect,
  openCanvasInsertMenu,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Modeling, Semantics vs. Presentation, View Governance & Exports', () => {
  test('builds model/views via UI, preserves semantics vs. presentation, toggles lock, and exports PNG/PDF/link', async ({
    aliceApi,
    alicePage: page,
    browser,
    request,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Modeling'),
      withStarterModel: false,
    })

    await page.goto(`/projects/${ws.project.id}`)
    await waitForStudioReady(page)

    const modal = page.locator('.modal-card')

    // Create Model Root (ArchiMate) from empty workspace onboarding
    await page.getByRole('button', { name: 'Erstes Modell anlegen' }).click()
    await modal.getByLabel('Modellname *').fill('Unternehmensarchitektur')
    await modal.getByRole('button', { name: 'Modell anlegen', exact: true }).click()

    // Create Package via Explorer "+ Neu" menu
    await page.getByRole('button', { name: 'Neu anlegen', exact: true }).click()
    await page.getByRole('menuitem', { name: 'Package …', exact: true }).click()
    await modal.getByLabel('Package-Name *').fill('Applikationen')
    await modal.getByRole('button', { name: 'Package anlegen', exact: true }).click()

    // Create View A and View B via Explorer "+ Neu" menu
    await page.getByRole('button', { name: 'Neu anlegen', exact: true }).click()
    await page.getByRole('menuitem', { name: 'View …', exact: true }).click()
    await modal.getByLabel('View-Name *').fill('View A')
    await modal.getByRole('button', { name: 'View anlegen', exact: true }).click()

    await page.getByRole('button', { name: 'Neu anlegen', exact: true }).click()
    await page.getByRole('menuitem', { name: 'View …', exact: true }).click()
    await modal.getByLabel('View-Name *').fill('View B')
    await modal.getByRole('button', { name: 'View anlegen', exact: true }).click()

    // Expand Applikationen package and switch back to View A
    await page.getByRole('button', { name: 'Eine Ebene aufklappen' }).click()
    await page.locator('.explorer-panel').getByText('View A', { exact: true }).click()

    // Create Application Component + Business Process via Canvas "Einfügen" menu
    await openCanvasInsertMenu(page, 'Neues Element …')
    await modal.getByPlaceholder(/Typ suchen/).fill('Application Component')
    await modal.locator('.type-chip', { hasText: 'Application Component' }).first().click()
    await modal.getByLabel('Titel *').fill('Core Banking')
    await modal.getByRole('button', { name: 'Anlegen & in View platzieren' }).click()

    await openCanvasInsertMenu(page, 'Neues Element …')
    await modal.getByPlaceholder(/Typ suchen/).fill('Business Process')
    await modal.locator('.type-chip', { hasText: 'Business Process' }).first().click()
    await modal.getByLabel('Titel *').fill('Zahlungsverkehr')
    await modal.getByRole('button', { name: 'Anlegen & in View platzieren' }).click()

    await expect(canvasNode(page, 'Core Banking')).toBeVisible()
    await expect(canvasNode(page, 'Zahlungsverkehr')).toBeVisible()

    // Connect them with a Serving relationship
    await openCanvasInsertMenu(page, 'Beziehung …')
    await modal.getByPlaceholder('Quelle nach Titel/Typ/Alias filtern …').fill('Core Banking')
    await modal.locator('.endpoint-col').first().locator('select').selectOption({ index: 0 })
    await modal.getByPlaceholder('Ziel nach Titel/Typ/Alias filtern …').fill('Zahlungsverkehr')
    await modal.locator('.endpoint-col').nth(1).locator('select').selectOption({ index: 0 })
    await modal.getByLabel('Beziehungstyp *').selectOption('Serving')
    await modal.getByRole('button', { name: 'Beziehung anlegen', exact: true }).click()

    await expect(page.locator('.ea-edge-group')).toHaveCount(1)

    // Place Core Banking in View B as an existing element
    await page.locator('.explorer-panel').getByText('View B', { exact: true }).click()
    await openCanvasInsertMenu(page, 'Vorhandenes Element …')
    await modal.getByPlaceholder(/Nach Titel oder Alias suchen/).fill('Core Banking')
    await modal.getByRole('button', { name: 'Platzieren', exact: true }).click()
    await expect(canvasNode(page, 'Core Banking')).toBeVisible()

    // Record initial coordinates of Core Banking in View B's Layout inspector section
    await canvasNode(page, 'Core Banking').click()
    await page.getByRole('button', { name: 'Layout', exact: true }).first().click()
    const coordsInViewB = page.locator('[data-section-id="layout"] .coords-row strong').first()
    const initialCoordsText = (await coordsInViewB.textContent())?.trim()
    expect(initialCoordsText).toMatch(/^x=-?\d+, y=-?\d+$/)

    // Switch to View A: rename Core Banking and move it on the canvas
    await page.locator('.explorer-panel').getByText('View A', { exact: true }).click()
    await canvasNode(page, 'Core Banking').click()
    await page.getByLabel('Titel *', { exact: true }).fill('Core Banking v2')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()

    const nodeInABox = await canvasNode(page, 'Core Banking v2').boundingBox()
    expect(nodeInABox).not.toBeNull()
    await page.mouse.move(nodeInABox!.x + nodeInABox!.width / 2, nodeInABox!.y + nodeInABox!.height / 2)
    await page.mouse.down()
    await page.mouse.move(nodeInABox!.x + 180, nodeInABox!.y + 90, { steps: 10 })
    await page.mouse.up()

    // Invariant check in View B: title updated semantically, position remained independent
    await page.locator('.explorer-panel').getByText('View B', { exact: true }).click()
    await expect(canvasNode(page, 'Core Banking v2')).toBeVisible()
    await canvasNode(page, 'Core Banking v2').click()
    await expect(page.locator('[data-section-id="layout"] .coords-row strong').first()).toHaveText(
      initialCoordsText!,
    )

    // Remove representation only in View B -> node gone in View B, element stays in Explorer & View A
    await page.getByRole('button', { name: 'Darstellung aus dieser View entfernen' }).click()
    await expect(canvasNode(page, 'Core Banking v2')).toHaveCount(0)
    await expect(page.locator('.explorer-panel').getByText('Core Banking v2', { exact: true })).toBeVisible()

    // Switch back to View A, verify element still placed & test view governance (status + lock)
    await page.locator('.explorer-panel').getByText('View A', { exact: true }).click()
    await expect(canvasNode(page, 'Core Banking v2')).toBeVisible()

    await page.getByRole('button', { name: 'Status der View', exact: true }).click()
    await page.getByRole('menuitem', { name: 'Freigegeben' }).click()
    await expect(page.getByRole('button', { name: 'Status der View', exact: true })).toContainText(
      'Freigegeben',
    )

    await page.getByRole('button', { name: 'View schreibschützen' }).click()
    await expect(page.locator('.canvas-toolbar').getByText('Schreibgeschützt')).toBeVisible()
    await expect(page.getByRole('button', { name: 'Einfügen', exact: true })).toHaveCount(0)

    await page.getByRole('button', { name: 'Schreibschutz aufheben' }).click()
    await expect(page.getByRole('button', { name: 'Einfügen', exact: true })).toBeVisible()

    // PNG & PDF exports
    await page.getByRole('button', { name: 'Teilen', exact: true }).click()
    const [pngDownload] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('menuitem', { name: 'Als PNG exportieren' }).click(),
    ])
    const pngBytes = readFileSync((await pngDownload.path())!)
    expect(Array.from(pngBytes.slice(0, 4))).toEqual([0x89, 0x50, 0x4e, 0x47])

    await page.getByRole('button', { name: 'Teilen', exact: true }).click()
    const [pdfDownload] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('menuitem', { name: 'Als PDF exportieren' }).click(),
    ])
    const pdfHeader = new TextDecoder().decode(readFileSync((await pdfDownload.path())!).slice(0, 5))
    expect(pdfHeader).toBe('%PDF-')

    // Ephemeral passwordless view export link via MCP PAT + unauthenticated browser context
    const patResp = await aliceApi.post<{ rawToken: string }>('/api/mcp/tokens', {
      name: uniqueName('E2E Export PAT'),
      scopes: ['read'],
    })
    const mcpResp = await request.post('/api/mcp', {
      headers: {
        Authorization: `Bearer ${patResp.rawToken}`,
        Accept: 'application/json, text/event-stream',
        'Content-Type': 'application/json',
      },
      data: {
        jsonrpc: '2.0',
        id: 'e2e-export',
        method: 'tools/call',
        params: {
          name: 'get_view_export_link',
          arguments: {
            projectId: ws.project.id,
            viewIdOrName: 'View A',
          },
        },
      },
    })
    expect(mcpResp.ok(), await mcpResp.text()).toBeTruthy()
    const mcpJson = (await mcpResp.json()) as {
      result: { isError: boolean; content: Array<{ text: string }> }
    }
    expect(mcpJson.result.isError).toBe(false)
    const linkPayload = JSON.parse(mcpJson.result.content[0].text) as { exportUrl: string }
    const exportHash = linkPayload.exportUrl.split('#token=')[1]
    expect(exportHash).toBeTruthy()

    const anonCtx = await browser.newContext()
    try {
      const anonPage = await anonCtx.newPage()
      await anonPage.goto(`/export/view#token=${exportHash}`)
      await expect(anonPage.locator('.export-shell')).toHaveAttribute('data-export-status', 'ready')
      await expect(anonPage.locator('.vue-flow__node').getByText('Core Banking v2')).toBeVisible()

      const invalidPage = await anonCtx.newPage()
      await invalidPage.goto('/export/view#token=exp_invalid_token_value')
      await expect(invalidPage.getByText('Export-Link nicht verfügbar')).toBeVisible()
    } finally {
      await anonCtx.close()
    }
  })
})
