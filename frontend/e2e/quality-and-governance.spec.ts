import {
  createIsolatedWorkspace,
  createNodeWithElement,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Quality, Ownership, Reviews & My Entities', () => {
  test('assigns owner, improves quality score via quick edit, marks reviewed, and navigates from Meine Entitäten', async ({
    aliceApi,
    alicePage: page,
    aliceSession,
  }) => {
    const appTitle = uniqueName('Billing Gateway')

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('Quality Workspace'),
      modelName: 'Architektur',
      packageName: 'Services',
      viewName: 'Service-Übersicht',
    })
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: appTitle,
      description: '',
      x: 120,
      y: 120,
    })

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    // Open Qualität -> Verantwortung
    await openWorkspaceArea(page, 'Qualität')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/quality`))

    await page.getByRole('tab', { name: /Ohne Owner/ }).click()
    const row = page.locator('tr.ow-row', { hasText: appTitle })
    await expect(row).toBeVisible()

    const initialScoreText = (await row.locator('.col-quality').textContent()) ?? ''
    const initialScore = Number.parseInt(initialScoreText.replace(/\D+/g, ''), 10)

    // Assign Alice as Owner inline
    await row.locator('select.owner-select').selectOption(aliceSession.user.id)

    // Switch to "Alle Entitäten" (or "Meine Entitäten") and open Schnellpflege
    await page.getByRole('tab', { name: /Meine Entitäten/ }).click()
    const ownedRow = page.locator('tr.ow-row', { hasText: appTitle })
    await expect(ownedRow).toBeVisible()

    await ownedRow.getByRole('button', { name: 'Schnellpflege öffnen' }).click()
    const editRow = page.locator('tr.ow-edit-row')
    await editRow.getByLabel('Beschreibung').fill('Zentrale Abrechnungsschnittstelle für Partner.')
    await editRow.getByRole('button', { name: 'Speichern', exact: true }).click()

    // Mark reviewed inline and check improved score
    await ownedRow.getByRole('button', { name: 'Als geprüft markieren' }).click()
    await expect
      .poll(async () => {
        const txt = (await ownedRow.locator('.col-quality').textContent()) ?? ''
        return Number.parseInt(txt.replace(/\D+/g, ''), 10)
      })
      .toBeGreaterThan(initialScore)

    // Verify in Qualität -> Reviews
    await page.getByRole('link', { name: 'Reviews', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/quality/reviews`))
    const reviewPanel = page.getByRole('region', { name: 'Reviews' })
    await reviewPanel.getByLabel('Modellelemente suchen').fill(appTitle)
    await expect(reviewPanel).toContainText(appTitle)
    await expect(reviewPanel.locator('.status-pill.status-ok').first()).toBeVisible()
    await expect(reviewPanel).toContainText(aliceSession.user.displayName)

    // Verify cross-workspace "Meine Entitäten" on /projects?tab=owned and jump back into workspace
    await page.goto('/projects?tab=owned')
    const myEntitiesSection = page.getByRole('region', { name: 'Meine Entitäten' })
    await expect(myEntitiesSection).toBeVisible()
    await myEntitiesSection.getByPlaceholder('Suchen …').fill(appTitle)

    const card = myEntitiesSection.locator('.eq-card', { hasText: appTitle })
    await expect(card).toBeVisible()
    await card.getByRole('button', { name: 'Im Workspace öffnen' }).click()

    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/quality/ownership`))
  })
})
