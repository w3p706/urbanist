import type { Page } from '@playwright/test'
import type { ProjectWorkspaceDto } from '@/types/models'
import {
  createIsolatedWorkspace,
  createNodeWithElement,
  expect,
  importSampleIntoWorkspace,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

/** Node on the canvas whose visible title is exactly `title` (avoids partial matches like Order vs. OrderItem). */
function nodeByTitle(page: Page, title: string) {
  return page
    .locator('.vue-flow__node')
    .filter({ has: page.getByText(title, { exact: true }) })
    .first()
}

async function openViewByName(
  page: Page,
  workspace: ProjectWorkspaceDto,
  viewName: string,
): Promise<void> {
  const view = workspace.views.find((v) => v.name === viewName)
  expect(view, `View "${viewName}" fehlt im importierten Sample`).toBeDefined()
  await page.goto(`/v/${view!.shortCode}`)
  await waitForStudioReady(page)
}

test('ArchiMate connectors render at model size and keep their variant on reload', async ({
  aliceApi,
  alicePage: page,
}) => {
  const ws = await createIsolatedWorkspace(aliceApi)
  const createNode = (elementType: string, title: string, x: number) =>
    createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id, elementType, title, x, y: 100,
    })
  const start = await createNode('ArchiMate_BusinessProcess', 'Start', 100)
  const and = await createNode('ArchiMate_AndJunction', '', 380)
  const or = await createNode('ArchiMate_OrJunction', 'Entscheid', 450)
  const end = await createNode('ArchiMate_BusinessProcess', 'Ziel', 520)

  for (const [from, to] of [[start, and], [and, or], [or, end]] as const) {
    await aliceApi.post(`${ws.basePath}/relationships`, {
      sourceElementId: from.element.id,
      targetElementId: to.element.id,
      relationshipType: 'Triggering',
      viewId: ws.view!.id,
      sourceNodeId: from.node.id,
      targetNodeId: to.node.id,
    })
  }

  await page.goto(ws.viewUrl!)
  await waitForStudioReady(page)
  const andSymbol = page.locator('.junction-symbol').filter({ has: page.locator('circle[fill]:not([fill="white"])') })
  const orSymbol = nodeByTitle(page, 'Entscheid').locator('.junction-symbol')
  await expect(andSymbol).toBeVisible()
  await expect(orSymbol.locator('circle')).toHaveAttribute('fill', 'white')
  await expect(andSymbol.locator('..')).toHaveCSS('width', '20px')
  await expect(page.locator('.ea-edge-group')).toHaveCount(3)

  await andSymbol.click()
  await expect(page.getByLabel('Titel', { exact: true })).toHaveValue('')
  await page.getByLabel('Variante').selectOption('ArchiMate_OrJunction')
  await expect(page.locator('.junction-symbol circle[fill="white"]')).toHaveCount(2)
  await page.reload()
  await waitForStudioReady(page)
  await expect(page.locator('.junction-symbol circle[fill="white"]')).toHaveCount(2)
  await expect(page.locator('.ea-edge-group')).toHaveCount(3)
})

test.describe('Notations: UML and BPMN render and stay editable (TP-S3, TP-S4)', () => {
  test('UML class and sequence views from the showcase sample render nodes and edges (TP-S3-01, TP-S3-02)', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E UML'),
      withStarterModel: false,
    })
    await importSampleIntoWorkspace(aliceApi, ws.project.id, 'uml251-showcase.v1.json')
    const workspace = await aliceApi.get<ProjectWorkspaceDto>(`/api/projects/${ws.project.id}/workspace`)

    // Class diagram: classes, an interface and relationships are drawn
    await openViewByName(page, workspace, 'Klassendiagramm Order-Domäne')
    for (const title of ['Order', 'OrderItem', 'BaseEntity', 'IPricingService']) {
      await expect(nodeByTitle(page, title)).toBeVisible()
    }
    await expect.poll(() => page.locator('.ea-edge-group').count()).toBeGreaterThan(0)

    // Selecting a class shows its semantic data in the inspector
    await nodeByTitle(page, 'Order').click()
    await expect(page.getByLabel('Titel *', { exact: true })).toHaveValue('Order')

    // Sequence diagram: lifelines and messages are drawn
    await openViewByName(page, workspace, 'Sequenzdiagramm Bestellabschluss')
    await expect.poll(() => page.locator('.vue-flow__node').count()).toBeGreaterThanOrEqual(3)
    await expect.poll(() => page.locator('.ea-edge-group').count()).toBeGreaterThan(0)
  })

  test('BPMN collaboration view shows pools, lanes, tasks and gateways with sequence flows (TP-S4-01, TP-S4-02)', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E BPMN'),
      withStarterModel: false,
    })
    await importSampleIntoWorkspace(aliceApi, ws.project.id, 'order-fulfillment-bpmn.v1.json')
    const workspace = await aliceApi.get<ProjectWorkspaceDto>(`/api/projects/${ws.project.id}/workspace`)

    await openViewByName(page, workspace, 'Auftragsabwicklung (Kollaboration)')

    for (const title of [
      'Kunde',
      'Auftragsabwicklung',
      'Vertrieb',
      'ERP & Logistik',
      'Auftrag eingegangen',
      'Auftrag prüfen',
      'Auftrag gültig?',
      'Auftrag abgeschlossen',
    ]) {
      await expect(nodeByTitle(page, title)).toBeVisible()
    }
    await expect.poll(() => page.locator('.ea-edge-group').count()).toBeGreaterThan(0)

    // The gateway is a regular, selectable element with its own semantic record
    await nodeByTitle(page, 'Auftrag gültig?').click()
    await expect(page.getByLabel('Titel *', { exact: true })).toHaveValue('Auftrag gültig?')
  })
})
