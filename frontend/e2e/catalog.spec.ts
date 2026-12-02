import { expect, test, type APIRequestContext, type Page } from '@playwright/test'

async function post(client: APIRequestContext, token: string, path: string, data: object) {
  const response = await client.post(path, { headers: { Authorization: `Bearer ${token}` }, data })
  expect(response.ok(), await response.text()).toBeTruthy()
  return response.json()
}

async function setupWorkspace(page: Page, admin: string, name: string) {
  const { id: teamId } = await post(page.request, admin, '/api/admin/teams', { name })
  const email = `catalog-${crypto.randomUUID()}@example.org`
  const password = 'Test1234!'
  await post(page.request, admin, '/api/admin/users', { email, displayName: name, password,
    isSuperAdmin: false, initialTeamId: teamId, initialTeamRole: 'Editor' })
  await page.goto('/login')
  await page.getByLabel('E-Mail-Adresse').fill(email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
  await expect(page).toHaveURL(/\/projects$/)
  const token = (await page.evaluate(() => sessionStorage.getItem('ea_auth_token')))!
  const { id } = await post(page.request, token, '/api/projects', { name, teamId })
  const path = `/api/projects/${id}`
  const root = await post(page.request, token, path + '/model-roots', { name, notation: 'ArchiMate' })
  const pkg = await post(page.request, token, path + '/packages', { name, modelRootId: root.id })
  const view = await post(page.request, token, path + '/views', { name, packageId: pkg.id, viewType: 'ArchiMateLayered' })
  return { path, token, view, packageId: pkg.id }
}

test('a department publishes a service and another department receives the approved update', async ({ page, browser, request }) => {
  test.setTimeout(60000)
  const login = await request.post('/api/auth/login', { data: { email: 'admin@example.com', password: 'Admin1234!' } })
  const admin = (await login.json()).token
  const sales = await browser.newPage()
  try {
    const production = await setupWorkspace(page, admin, 'Produktion')
    const target = await setupWorkspace(sales, admin, 'Vertrieb')
    await post(request, production.token, `${production.path}/views/${production.view.id}/nodes/create-element`,
      { packageId: production.packageId, title: 'Interner Dienst', elementType: 'ArchiMate_ApplicationService' })
    await page.goto(`/v/${production.view.shortCode}`)
    await sales.goto(`/v/${target.view.shortCode}`)
    await page.locator('.vue-flow__node').getByText('Interner Dienst', { exact: true }).click()
    await page.getByRole('button', { name: 'Veröffentlichung verwalten' }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Öffentlicher Name').fill('Bestandsauskunft')
    await dialog.getByLabel('Öffentliche Beschreibung').fill('Freigegebene Schnittstelle')
    await dialog.getByRole('button', { name: 'Im Mandantenkatalog veröffentlichen' }).click()
    await expect(dialog.getByRole('status')).toContainText('gespeichert')
    await sales.getByRole('button', { name: 'Aus Katalog platzieren' }).click()
    await sales.getByRole('button', { name: 'Als Referenz verwenden' }).click()
    const node = sales.locator('.vue-flow__node')
    await expect(node.getByText('Bestandsauskunft', { exact: true })).toBeVisible()
    const privateAccess = await request.get(production.path + '/workspace', { headers: { Authorization: `Bearer ${target.token}` } })
    expect(privateAccess.status()).toBe(404)
    await dialog.getByLabel('Öffentlicher Name').fill('Bestandsauskunft V2')
    await expect(node.getByText('Bestandsauskunft', { exact: true })).toBeVisible()
    await dialog.getByRole('button', { name: 'Im Mandantenkatalog veröffentlichen' }).click()
    await expect(node.getByText('Bestandsauskunft V2', { exact: true })).toBeVisible()
    await sales.reload()
    await expect(node.getByText('Bestandsauskunft V2', { exact: true })).toBeVisible()

    // PostgreSQL: independent requests for the same first adoption must converge on one local identity.
    const second = await post(request, production.token, production.path + '/elements',
      { packageId: production.packageId, title: 'ERP', elementType: 'ArchiMate_ApplicationComponent' })
    const published = await post(request, production.token, `${production.path}/elements/${second.id}/publications`,
      { expectedVersion: 0, title: 'ERP', alias: '', description: '', category: 'CoreSystem' })
    const copies = await Promise.all([1, 2, 3].map(() => post(request, target.token, target.path + '/catalog-references',
      { entryId: published.id, packageId: target.packageId })))
    expect(new Set(copies.map(c => c.id)).size).toBe(1)
    const updates = await Promise.all(['Version links', 'Version rechts'].map(description =>
      request.post(`${production.path}/elements/${second.id}/publications`, {
        headers: { Authorization: `Bearer ${production.token}` },
        data: { expectedVersion: 1, title: 'ERP', alias: '', description, category: 'CoreSystem' },
      })))
    expect(updates.map(r => r.status()).sort()).toEqual([200, 409])
  } finally {
    await sales.close()
  }
})
