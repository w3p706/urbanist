import {
  createIsolatedWorkspace,
  createProvisionedTeamAndUsers,
  expect,
  loginViaApi,
  loginViaUi,
  openWorkspaceArea,
  seedTabSession,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Authentication, redirects & workspace navigation', () => {
  test('unauthenticated users are redirected to /login and returned to deep links after UI login', async ({
    page,
    aliceApi,
  }) => {
    const ws = await createIsolatedWorkspace(aliceApi, {
      name: uniqueName('Auth Deep Link'),
      viewName: 'Deep Link View',
    })

    // Unauthenticated /projects -> /login?redirect=/projects
    await page.goto('/projects')
    await expect(page).toHaveURL(/\/login\?redirect=(?:%2F|\/)projects/)

    // Unauthenticated /v/:shortCode -> /login?redirect=/v/:shortCode
    await page.goto(ws.viewUrl!)
    await expect(page).toHaveURL(
      new RegExp(`/login\\?redirect=(?:%2F|/)v(?:%2F|/)${ws.view!.shortCode}`),
    )

    // Wrong password stays on /login with visible error
    await page.getByLabel('E-Mail-Adresse').fill('alice@example.com')
    await page.getByLabel('Passwort', { exact: true }).fill('WrongPassword99!')
    await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
    await expect(page.locator('.alert-error')).toBeVisible()
    await expect(page).toHaveURL(/\/login/)

    // Valid login returns directly to the target view
    await page.getByLabel('Passwort', { exact: true }).fill('Demo1234!')
    await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
    await expect(page).toHaveURL(new RegExp(`/v/${ws.view!.shortCode}$`))
    await waitForStudioReady(page)
  })

  test('forgot password flow gives neutral confirmation without leaking user existence', async ({
    page,
  }) => {
    await page.goto('/login')
    await page.getByRole('button', { name: 'Passwort vergessen?' }).click()
    await page.getByLabel('E-Mail-Adresse').fill(`nonexistent-${crypto.randomUUID()}@example.org`)
    await page.getByRole('button', { name: 'Reset-Link anfordern' }).click()
    await expect(page.getByRole('heading', { name: 'Anfrage versendet' })).toBeVisible()
    await expect(page.getByRole('button', { name: 'Zurück zur Anmeldung' })).toBeVisible()
  })

  test('admin route rejects regular editors and loads for SuperAdmin', async ({
    alicePage,
    openSessionPage,
    request,
  }) => {
    await alicePage.goto('/admin')
    await expect(alicePage).toHaveURL(/\/projects$/)

    const adminSession = await loginViaApi(request, 'admin@example.com', 'Admin1234!')
    const adminPage = await openSessionPage(adminSession)
    await adminPage.goto('/admin')
    await expect(adminPage).toHaveURL(/\/admin\/tenants$/)
    await expect(adminPage.getByRole('button', { name: 'Mandant anlegen' })).toBeVisible()
  })

  test('navigates home tabs, all 6 studio areas with view restoration, and logs out cleanly', async ({
    adminApi,
    openSessionPage,
  }) => {
    const team = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Nav Team'),
      users: [{ displayName: 'Nav Editor', role: 'Editor' }],
    })
    const navUser = team.users[0]
    const ws = await createIsolatedWorkspace(navUser.api, {
      name: uniqueName('Studio Navigation'),
      teamId: team.teamId,
      viewName: 'Zielarchitektur',
    })

    const page = await openSessionPage(navUser.session)

    // Ensure at least one workspace exists, then test home tabs
    await page.goto('/projects')
    await expect(page.getByRole('tab', { name: 'Übersicht', exact: true })).toHaveAttribute(
      'aria-selected',
      'true',
    )

    await page.getByRole('tab', { name: 'Workspaces', exact: true }).click()
    await expect(page.locator('.project-card').filter({ hasText: ws.project.name })).toBeVisible()

    await page.getByRole('tab', { name: /Meine Entitäten/ }).click()
    await expect(page.getByRole('region', { name: 'Meine Entitäten' })).toBeVisible()

    await page.getByRole('tab', { name: 'KI-Chat', exact: true }).click()
    await expect(page.getByRole('heading', { name: 'KI-Chat', exact: true })).toBeVisible()

    // Open studio directly via short link and cycle through all 6 areas
    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    await openWorkspaceArea(page, 'Portfolio')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/portfolio/overview`))

    await openWorkspaceArea(page, 'Transformation')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/transformation`))

    await openWorkspaceArea(page, 'Qualität')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/quality`))

    await openWorkspaceArea(page, 'Kommentare')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/comments`))

    await openWorkspaceArea(page, 'Einstellungen')
    await expect(page).toHaveURL(new RegExp(`/projects/${ws.project.id}/settings`))

    // Returning to Modell restores the previously active view (shortCode URL)
    await openWorkspaceArea(page, 'Modell')
    await expect(page).toHaveURL(new RegExp(`/v/${ws.view!.shortCode}$`))
    await expect(page.locator('.canvas-toolbar')).toBeVisible()

    // Logout via Benutzermenü clears sessionStorage and redirects to /login
    await page.getByRole('button', { name: 'Benutzermenü' }).click()
    await page.getByRole('menuitem', { name: 'Abmelden' }).click()
    await expect(page).toHaveURL(/\/login$/)
    const tokenAfterLogout = await page.evaluate(() => sessionStorage.getItem('ea_auth_token'))
    expect(tokenAfterLogout).toBeNull()

    // Re-verify login helper works cleanly as smoke check
    await loginViaUi(page, navUser.email, navUser.password)
  })

  test('seeded tab session survives reload without re-seeding after logout', async ({
    adminApi,
    browser,
  }) => {
    const team = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Reload Guard Team'),
      users: [{ displayName: 'Reload Guard User', role: 'Editor' }],
    })
    const guardUser = team.users[0]

    const ctx = await browser.newContext()
    try {
      const page = await ctx.newPage()
      await seedTabSession(page, guardUser.session)
      await page.goto('/projects')
      await expect(page.getByRole('tab', { name: 'Workspaces', exact: true })).toBeVisible()

      await page.reload()
      await expect(page.getByRole('tab', { name: 'Workspaces', exact: true })).toBeVisible()

      await page.getByRole('button', { name: 'Benutzermenü' }).click()
      await page.getByRole('menuitem', { name: 'Abmelden' }).click()
      await expect(page).toHaveURL(/\/login$/)

      await page.goto('/projects')
      await expect(page).toHaveURL(/\/login\?redirect=(?:%2F|\/)projects/)
    } finally {
      await ctx.close()
    }
  })
})
