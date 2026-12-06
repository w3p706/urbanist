import {
  createIsolatedWorkspace,
  createProvisionedTeamAndUsers,
  expect,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('MCP token dialog and AI chat UI without a provider (TP-S15, TP-S16)', () => {
  test('creates a personal access token, shows it once and only masked afterwards (TP-S16-01)', async ({
    alicePage: page,
  }) => {
    test.setTimeout(60_000)

    await page.goto('/projects')
    await page.getByRole('button', { name: 'Benutzermenü' }).click()
    await page.getByRole('menuitem', { name: /Zugänge für KI-Clients \(MCP\)/ }).click()

    const dialog = page.locator('.modal-card', { hasText: 'Persönliche Zugriffstoken (PAT)' })
    await expect(dialog).toBeVisible()

    const tokenName = uniqueName('E2E Token')
    await dialog.getByLabel('Bezeichnung *').fill(tokenName)
    await dialog.getByRole('button', { name: 'Token generieren' }).click()

    // Plain text token is announced once, with the one-time warning and ready-made snippets
    const banner = dialog.locator('.created-token-banner')
    await expect(banner).toContainText(`Neues Token „${tokenName}“ erstellt`)
    await expect(banner).toContainText('Wird nur einmalig angezeigt')
    await expect(banner.getByRole('button', { name: /Token kopieren/ })).toBeVisible()
    const rawToken = (await banner.locator('code').first().textContent())?.trim() ?? ''
    expect(rawToken.length).toBeGreaterThan(16)

    // After reopening the dialog the token is listed by name and hint only
    await page.keyboard.press('Escape')
    await page.reload()
    await page.getByRole('button', { name: 'Benutzermenü' }).click()
    await page.getByRole('menuitem', { name: /Zugänge für KI-Clients \(MCP\)/ }).click()
    const reopened = page.locator('.modal-card', { hasText: 'Persönliche Zugriffstoken (PAT)' })
    await expect(reopened).toContainText(tokenName)
    await expect(reopened).not.toContainText(rawToken)

    // Clean up: revoke the token again
    page.once('dialog', (d) => void d.accept())
    await reopened.locator('tr', { hasText: tokenName }).getByRole('button', { name: /Widerrufen/ }).click()
    await expect(reopened.locator('tr', { hasText: tokenName }).getByRole('button', { name: /Widerrufen/ })).toHaveCount(0)
  })

  test('AI chat tab explains the missing provider and the start page offers a chat tab (TP-S15-01, TP-S15-05)', async ({
    aliceApi,
    alicePage: page,
  }) => {
    const ws = await createIsolatedWorkspace(aliceApi, { name: uniqueName('E2E KI-Chat') })
    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)

    await page.getByRole('tab', { name: 'KI-Chat' }).click()
    await expect(page.getByLabel('KI-Assistent – Modell-Chat & Views')).toBeVisible()
    await expect(page.getByText('KI-Assistent für dein Modell')).toBeVisible()
    await expect(page.getByText(/Kein KI-Modell aktiviert/)).toBeVisible()
    await expect(page.getByTitle(/MCP-Server & Persönliche Zugriffstoken/)).toBeVisible()

    // Start page: tenant-wide chat tab
    await page.goto('/projects')
    await page.getByRole('tab', { name: 'KI-Chat' }).click()
    await expect(page.getByRole('heading', { name: 'KI-Chat', exact: true })).toBeVisible()
    await expect(page.getByText(/Frage über alle Workspaces/)).toBeVisible()
  })

  test('a Viewer only gets read-only AI tools (TP-S15-02)', async ({
    adminApi,
    openSessionPage,
  }) => {
    const team = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('KI Viewer Team'),
      users: [
        { displayName: 'Edna Editor', role: 'Editor' },
        { displayName: 'Viktor Viewer', role: 'Viewer' },
      ],
    })
    const [editor, viewer] = team.users
    const ws = await createIsolatedWorkspace(editor.api, {
      name: uniqueName('E2E KI Viewer'),
      teamId: team.teamId,
    })

    const page = await openSessionPage(viewer.session)
    await page.goto(ws.viewUrl!)
    await waitForStudioReady(page)
    await page.getByRole('tab', { name: 'KI-Chat' }).click()
    await expect(page.getByLabel('KI-Assistent – Modell-Chat & Views')).toBeVisible()

    // Either the explicit read-only hint or the "Nur Lesen" mode is shown; never a switch to enable writes
    await expect(
      page.getByTitle('Mit der Rolle Lesen stehen ausschliesslich Lese-Tools zur Verfügung').or(
        page.getByText('Nur Lesen', { exact: true }),
      ).first(),
    ).toBeVisible()
  })
})
