import { expect, test, type Page } from '@playwright/test'

async function login(page: Page, email: string) {
  await page.goto('/login')
  await page.getByLabel('E-Mail-Adresse').fill(email)
  await page.getByLabel('Passwort', { exact: true }).fill('Demo1234!')
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
  await expect(page).toHaveURL(/\/projects$/)
}

async function createDiagram(page: Page, title: string) {
  const token = await page.evaluate(() => sessionStorage.getItem('ea_auth_token'))
  const post = async (path: string, data: Record<string, unknown>) => {
    const response = await page.request.post(path, {
      headers: { Authorization: `Bearer ${token}` },
      data,
    })
    await expect(response).toBeOK()
    return response.json()
  }

  const project = await post('/api/projects', { name: 'Playwright collaboration' })
  const path = `/api/projects/${project.id}`
  const model = await post(`${path}/model-roots`, { name: 'Architecture', notation: 'ArchiMate' })
  const pkg = await post(`${path}/packages`, { name: 'Applications', modelRootId: model.id })
  const view = await post(`${path}/views`, {
    name: 'Application landscape', packageId: pkg.id, viewType: 'ArchiMateApplication',
  })
  await post(`${path}/views/${view.id}/nodes/create-element`, {
    packageId: pkg.id, elementType: 'ArchiMate_ApplicationComponent', title, x: 100, y: 100,
  })
  return `/v/${view.shortCode}`
}

test('Bob sees Alice rename a diagram element live and after reload', async ({ page: alice, browser }) => {
  const originalTitle = 'Billing'
  const updatedTitle = 'Billing Service'
  const bobContext = await browser.newContext()
  try {
    const bob = await bobContext.newPage()
    await Promise.all([login(alice, 'alice@example.com'), login(bob, 'bob@example.com')])
    const diagram = await createDiagram(alice, originalTitle)
    await Promise.all([alice.goto(diagram), bob.goto(diagram)])

    const aliceNode = alice.locator('.vue-flow__node')
    const bobNode = bob.locator('.vue-flow__node')
    await expect(bobNode.getByText(originalTitle, { exact: true })).toBeVisible()
    await expect(alice.getByRole('banner').getByText('Bob Klein', { exact: true })).toBeVisible()
    await aliceNode.getByText(originalTitle, { exact: true }).click()
    await alice.getByLabel('Titel *', { exact: true }).fill(updatedTitle)
    await alice.getByRole('button', { name: 'Speichern', exact: true }).click()

    await expect(bobNode.getByText(updatedTitle, { exact: true })).toBeVisible()
    await bob.reload()
    await expect(bobNode.getByText(updatedTitle, { exact: true })).toBeVisible()
  } finally {
    await bobContext.close()
  }
})
