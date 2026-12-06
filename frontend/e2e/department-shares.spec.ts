import {
  createIsolatedWorkspace,
  createNodeWithElement,
  createProvisionedTeamAndUsers,
  expect,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Department shares (TP-S20-01)', () => {
  test('an owner shares a workspace with a second team as Commenter and the role is enforced', async ({
    adminApi,
    openSessionPage,
  }) => {
    test.setTimeout(90_000)

    const owners = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Abteilung Eigentümer'),
      users: [{ displayName: 'Olga Owner', role: 'Editor' }],
    })
    const guests = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Abteilung Gast'),
      users: [{ displayName: 'Gregor Gast', role: 'Editor' }],
    })
    const [owner] = owners.users
    const [guest] = guests.users

    const ws = await createIsolatedWorkspace(owner.api, {
      name: uniqueName('E2E Freigabe'),
      teamId: owners.teamId,
      packageName: 'Landschaft',
      viewName: 'Sicht',
      viewType: 'ArchiMateApplication',
    })
    await createNodeWithElement(owner.api, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Gemeinsames System',
      x: 100,
      y: 100,
    })

    // Before sharing the other department must not even learn that the workspace exists (404, never 403)
    const before = await guest.api.raw(`${ws.basePath}/workspace`)
    expect(before.status()).toBe(404)

    // Owner shares the workspace in Einstellungen → Zugriff & Abteilungen
    const ownerPage = await openSessionPage(owner.session)
    await ownerPage.goto(`/projects/${ws.project.id}/settings/access`)
    await expect(ownerPage.getByText('Weitere Abteilung freigeben')).toBeVisible()
    const shareForm = ownerPage.locator('.shares-modal')
    await shareForm.locator('select').filter({ has: ownerPage.locator('option', { hasText: guests.teamName }) })
      .selectOption({ label: guests.teamName })
    await shareForm.locator('select').filter({ has: ownerPage.locator('option[value="Commenter"]') }).last()
      .selectOption('Commenter')
    await shareForm.getByRole('button', { name: 'Freigeben', exact: true }).click()
    // Wait for the persisted share row; the team name alone would already match the <option> in the add form
    await expect(shareForm.locator('.shares-list')).toContainText(guests.teamName)

    // The guest can now read the workspace but only as Commenter
    const after = await guest.api.raw(`${ws.basePath}/workspace`)
    expect(after.status()).toBe(200)

    const guestPage = await openSessionPage(guest.session)
    await guestPage.goto(ws.viewUrl!)
    await waitForStudioReady(guestPage)
    await expect(guestPage.getByText('Gemeinsames System', { exact: true })).toBeVisible()
    await expect(guestPage.getByRole('banner').getByText('Kommentieren', { exact: true })).toBeVisible()
    await expect(guestPage.getByRole('button', { name: 'Einfügen', exact: true })).toHaveCount(0)

    // Modelling is rejected server-side as well: member of a participating team, role too low -> 403
    const write = await guest.api.raw(`${ws.basePath}/views/${ws.view!.id}/nodes/create-element`, {
      method: 'POST',
      data: {
        packageId: ws.pkg!.id,
        elementType: 'ArchiMate_ApplicationComponent',
        title: 'Verbotenes System',
      },
    })
    expect(write.status()).toBe(403)
  })
})
