import type { Page } from '@playwright/test'
import type { CreateRelationshipResponse, ModelElementDto, ViewNodeDto } from '../src/types/models'
import { createIsolatedWorkspace, expect, test, waitForStudioReady } from './fixtures'

async function edgeMidpoint(page: Page, id: string, fraction = 0.5) {
  return page.locator(`.vue-flow__edge[data-id="${id}"] .vue-flow__edge-interaction`).evaluate((element, fraction) => {
    const path = element as SVGPathElement
    const point = path.getPointAtLength(path.getTotalLength() * fraction).matrixTransform(path.getScreenCTM()!)
    return { x: point.x, y: point.y }
  }, fraction)
}

async function drag(page: Page, from: { x: number; y: number }, to: { x: number; y: number }) {
  await page.mouse.move(from.x, from.y)
  await page.mouse.down()
  await page.mouse.move(to.x, to.y, { steps: 15 })
  await page.mouse.up()
}

test('connects to and from an ArchiMate edge and renders the connections after reload', async ({ aliceApi, alicePage: page }) => {
  const { basePath, pkg, view, viewUrl } = await createIsolatedWorkspace(aliceApi, {
    name: 'ArchiMate relationship endpoints',
  })
  const add = (elementType: string, title: string, x: number, y: number) =>
    aliceApi.post<{ element: ModelElementDto; node: ViewNodeDto }>(
      `${basePath}/views/${view!.id}/nodes/create-element`,
      { packageId: pkg!.id, elementType, title, x, y },
    )
  const source = await add('ArchiMate_BusinessProcess', 'Quelle', 100, 100)
  const target = await add('ArchiMate_BusinessProcess', 'Ziel', 650, 100)
  const grouping = await add('ArchiMate_Grouping', 'Gruppe', 375, 380)
  const { viewEdge } = await aliceApi.post<CreateRelationshipResponse>(`${basePath}/relationships`, {
    sourceElementId: source.element.id,
    targetElementId: target.element.id,
    viewId: view!.id,
    sourceNodeId: source.node.id,
    targetNodeId: target.node.id,
    relationshipType: 'Flow',
    name: 'Testfluss',
  })
  const edgeId = viewEdge!.id
  await page.goto(viewUrl!)
  await waitForStudioReady(page)
  await expect(page.locator('.ea-edge-group')).toHaveCount(1)

  const handle = (nodeId: string, side: string) =>
    page.locator(`.vue-flow__node[data-id="${nodeId}"] .vue-flow__handle[data-handleid="${side}"]`)
  // Playwright waits for the handle to receive pointer events after the initial fit animation.
  await handle(grouping.node.id, 'top').hover()
  const sourceHandle = await handle(grouping.node.id, 'top').boundingBox()
  expect(sourceHandle).not.toBeNull()
  await drag(page, { x: sourceHandle!.x + sourceHandle!.width / 2, y: sourceHandle!.y + sourceHandle!.height / 2 },
    await edgeMidpoint(page, edgeId, 0.38))

  const modal = page.locator('.modal-card')
  await expect(modal.getByText('Testfluss', { exact: true })).toBeVisible()
  await modal.getByLabel('Beziehungstyp *').selectOption('Aggregation')
  await modal.getByRole('button', { name: 'Beziehung anlegen', exact: true }).click()
  await expect(page.locator('.ea-edge-group')).toHaveCount(2)
  const point = await edgeMidpoint(page, edgeId)
  await page.mouse.click(point.x, point.y)
  const anchor = page.locator(`.vue-flow__node[data-id="edge-anchor:${edgeId}"] .vue-flow__handle[data-handleid="source"]`)
  await expect(anchor).toBeVisible()
  await expect(anchor).toHaveClass(/connectablestart/)
  const anchorBox = (await anchor.boundingBox())!
  await expect.poll(() => anchor.evaluate(element => {
    const bounds = element.getBoundingClientRect()
    return document.elementFromPoint(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2) === element
  })).toBe(true)
  const targetHandle = (await handle(target.node.id, 'bottom').boundingBox())!
  await drag(page, { x: anchorBox.x + anchorBox.width / 2, y: anchorBox.y + anchorBox.height / 2 },
    { x: targetHandle.x + targetHandle.width / 2, y: targetHandle.y + targetHandle.height / 2 })
  await expect(modal.getByLabel('Beziehungstyp *')).toHaveValue('Association')
  await modal.getByRole('button', { name: 'Beziehung anlegen', exact: true }).click()
  await expect(page.locator('.ea-edge-group')).toHaveCount(3)

  await page.reload()
  await waitForStudioReady(page)
  await expect(page.locator('.ea-edge-group')).toHaveCount(3)
  await expect.poll(async () => page.locator('.vue-flow').evaluate((canvas, edgeId) => {
    const parentPath = canvas.querySelector<SVGPathElement>(
      `.vue-flow__edge[data-id="${edgeId}"] .vue-flow__edge-interaction`,
    )!
    const midpoint = parentPath.getPointAtLength(parentPath.getTotalLength() / 2)
    const attachedPaths = canvas.querySelectorAll<SVGPathElement>(
      `.vue-flow__edge:not([data-id="${edgeId}"]) .vue-flow__edge-interaction`,
    )
    if (attachedPaths.length !== 2) return Infinity
    return Math.max(...Array.from(attachedPaths, path => {
      const start = path.getPointAtLength(0)
      const end = path.getPointAtLength(path.getTotalLength())
      return Math.min(Math.hypot(start.x - midpoint.x, start.y - midpoint.y),
        Math.hypot(end.x - midpoint.x, end.y - midpoint.y))
    }))
  }, edgeId)).toBeLessThan(1)
})
