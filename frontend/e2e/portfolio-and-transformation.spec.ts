import {
  canvasNode,
  createIsolatedWorkspace,
  createModelElement,
  createNodeWithElement,
  createRelationship,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Portfolio, Synchronization Points & Transformation', () => {
  test('scores applications in Portfolio and tracks synchronization points in Transformation', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('Portfolio & Transformation'),
      modelName: 'Architektur',
      packageName: 'Roadmap',
      viewName: 'Transformationssicht',
      viewType: 'ArchiMateImplementationMigration',
    })
    const projectId = ws.project.id
    const pkgId = ws.pkg!.id
    const viewId = ws.view!.id

    const appLegacy = await createNodeWithElement(aliceApi, projectId, viewId, {
      packageId: pkgId,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Altsystem Billing',
      alias: 'APP-01',
      x: 80,
      y: 80,
    })
    const appTarget = await createNodeWithElement(aliceApi, projectId, viewId, {
      packageId: pkgId,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Cloud Billing',
      alias: 'APP-02',
      x: 340,
      y: 80,
    })
    await createModelElement(aliceApi, projectId, {
      packageId: pkgId,
      elementType: 'ArchiMate_SystemSoftware',
      title: 'PostgreSQL 17',
      alias: 'TECH-01',
    })
    await createModelElement(aliceApi, projectId, {
      packageId: pkgId,
      elementType: 'ArchiMate_Plateau',
      title: 'Ist-Architektur',
      alias: 'PL-0',
    })
    await createModelElement(aliceApi, projectId, {
      packageId: pkgId,
      elementType: 'ArchiMate_Plateau',
      title: 'Zielbild 2027',
      alias: 'PL-1',
    })
    await createNodeWithElement(aliceApi, projectId, viewId, {
      packageId: pkgId,
      elementType: 'ArchiMate_ImplementationEvent',
      title: 'Go-Live Billing',
      alias: 'SYNC-01',
      x: 210,
      y: 230,
    })

    await createRelationship(aliceApi, projectId, {
      sourceElementId: appLegacy.element.id,
      targetElementId: appTarget.element.id,
      relationshipType: 'Flow',
      viewId,
      sourceNodeId: appLegacy.node.id,
      targetNodeId: appTarget.node.id,
    })

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    // 1. Portfolio area: overview matrix + application assessment + reload persistence + CSV export
    await openWorkspaceArea(page, 'Portfolio')
    await expect(page).toHaveURL(new RegExp(`/projects/${projectId}/portfolio/overview`))
    await expect(page.getByRole('img', { name: /Portfoliomatrix/i })).toBeVisible()

    await page.getByRole('link', { name: 'Applikationen', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/projects/${projectId}/portfolio/applications`))

    await page.getByRole('button', { name: 'Aktionen für Altsystem Billing' }).click()
    await page.getByRole('menuitem', { name: 'Bewerten', exact: true }).click()
    await expect(page).toHaveURL(
      new RegExp(`/projects/${projectId}/portfolio/applications/${appLegacy.element.id}`),
    )

    // Score first business and first technical criterion
    await page.locator('.dim-section').first().locator('.score-btn', { hasText: '4' }).first().click()
    await page.locator('.dim-section').nth(1).locator('.score-btn', { hasText: '2' }).first().click()

    // Set manual recommendation override with justification
    await page.getByLabel('Manuelle Kategorie').selectOption('Migrate')
    await page.getByLabel(/Begründung/).fill('Ablösung durch Cloud Billing geplant.')
    await page.getByRole('button', { name: 'Speichern', exact: true }).click()

    await expect(page.locator('.active-override-banner')).toBeVisible()

    // Assign a target plateau status in Zielbild & Ausnahmen so Transformation -> Zielbild has data
    await page.getByRole('tab', { name: /Zielbild & Ausnahmen/ }).click()
    await page.getByLabel('Zielbildstatus im Plateau Zielbild 2027').selectOption('InTarget')
    const saveBtn = page.getByRole('button', { name: 'Speichern', exact: true })
    await saveBtn.click()
    await expect(saveBtn).toBeDisabled()

    // Reload and verify assessment & target status persistence
    await page.reload()
    await expect(page.getByLabel('Zielbildstatus im Plateau Zielbild 2027')).toHaveValue('InTarget')
    await page.getByRole('tab', { name: 'Bewertung', exact: true }).click()
    await expect(page.locator('.active-override-banner')).toBeVisible()
    await expect(page.getByLabel('Manuelle Kategorie')).toHaveValue('Migrate')

    // Return to Applikationen list and verify CSV export
    await page.getByRole('button', { name: 'Applikationen', exact: true }).click()
    await page.getByRole('button', { name: 'Exportieren', exact: true }).click()
    const [csvDownload] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('menuitem', { name: /Liste als CSV/ }).click(),
    ])
    expect(csvDownload.suggestedFilename()).toMatch(/\.csv$/i)

    // 2. Synchronization Point in Modell inspector
    await openWorkspaceArea(page, 'Modell')
    await canvasNode(page, 'Go-Live Billing').click()

    await page.getByRole('button', { name: 'Als Synchronisationspunkt kennzeichnen' }).click()
    await page.getByLabel('Ausgangsplateau *').selectOption({ label: 'Ist-Architektur' })
    await page.getByLabel('Zielplateau *').selectOption({ label: 'Zielbild 2027' })
    await page.getByRole('button', { name: 'Synchronisationspunkt speichern' }).click()

    await expect(page.locator('.sync-banner')).toContainText('Ist-Architektur')
    await expect(page.locator('.sync-banner')).toContainText('Zielbild 2027')

    await page.getByRole('button', { name: 'Kriterium', exact: true }).click()
    await page.getByPlaceholder('z. B. Betriebsübernahme bestätigt').fill('Lasttest erfolgreich bestanden')
    await page.locator('form.criterion-form').getByRole('button', { name: 'Kriterium hinzufügen', exact: true }).click()

    await page.getByRole('button', { name: 'Als erfüllt markieren' }).click()
    await expect(page.locator('.sync-progress')).toContainText('1 / 1 erfüllt')

    // 3. Transformation area: verify Fahrplan, Zielbild, Nachfolgen, and Übergänge
    await openWorkspaceArea(page, 'Transformation')
    await expect(page).toHaveURL(new RegExp(`/projects/${projectId}/transformation`))

    await page.getByRole('link', { name: 'Zielbild', exact: true }).click()
    await expect(page.locator('.transformation-area')).toContainText('Zielbild 2027')

    await page.getByRole('link', { name: 'Ablösungen', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/projects/${projectId}/transformation/successions`))

    await page.getByRole('link', { name: 'Übergänge', exact: true }).click()
    await expect(page.locator('.transformation-area')).toContainText('Go-Live Billing')
    await page.getByRole('button', { name: 'Go-Live Billing: Abnahmekriterien aufklappen' }).click()
    await expect(page.locator('.transformation-area')).toContainText('Lasttest erfolgreich bestanden')
    await expect(page.locator('.transformation-area')).toContainText('Erfüllt')
  })
})
