import type { DiagramViewDto, ModelElementDto, ViewpointDto } from '@/types/models'
import {
  canvasNode, createIsolatedWorkspace, expect, loginViaApi, openCanvasInsertMenu,
  test, uniqueName, waitForStudioReady,
} from './fixtures'

test('viewpoint filters follow the active view and preserve existing canvas nodes', async ({
  aliceApi, alicePage: page,
}) => {
  const ws = await createIsolatedWorkspace(aliceApi, { viewName: 'Ausgangsview' })
  const packageId = ws.pkg!.id
  const filter = (await aliceApi.get<ViewpointDto[]>(`${ws.basePath}/viewpoints`))
    .find((item) => item.name === 'Capability Map')!
  const eligible = await aliceApi.post<ModelElementDto>(`${ws.basePath}/elements`, {
    packageId, title: 'Zulässige Kompetenz', elementType: 'ArchiMate_Capability',
  })
  const deviation = await aliceApi.post<ModelElementDto>(`${ws.basePath}/elements`, {
    packageId, title: 'Bestehender Akteur', elementType: 'ArchiMate_BusinessActor',
  })
  const second = await aliceApi.post<DiagramViewDto>(`${ws.basePath}/views`, {
    packageId, name: 'Andere View', viewType: 'ArchiMateLayered',
  })
  await aliceApi.post(`${ws.basePath}/views/${ws.view!.id}/nodes`, { elementId: deviation.id, x: 100, y: 120 })
  await page.goto(ws.viewUrl!)
  await waitForStudioReady(page)
  const tree = page.locator('.explorer-panel')
  const treeSearch = tree.getByRole('textbox', { name: 'Elemente oder Views filtern' })
  const inspectorSelect = page.locator('#insp-viewpoint')
  await inspectorSelect.selectOption(filter.id)

  await treeSearch.fill(deviation.title)
  await expect(tree.getByText(deviation.title, { exact: true })).toHaveCount(0)
  await treeSearch.fill(eligible.title)
  await expect(tree.getByText(eligible.title, { exact: true })).toBeVisible()
  await treeSearch.clear()

  const node = canvasNode(page, deviation.title)
  await expect(node).toBeVisible()
  const toggle = page.getByRole('checkbox', { name: /Abweichungen hervorheben/ })
  await toggle.check()
  await expect(node.locator('.viewpoint-deviation')).toHaveCount(1)
  await toggle.uncheck()
  await expect(node.locator('.viewpoint-deviation')).toHaveCount(0)
  await expect(node).toBeVisible()

  await openCanvasInsertMenu(page, 'Neues Element …')
  const modal = page.locator('.modal-card')
  const typeSearch = modal.getByPlaceholder(/Typ suchen/)
  await typeSearch.fill('Business Actor')
  await expect(modal.locator('.type-chip')).toHaveCount(0)
  await typeSearch.fill('Capability')
  await expect(modal.locator('.type-chip')).toHaveCount(1)
  await modal.getByRole('button', { name: 'Abbrechen' }).click()

  await page.getByRole('button', { name: 'Schnellsuche öffnen' }).click()
  const search = page.getByRole('dialog', { name: 'Schnellsuche' })
  await search.getByRole('textbox').fill(deviation.title)
  await expect(search.getByText(deviation.title, { exact: true })).toHaveCount(0)
  await search.getByRole('textbox').fill(second.name)
  await expect(search.getByText(second.name, { exact: true })).toBeVisible()
  await search.getByText(second.name, { exact: true }).click()
  await treeSearch.fill(deviation.title)
  await expect(tree.getByText(deviation.title, { exact: true })).toBeVisible()

  await page.goto(ws.viewUrl!)
  await waitForStudioReady(page)
  await expect(inspectorSelect).toHaveValue(filter.id)
  await expect(node).toBeVisible()
  await page.getByRole('button', { name: 'Neu anlegen', exact: true }).click()
  await page.getByRole('menuitem', { name: 'View …', exact: true }).click()
  await modal.getByLabel('View-Name *').fill('Neue Capability-View')
  await modal.getByLabel('Viewpoint', { exact: true }).selectOption(filter.id)
  await modal.getByRole('button', { name: 'View anlegen', exact: true }).click()
  await expect(inspectorSelect).toHaveValue(filter.id)

  await page.goto(ws.viewUrl!)
  await waitForStudioReady(page)
  await inspectorSelect.selectOption('')
  await expect(toggle).toHaveCount(0)
  await expect(node).toBeVisible()
})

