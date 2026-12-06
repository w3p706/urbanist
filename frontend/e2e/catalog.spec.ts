import {
  createIsolatedWorkspace,
  createProvisionedTeamAndUsers,
  expect,
  openCanvasInsertMenu,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test('a department publishes a service and another department receives the approved update', async ({
  adminApi,
  openSessionPage,
  request,
}) => {
  test.setTimeout(60_000)

  const productionTeam = await createProvisionedTeamAndUsers(adminApi, {
    teamName: uniqueName('Produktion'),
    users: [{ displayName: 'Produktion Editor', role: 'Editor' }],
  })
  const salesTeam = await createProvisionedTeamAndUsers(adminApi, {
    teamName: uniqueName('Vertrieb'),
    users: [{ displayName: 'Vertrieb Editor', role: 'Editor' }],
  })

  const prodUser = productionTeam.users[0]
  const salesUser = salesTeam.users[0]

  const productionWs = await createIsolatedWorkspace(prodUser.api, {
    name: productionTeam.teamName,
    teamId: productionTeam.teamId,
    modelName: productionTeam.teamName,
    packageName: productionTeam.teamName,
    viewName: productionTeam.teamName,
  })
  const targetWs = await createIsolatedWorkspace(salesUser.api, {
    name: salesTeam.teamName,
    teamId: salesTeam.teamId,
    modelName: salesTeam.teamName,
    packageName: salesTeam.teamName,
    viewName: salesTeam.teamName,
  })

  const internalServiceTitle = uniqueName('Interner Dienst')
  const publishedV1 = uniqueName('Bestandsauskunft')
  const publishedV2 = `${publishedV1} V2`
  const erpTitle = uniqueName('ERP')

  await prodUser.api.post(`${productionWs.basePath}/views/${productionWs.view!.id}/nodes/create-element`, {
    packageId: productionWs.pkg!.id,
    title: internalServiceTitle,
    elementType: 'ArchiMate_ApplicationService',
  })

  const prodPage = await openSessionPage(prodUser.session)
  const salesPage = await openSessionPage(salesUser.session)

  await Promise.all([prodPage.goto(productionWs.viewUrl!), salesPage.goto(targetWs.viewUrl!)])
  await Promise.all([waitForStudioReady(prodPage), waitForStudioReady(salesPage)])

  await prodPage.locator('.vue-flow__node').getByText(internalServiceTitle, { exact: true }).click()
  await prodPage.getByRole('button', { name: 'Veröffentlichung verwalten' }).click()
  const prodDialog = prodPage.getByRole('dialog')
  await prodDialog.getByLabel('Öffentlicher Name').fill(publishedV1)
  await prodDialog.getByLabel('Öffentliche Beschreibung').fill('Freigegebene Schnittstelle')
  await prodDialog.getByRole('button', { name: 'Im Mandantenkatalog veröffentlichen' }).click()
  await expect(prodDialog.getByRole('status')).toContainText('gespeichert')

  await openCanvasInsertMenu(salesPage, 'Aus Katalog …')
  const salesDialog = salesPage.getByRole('dialog')
  await salesDialog.getByLabel('Suche nach Name oder Alias').fill(publishedV1)
  await salesDialog.getByRole('button', { name: 'Als Referenz verwenden' }).click()

  const salesNode = salesPage.locator('.vue-flow__node')
  await expect(salesNode.getByText(publishedV1, { exact: true })).toBeVisible()

  const privateAccess = await request.get(`${productionWs.basePath}/workspace`, {
    headers: { Authorization: `Bearer ${salesUser.token}` },
  })
  expect(privateAccess.status()).toBe(404)

  await prodDialog.getByLabel('Öffentlicher Name').fill(publishedV2)
  await expect(salesNode.getByText(publishedV1, { exact: true })).toBeVisible()
  await prodDialog.getByRole('button', { name: 'Im Mandantenkatalog veröffentlichen' }).click()
  await expect(salesNode.getByText(publishedV2, { exact: true })).toBeVisible()
  await salesPage.reload()
  await expect(salesNode.getByText(publishedV2, { exact: true })).toBeVisible()

  // PostgreSQL: independent requests for the same first adoption must converge on one local identity.
  const second = await prodUser.api.post<{ id: string }>(`${productionWs.basePath}/elements`, {
    packageId: productionWs.pkg!.id,
    title: erpTitle,
    elementType: 'ArchiMate_ApplicationComponent',
  })
  const published = await prodUser.api.post<{ id: string }>(
    `${productionWs.basePath}/elements/${second.id}/publications`,
    {
      expectedVersion: 0,
      title: erpTitle,
      alias: '',
      description: '',
      category: 'CoreSystem',
    },
  )
  const copies = await Promise.all(
    [1, 2, 3].map(() =>
      salesUser.api.post<{ id: string }>(`${targetWs.basePath}/catalog-references`, {
        entryId: published.id,
        packageId: targetWs.pkg!.id,
      }),
    ),
  )
  expect(new Set(copies.map((c) => c.id)).size).toBe(1)

  const updates = await Promise.all(
    ['Version links', 'Version rechts'].map((description) =>
      request.post(`${productionWs.basePath}/elements/${second.id}/publications`, {
        headers: { Authorization: `Bearer ${prodUser.token}` },
        data: {
          expectedVersion: 1,
          title: erpTitle,
          alias: '',
          description,
          category: 'CoreSystem',
        },
      }),
    ),
  )
  expect(updates.map((r) => r.status()).sort()).toEqual([200, 409])
})
