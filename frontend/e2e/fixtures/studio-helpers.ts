import { expect, type Locator, type Page } from '@playwright/test'

export type StudioAreaLabel =
  | 'Modell'
  | 'Portfolio'
  | 'Transformation'
  | 'Qualität'
  | 'Kommentare'
  | 'Einstellungen'

export async function waitForStudioReady(page: Page): Promise<void> {
  await expect(page.getByRole('img', { name: 'Echtzeit-Synchronisation aktiv' })).toBeVisible({
    timeout: 15_000,
  })
}

export async function openWorkspaceArea(page: Page, area: StudioAreaLabel): Promise<void> {
  const rail = page.getByRole('navigation', { name: 'Workspace-Bereiche' })
  await rail.getByRole('link', { name: area, exact: true }).click()
}

export function canvasNode(page: Page, title: string): Locator {
  return page.locator('.vue-flow__node', { hasText: title })
}

export function canvasNodeWrap(page: Page, title: string): Locator {
  return canvasNode(page, title).locator('.ea-node-wrap')
}

export async function openCanvasInsertMenu(
  page: Page,
  itemLabel: 'Neues Element …' | 'Vorhandenes Element …' | 'Aus Katalog …' | 'Beziehung …',
): Promise<void> {
  await page.getByRole('button', { name: 'Einfügen', exact: true }).click()
  await page.getByRole('menuitem', { name: itemLabel, exact: true }).click()
}