test('tenant administrator creates and removes a custom viewpoint shared across open workspaces', async ({
  request, aliceSession, aliceApi, alicePage, openSessionPage,
}) => {
  const crm = await createIsolatedWorkspace(aliceApi)
  const erp = await createIsolatedWorkspace(aliceApi)
  const snapshot = await aliceApi.get<{ tenantId: string }>(`${crm.basePath}/workspace`)
  const admin = await loginViaApi(request, 'admin@example.com', 'Admin1234!')
  const settings = await openSessionPage(admin, { tenantId: snapshot.tenantId })
  await settings.goto(`/admin/tenants/${snapshot.tenantId}/viewpoints`)
  await settings.getByRole('button', { name: 'Eigener Viewpoint' }).click()
  const form = settings.locator('.viewpoint-settings form')
  const name = uniqueName('Applikationsausfall')
  await form.getByRole('textbox', { name: 'Name', exact: true }).fill(name)
  await form.getByRole('checkbox', { name: 'Application Component', exact: true }).check()
  await form.getByRole('button', { name: 'Speichern' }).click()
  const definition = settings.locator('details').filter({ hasText: name })
  await expect(definition).toBeVisible()
  const viewpoint = (await aliceApi.get<ViewpointDto[]>(`${crm.basePath}/viewpoints`))
    .find((item) => item.name === name)!

  const erpPage = await openSessionPage(aliceSession)
  for (const [page, url] of [[alicePage, crm.viewUrl!], [erpPage, erp.viewUrl!]] as const) {
    await page.goto(url)
    await waitForStudioReady(page)
    await page.locator('#insp-viewpoint').selectOption(viewpoint.id)
    await expect(page.getByRole('checkbox', { name: /Abweichungen hervorheben/ })).toBeVisible()
  }

  const source = await aliceApi.post<ModelElementDto>(`${crm.basePath}/elements`, {
    packageId: crm.pkg!.id, title: 'Quelle', elementType: 'ArchiMate_ApplicationComponent',
  })
  const target = await aliceApi.post<ModelElementDto>(`${crm.basePath}/elements`, {
    packageId: crm.pkg!.id, title: 'Ziel', elementType: 'ArchiMate_ApplicationComponent',
  })
  const nodesPath = `${crm.basePath}/views/${crm.view!.id}/nodes`
  await aliceApi.post(nodesPath, { elementId: source.id, x: 100, y: 100 })
  await aliceApi.post(nodesPath, { elementId: target.id, x: 400, y: 100 })
  await expect(canvasNode(alicePage, target.title)).toBeVisible()

  await definition.locator('summary').click()
  await definition.getByRole('button', { name: 'Bearbeiten', exact: true }).click()
  for (const checkbox of await form.getByRole('group', { name: 'Beziehungstypen' }).getByRole('checkbox').all()) {
    await checkbox.uncheck()
  }
  await form.getByRole('checkbox', { name: /^Access/ }).check()
  await form.getByRole('checkbox', { name: /^Flow/ }).check()
  await form.getByRole('button', { name: 'Speichern' }).click()
  await expect(form).toHaveCount(0)

  await openCanvasInsertMenu(alicePage, 'Beziehung …')
  const relationshipDialog = alicePage.locator('.modal-card')
  const endpoints = relationshipDialog.locator('select[size="5"]')
  await endpoints.nth(0).selectOption(source.id)
  await endpoints.nth(1).selectOption(target.id)
  await expect(relationshipDialog.locator('#rel-type option')).toHaveCount(1)
  await expect(relationshipDialog.locator('#rel-type')).toHaveValue('Flow')
  await relationshipDialog.getByRole('button', { name: 'Abbrechen' }).click()

  await definition.getByRole('button', { name: 'Löschen …', exact: true }).click()
  await expect(settings.getByRole('alert')).toContainText('2 Views in 2 Workspaces')
  await settings.getByRole('button', { name: 'Viewpoint löschen', exact: true }).click()
  await expect(definition).toHaveCount(0)
  for (const page of [alicePage, erpPage]) {
    await expect(page.locator('#insp-viewpoint')).toHaveValue('')
    await expect(page.getByRole('checkbox', { name: /Abweichungen hervorheben/ })).toHaveCount(0)
  }
})
