import type { ProjectWorkspaceDto } from '@/types/models'
import {
  canvasNode,
  createIsolatedWorkspace,
  createNodeWithElement,
  expect,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Inspector metadata: tags, Markdown notes and usage (TP-S6-01, TP-S6-04)', () => {
  test('saves tags and Markdown notes, renders them safely and keeps them after reload', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Metadaten'),
      modelName: 'Architektur',
      packageName: 'Applikationen',
      viewName: 'Landschaft',
      viewType: 'ArchiMateApplication',
    })
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Zahlungsportal',
      x: 120,
      y: 120,
    })

    // Anything that reaches the DOM as a real <script> would execute and set this flag
    await page.addInitScript(() => {
      ;(window as unknown as { __xss?: boolean }).__xss = false
    })

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)
    await canvasNode(page, 'Zahlungsportal').click()

    // Tag slaPercent = 99.9
    await page.getByRole('button', { name: 'Tag', exact: true }).click()
    await page.getByPlaceholder('Schlüssel').last().fill('slaPercent')
    await page.getByPlaceholder('Wert').last().fill('99.9')

    // Markdown notes incl. a script payload that must never be rendered as HTML
    await page.getByLabel('Notizen (Markdown)', { exact: true }).fill(
      [
        '## Betriebsnotiz',
        '',
        '- Wartungsfenster: Sonntag 02:00',
        '- Ansprechperson: Team Zahlungen',
        '',
        '<script>window.__xss = true</script>',
      ].join('\n'),
    )
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()

    // The node shows the notes indicator after saving
    await expect(canvasNode(page, 'Zahlungsportal').getByTitle('Markdown-Notizen vorhanden').first()).toBeVisible()

    // Reload: tag and notes are persisted
    await page.reload()
    await waitForStudioReady(page)
    await canvasNode(page, 'Zahlungsportal').click()
    await expect(page.getByPlaceholder('Schlüssel').first()).toHaveValue('slaPercent')
    await expect(page.getByPlaceholder('Wert').first()).toHaveValue('99.9')

    // Preview renders the heading and the list; the script text stays inert
    await page.getByRole('button', { name: 'Vorschau', exact: true }).click()
    const rendered = page.locator('.md-rendered')
    await expect(rendered.getByRole('heading', { name: 'Betriebsnotiz' })).toBeVisible()
    await expect(rendered.getByRole('listitem')).toHaveCount(2)
    await expect(rendered.locator('script')).toHaveCount(0)
    expect(await page.evaluate(() => (window as unknown as { __xss?: boolean }).__xss)).toBe(false)
  })

  test('usage section links an element to the other views that show it', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Verwendung'),
      modelName: 'Architektur',
      packageName: 'Applikationen',
      viewName: 'Sicht Eins',
      viewType: 'ArchiMateApplication',
    })
    const created = await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Kernsystem',
      x: 100,
      y: 100,
    })

    // Second view that shows the same element
    const second = await aliceApi.post<{ id: string; shortCode: string }>(`${ws.basePath}/views`, {
      name: 'Sicht Zwei',
      packageId: ws.pkg!.id,
      viewType: 'ArchiMateApplication',
    })
    await aliceApi.post(`${ws.basePath}/views/${second.id}/nodes`, {
      elementId: created.element.id,
      x: 220,
      y: 140,
    })

    const workspace = await aliceApi.get<ProjectWorkspaceDto>(`${ws.basePath}/workspace`)
    expect(workspace.views.filter((v) => v.nodes.some((n) => n.elementId === created.element.id))).toHaveLength(2)

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)
    await canvasNode(page, 'Kernsystem').click()

    // Section "Verwendung" lists the other view; the link switches to it and keeps the element in focus
    const usage = page.locator('[data-section-id="usage"]').first()
    await expect(usage).toBeVisible()
    await usage.getByText('Sicht Zwei').first().click()
    await expect(page).toHaveURL(new RegExp(`/v/${second.shortCode}`))
    await expect(canvasNode(page, 'Kernsystem')).toBeVisible()
  })
})
