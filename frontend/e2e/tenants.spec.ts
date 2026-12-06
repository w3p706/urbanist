import {
  E2eApiClient,
  expect,
  loginViaApi,
  seedTabSession,
  test,
  uniqueName,
} from './fixtures'

test('a consultant can work in two isolated browser tabs', async ({ context, adminApi, request }) => {
  const email = `consultant-${crypto.randomUUID()}@example.org`
  const password = 'TenantTest123!'
  const account = await adminApi.post<{ id: string }>('/api/admin/users', {
    email,
    displayName: 'Consultant',
    password,
    isSuperAdmin: false,
  })
  const userId = account.id
  const session = await loginViaApi(request, email, password, { bypassCache: true })
  const consultantApi = new E2eApiClient(request, { token: session.token })

  const companyNorth = uniqueName('Firma Nord')
  const companySouth = uniqueName('Firma Süd')

  const createTenantWithWorkspace = async (name: string) => {
    const tenant = await adminApi.post<{ id: string }>('/api/tenants', {
      name,
      administratorUserId: userId,
    })
    const team = await adminApi.post<{ id: string }>(`/api/tenants/${tenant.id}/teams`, {
      name: 'Architektur',
    })
    await adminApi.put(`/api/tenants/${tenant.id}/teams/${team.id}/members/${userId}`, {
      role: 'Editor',
    })
    await consultantApi.post(
      '/api/projects',
      { name, teamId: team.id },
      { 'X-Tenant-Id': tenant.id },
    )
    return tenant.id
  }

  await createTenantWithWorkspace(companyNorth)
  await createTenantWithWorkspace(companySouth)

  // Both tabs belong to the same BrowserContext (same Playwright process), yet sessionStorage stays strictly per-tab.
  const tabA = await context.newPage()
  const tabB = await context.newPage()
  await Promise.all([seedTabSession(tabA, session), seedTabSession(tabB, session)])

  await Promise.all([tabA.goto('/projects'), tabB.goto('/projects')])

  await tabA.getByRole('button', { name: `Mandant „${companyNorth}“ öffnen` }).click()
  await tabB.getByRole('button', { name: `Mandant „${companySouth}“ öffnen` }).click()

  await Promise.all([
    tabA.getByRole('tab', { name: 'Workspaces', exact: true }).click(),
    tabB.getByRole('tab', { name: 'Workspaces', exact: true }).click(),
  ])

  await expect(tabA.locator('.project-card').filter({ hasText: companyNorth })).toBeVisible()
  await expect(tabA.locator('.project-card').filter({ hasText: companySouth })).toHaveCount(0)

  await expect(tabB.locator('.project-card').filter({ hasText: companySouth })).toBeVisible()
  await expect(tabB.locator('.project-card').filter({ hasText: companyNorth })).toHaveCount(0)

  // Switch Tab B to Firma Nord via GlobalBar tenant switcher; Tab A remains isolated on Firma Nord.
  await tabB.getByRole('button', { name: 'Mandant wechseln' }).click()
  await tabB.getByRole('menuitem', { name: companyNorth }).click()
  await tabB.getByRole('tab', { name: 'Workspaces', exact: true }).click()

  await expect(tabB.locator('.project-card').filter({ hasText: companyNorth })).toBeVisible()
  await expect(tabB.locator('.project-card').filter({ hasText: companySouth })).toHaveCount(0)
  await expect(tabA.locator('.project-card').filter({ hasText: companyNorth })).toBeVisible()
})
