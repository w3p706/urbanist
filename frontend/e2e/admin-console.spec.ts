import {
  createProvisionedTeamAndUsers,
  expect,
  loginViaApi,
  test,
  uniqueName,
} from './fixtures'

test.describe('Admin console: teams, users, invitations and AI providers (TP-S17)', () => {
  test('SuperAdmin sees all tabs, creates a team and a user, invites by e-mail, revokes and blocks a user', async ({
    request,
    openSessionPage,
  }) => {
    test.setTimeout(90_000)

    const adminSession = await loginViaApi(request, 'admin@example.com', 'Admin1234!')
    const page = await openSessionPage(adminSession)
    await page.goto('/admin')
    await expect(page).toHaveURL(/\/admin\/tenants$/)

    // TP-S17-01: every system section tab for the SuperAdmin
    for (const label of [/Mandanten \(/, /Benutzer \(/, /KI-Anbieter & Modelle/, /MCP-Tokens \(/]) {
      await expect(page.getByRole('link', { name: label })).toBeVisible()
    }
    await expect(page.getByRole('button', { name: 'Mandant anlegen' })).toBeVisible()

    // Open the first tenant in System-Einstellungen drill-down
    await page.getByRole('button', { name: 'Verwalten' }).first().click()
    await expect(page).toHaveURL(/\/admin\/tenants\/[^/]+\/teams$/)
    for (const label of [/Teams & Einladungen/, /Mitglieder & Zugriff/, /Allgemein & Daten/]) {
      await expect(page.getByRole('link', { name: label })).toBeVisible()
    }

    // TP-S17-02: create a team
    const teamName = uniqueName('E2E Admin Team')
    await page.getByRole('button', { name: 'Team anlegen', exact: true }).click()
    await page.getByLabel('Teamname *').fill(teamName)
    await page.locator('.modal-card').getByRole('button', { name: 'Team anlegen', exact: true }).click()
    await expect(page.locator('.team-item', { hasText: teamName })).toBeVisible()
    await page.locator('.team-item', { hasText: teamName }).click()
    await expect(page.getByRole('heading', { name: teamName })).toBeVisible()

    // TP-S17-03: invitation is listed and can be revoked
    const inviteEmail = `e2e-invite-${crypto.randomUUID().slice(0, 8)}@example.org`
    await page.getByPlaceholder('kollege@beispiel.ch').fill(inviteEmail)
    await page.getByRole('button', { name: 'Einladen', exact: true }).click()
    const inviteRow = page.locator('tr', { hasText: inviteEmail })
    await expect(inviteRow).toBeVisible()
    await inviteRow.getByRole('button', { name: 'Widerrufen' }).click()
    await expect(inviteRow.getByRole('button', { name: 'Widerrufen' })).toHaveCount(0)

    // TP-S17-02 / TP-S17-04: create a user directly in the new team via System-Einstellungen -> Benutzer, then block
    const userName = uniqueName('E2E Nutzer')
    const userEmail = `e2e-user-${crypto.randomUUID().slice(0, 8)}@example.org`
    const userPassword = 'E2eTest123!'
    await page.getByRole('link', { name: 'Mandanten', exact: true }).click()
    await page.getByRole('link', { name: /Benutzer \(/ }).click()
    await expect(page).toHaveURL(/\/admin\/users$/)
    await page.getByRole('button', { name: 'Benutzer anlegen', exact: true }).click()
    await page.getByLabel('Anzeigename *').fill(userName)
    await page.getByLabel('E-Mail *').fill(userEmail)
    await page.getByLabel(/Initialpasswort/).fill(userPassword)
    await page.getByLabel('Mandant (optional)').selectOption({ index: 1 })
    await page.getByLabel('Initiales Team (optional)').selectOption({ label: teamName })
    await page.locator('.modal-card').getByRole('button', { name: 'Benutzer anlegen', exact: true }).click()

    const userRow = page.locator('tr', { hasText: userEmail })
    await expect(userRow).toBeVisible()
    await expect(userRow).toContainText(teamName)

    // The new account can sign in ...
    const okLogin = await request.post('/api/auth/login', { data: { email: userEmail, password: userPassword } })
    expect(okLogin.ok()).toBeTruthy()

    // ... and cannot after "Sperren"
    await userRow.getByRole('button', { name: 'Sperren' }).click()
    await expect(userRow).toContainText('Gesperrt')
    const blockedLogin = await request.post('/api/auth/login', { data: { email: userEmail, password: userPassword } })
    expect(blockedLogin.ok()).toBeFalsy()
  })

  test('AI provider tab loads for the SuperAdmin and exposes no secrets in the DOM (TP-S17-05)', async ({
    request,
    openSessionPage,
  }) => {
    const adminSession = await loginViaApi(request, 'admin@example.com', 'Admin1234!')
    const page = await openSessionPage(adminSession)
    await page.goto('/admin/ai')
    await expect(page.getByRole('heading', { name: /KI-Anbieter & freigegebene Modelle/ })).toBeVisible()

    // No plain-text key anywhere: key inputs are password fields and no value looks like an API key
    const exposed = await page.evaluate(() => {
      const inputs = Array.from(document.querySelectorAll('input'))
      const plainKeyInputs = inputs.filter(
        (i) => /key|schlüssel/i.test(`${i.name} ${i.id} ${i.placeholder}`) && i.type !== 'password',
      )
      const keyLike = /(sk-[A-Za-z0-9_-]{16,}|AIza[0-9A-Za-z_-]{20,})/.test(document.body.innerHTML)
      return { plainKeyInputs: plainKeyInputs.length, keyLike }
    })
    expect(exposed.plainKeyInputs).toBe(0)
    expect(exposed.keyLike).toBe(false)
  })

  test('a tenant-level Editor cannot open the admin console (TP-S0-05, TP-S9)', async ({
    adminApi,
    openSessionPage,
  }) => {
    const team = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Admin Guard Team'),
      users: [{ displayName: 'Erika Editor', role: 'Editor' }],
    })
    const page = await openSessionPage(team.users[0].session)
    await page.goto('/admin')
    await expect(page).toHaveURL(/\/projects$/)
  })
})
