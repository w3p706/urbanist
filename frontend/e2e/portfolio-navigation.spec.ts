import { readFileSync } from 'node:fs'
import {
  canvasNode,
  createIsolatedWorkspace,
  createModelElement,
  createNodeWithElement,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Portfolio navigation, filters, exports and area shortcuts (TP-S0-06, TP-S10, TP-S11-04)', () => {
  test('switches workspace areas with Alt+1 … Alt+6 and never while typing', async ({
    aliceApi,
    alicePage: page,
  }) => {
    const ws = await createIsolatedWorkspace(aliceApi, { name: uniqueName('E2E Shortcuts') })
    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    const expectations: Array<[string, RegExp]> = [
      ['Alt+Digit2', /\/portfolio\/overview/],
      ['Alt+Digit3', /\/transformation\/roadmap/],
      ['Alt+Digit4', /\/quality\/ownership/],
      ['Alt+Digit5', /\/comments$/],
      ['Alt+Digit6', /\/settings\/general/],
      ['Alt+Digit1', /\/v\/|\/projects\/[0-9a-f-]+$/],
    ]
    for (const [combo, url] of expectations) {
      await page.keyboard.press(combo)
      await expect(page).toHaveURL(url)
    }

    // While typing in a text field the shortcut must not switch the area
    await page.keyboard.press('Alt+Digit6')
    await expect(page).toHaveURL(/\/settings\/general/)
    await page.getByLabel('Workspace-Name').focus()
    await page.keyboard.press('Alt+Digit2')
    await expect(page).toHaveURL(/\/settings\/general/)
  })

  test('portfolio sub pages, search, filter chips and matrix exports work', async ({
    aliceApi,
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Portfolio Navigation'),
      packageName: 'Landschaft',
      viewName: 'Anwendungen',
      viewType: 'ArchiMateApplication',
    })
    const pkgId = ws.pkg!.id
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: pkgId,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Altsystem Abrechnung',
      alias: 'APP-10',
      x: 80,
      y: 80,
    })
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: pkgId,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Kundenportal Neu',
      alias: 'APP-11',
      x: 320,
      y: 80,
    })
    await createModelElement(aliceApi, ws.project.id, {
      packageId: pkgId,
      elementType: 'ArchiMate_SystemSoftware',
      title: 'Oracle 19c',
      alias: 'TECH-10',
    })

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)
    await openWorkspaceArea(page, 'Portfolio')
    await expect(page).toHaveURL(/\/portfolio\/overview/)

    // TP-S10-01: the three sub pages are reachable via the sub navigation
    const subNav = page.getByRole('navigation', { name: 'Unterseiten des Portfolios' })
    await expect(subNav.getByRole('link', { name: 'Übersicht', exact: true })).toBeVisible()
    await subNav.getByRole('link', { name: 'Technologien', exact: true }).click()
    await expect(page).toHaveURL(/\/portfolio\/technologies/)
    await expect(page.getByRole('button', { name: 'Aktionen für Oracle 19c' })).toBeVisible()

    await subNav.getByRole('link', { name: 'Applikationen', exact: true }).click()
    await expect(page).toHaveURL(/\/portfolio\/applications/)
    await expect(page.getByRole('button', { name: 'Aktionen für Altsystem Abrechnung' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Aktionen für Kundenportal Neu' })).toBeVisible()

    // TP-S10-02: free-text search narrows the list
    const search = page.getByRole('search').getByRole('searchbox')
    await search.fill('Altsystem')
    await expect(page.getByRole('button', { name: 'Aktionen für Altsystem Abrechnung' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Aktionen für Kundenportal Neu' })).toHaveCount(0)
    await search.fill('')
    await expect(page.getByRole('button', { name: 'Aktionen für Kundenportal Neu' })).toBeVisible()

    // TP-S10-02: a filter shows up as a chip under "Aktive Filter" and can be removed again
    await page.getByRole('button', { name: 'Filter', exact: true }).click()
    await page
      .locator('.filter-panel .filter-field', { hasText: 'Kritikalität' })
      .locator('select')
      .selectOption({ index: 1 })
    await page.keyboard.press('Escape')
    const chip = page.getByRole('button', { name: /Filter entfernen: Kritikalität/ })
    await expect(chip).toBeVisible()
    await chip.click()
    await expect(chip).toHaveCount(0)

    // TP-S10-05: matrix export as PNG and PDF from the overview
    await subNav.getByRole('link', { name: 'Übersicht', exact: true }).click()
    await expect(page.getByRole('img', { name: /Portfoliomatrix/i })).toBeVisible()

    await page.getByRole('button', { name: 'Exportieren', exact: true }).click()
    const [png] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('menuitem', { name: 'Matrix als PNG' }).click(),
    ])
    expect(Array.from(readFileSync((await png.path())!).slice(0, 4))).toEqual([0x89, 0x50, 0x4e, 0x47])

    await page.getByRole('button', { name: 'Exportieren', exact: true }).click()
    const [pdf] = await Promise.all([
      page.waitForEvent('download'),
      page.getByRole('menuitem', { name: 'Matrix als PDF' }).click(),
    ])
    expect(new TextDecoder().decode(readFileSync((await pdf.path())!).slice(0, 5))).toBe('%PDF-')

    // TP-S10-06: "Im Portfolio öffnen" from the element inspector
    await openWorkspaceArea(page, 'Modell')
    await canvasNode(page, 'Altsystem Abrechnung').click()
    await page.getByRole('button', { name: /Im Portfolio öffnen/ }).click()
    await expect(page).toHaveURL(/\/portfolio\//)
    await expect(page.locator('body')).toContainText('Altsystem Abrechnung')
  })

  test('explorer filter "Nur meine Entitäten" shows only elements the user owns (TP-S11-04)', async ({
    aliceApi,
    aliceSession,
    alicePage: page,
  }) => {
    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('E2E Eigene Entitäten'),
      packageName: 'Landschaft',
      viewName: 'Sicht',
      viewType: 'ArchiMateApplication',
    })
    const mine = await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Mein System',
      x: 80,
      y: 80,
    })
    await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Fremdes System',
      x: 300,
      y: 80,
    })
    await aliceApi.patch(`${ws.basePath}/elements/${mine.element.id}`, {
      ownerUserId: aliceSession.user.id,
    })

    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    const explorer = page.locator('.explorer-panel')
    await explorer.getByText('Nur meine Entitäten').click()

    // Open the package level so that the elements become visible in the tree
    const expand = page.getByRole('button', { name: 'Eine Ebene aufklappen' })
    for (let level = 0; level < 3 && (await expand.isEnabled()); level++) {
      await expand.click()
    }

    await expect(explorer.getByText('Mein System', { exact: true })).toBeVisible()
    await expect(explorer.getByText('Fremdes System', { exact: true })).toHaveCount(0)

    await explorer.getByText('Nur meine Entitäten').click()
    await expect(explorer.getByText('Fremdes System', { exact: true })).toBeVisible()
  })
})
