import { expect, test, type Page } from '@playwright/test'

test('a consultant can work in two isolated browser tabs', async ({ context, page, request }) => {
  const adminLogin = await request.post('/api/auth/login', { data: { email: 'admin@example.com', password: 'Admin1234!' } })
  await expect(adminLogin).toBeOK()
  const headers = { Authorization: `Bearer ${(await adminLogin.json()).token}` }
  const email = `consultant-${crypto.randomUUID()}@example.org`
  const password = 'TenantTest123!'
  const account = await request.post('/api/admin/users', { headers, data: { email, displayName: 'Consultant', password, isSuperAdmin: false } })
  await expect(account).toBeOK()
  const userId = (await account.json()).id
  const login = await request.post('/api/auth/login', { data: { email, password } })
  const token = (await login.json()).token
  const createWorkspace = async (name: string) => {
    const tenant = await request.post('/api/tenants', { headers, data: { name, administratorUserId: userId } })
    await expect(tenant).toBeOK()
    const id = (await tenant.json()).id
    const team = await request.post(`/api/tenants/${id}/teams`, { headers, data: { name: 'Architektur' } })
    await expect(team).toBeOK()
    const teamId = (await team.json()).id
    await expect(await request.put(`/api/tenants/${id}/teams/${teamId}/members/${userId}`, { headers, data: { role: 'Editor' } })).toBeOK()
    await expect(await request.post('/api/projects', { headers: { Authorization: `Bearer ${token}`, 'X-Tenant-Id': id }, data: { name, teamId } })).toBeOK()
    return id
  }
  const a = await createWorkspace('Firma Nord')
  const b = await createWorkspace('Firma Süd')
  const openTab = async (tab: Page, id: string) => {
    await tab.goto('/login')
    await tab.getByLabel('E-Mail-Adresse').fill(email)
    await tab.getByLabel('Passwort', { exact: true }).fill(password)
    await tab.getByRole('button', { name: 'Anmelden', exact: true }).click()
    await tab.getByLabel('Mandant', { exact: true }).selectOption(id)
  }
  const second = await context.newPage()
  await openTab(page, a)
  await openTab(second, b)
  await expect(page.locator('.project-card').filter({ hasText: 'Firma Nord' })).toBeVisible()
  await expect(page.locator('.project-card').filter({ hasText: 'Firma Süd' })).toHaveCount(0)
  await expect(second.locator('.project-card').filter({ hasText: 'Firma Süd' })).toBeVisible()
  await second.getByLabel('Mandant', { exact: true }).selectOption(a)
  await expect(second.locator('.project-card').filter({ hasText: 'Firma Nord' })).toBeVisible()
  await expect(second.locator('.project-card').filter({ hasText: 'Firma Süd' })).toHaveCount(0)
})
