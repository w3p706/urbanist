import { readFileSync } from 'node:fs'
import {
  expect,
  getSampleFilePath,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test('create workspace, rename, import sample JSON, export JSON, and delete workspace', async ({
  alicePage: page,
}) => {
  const initialName = uniqueName('E2E Import Workspace')
  const renamedName = `${initialName} – Aktualisiert`

  // Open home page and switch to Workspaces tab
  await page.goto('/projects?tab=projects')
  await page.getByRole('button', { name: 'Neuen Workspace anlegen' }).first().click()

  await page.getByLabel('Workspace-Name *').fill(initialName)
  await page.getByLabel('Beschreibung', { exact: true }).fill('Erstellt im E2E-Test')
  await page.getByRole('button', { name: 'Workspace anlegen & öffnen' }).click()

  await expect(page).toHaveURL(/\/projects\/[0-9a-f-]+$/)
  await waitForStudioReady(page)
  await expect(page.locator('.empty-project-box')).toContainText('Start bei null')

  // Rename workspace in Einstellungen -> Allgemein
  await openWorkspaceArea(page, 'Einstellungen')
  await expect(page.getByRole('heading', { name: 'Allgemein' })).toBeVisible()
  await page.getByLabel('Workspace-Name').fill(renamedName)
  await page.getByLabel('Beschreibung').fill('Aktualisierte Beschreibung')
  await page.getByRole('button', { name: 'Speichern', exact: true }).click()

  await expect(page.getByRole('banner')).toContainText(renamedName)

  // Import sample JSON in Einstellungen -> Daten
  await page.getByRole('link', { name: 'Daten', exact: true }).click()
  await expect(page.getByRole('heading', { name: /JSON-Import in/ })).toBeVisible()

  await page
    .locator('input[type="file"][accept=".json,application/json"]')
    .setInputFiles(getSampleFilePath('gasportfolio-example.v1.json'))

  const importBtn = page.getByRole('button', { name: 'JSON importieren', exact: true })
  await expect(importBtn).toBeEnabled()
  await importBtn.click()

  // Non-empty workspace automatically replaces the import form with the blocked hint
  await expect(page.getByText('Ein JSON-Import ist nur in einen leeren Workspace möglich.')).toBeVisible()

  // Switch back to Modell and verify explorer is populated
  await openWorkspaceArea(page, 'Modell')
  await expect(page.locator('.explorer-stats')).toContainText('Elemente')
  await expect(page.locator('.vue-flow__node').first()).toBeVisible()

  // Export JSON from Einstellungen -> Daten and validate payload
  await openWorkspaceArea(page, 'Einstellungen')
  await page.getByRole('link', { name: 'Daten', exact: true }).click()

  const [download] = await Promise.all([
    page.waitForEvent('download'),
    page.getByRole('button', { name: 'JSON exportieren', exact: true }).click(),
  ])
  expect(download.suggestedFilename()).toMatch(/\.v1\.json$/)
  const exportedPath = await download.path()
  expect(exportedPath).toBeTruthy()
  const exportedJson = JSON.parse(readFileSync(exportedPath!, 'utf8')) as {
    schemaVersion?: string
    elements?: unknown[]
    views?: unknown[]
  }
  expect(exportedJson.schemaVersion).toBe('1.0')
  expect(Array.isArray(exportedJson.elements) && exportedJson.elements.length > 0).toBe(true)
  expect(Array.isArray(exportedJson.views) && exportedJson.views.length > 0).toBe(true)

  // Delete workspace and verify it disappears from Workspaces overview
  page.once('dialog', (dialog) => dialog.accept())
  await page.getByRole('button', { name: 'Workspace löschen', exact: true }).click()
  await expect(page).toHaveURL(/\/projects$/)

  await page.getByRole('tab', { name: 'Workspaces', exact: true }).click()
  await expect(page.locator('.project-card').filter({ hasText: renamedName })).toHaveCount(0)
})
