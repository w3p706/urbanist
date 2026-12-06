import {
  canvasNode,
  createIsolatedWorkspace,
  createNodeWithElement,
  createProvisionedTeamAndUsers,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test.describe('Comments, @Mentions, RBAC & Tenant Isolation', () => {
  test('enforces Editor / Commenter / Viewer / Outsider permissions, @mention filtering, and live AccessRevoked', async ({
    adminApi,
    openSessionPage,
  }) => {
    test.setTimeout(60_000)

    const team = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('RBAC Team'),
      users: [
        { displayName: 'Clara Editor', role: 'Editor' },
        { displayName: 'Ben Commenter', role: 'Commenter' },
        { displayName: 'Vera Viewer', role: 'Viewer' },
      ],
    })
    const outsiderTeam = await createProvisionedTeamAndUsers(adminApi, {
      teamName: uniqueName('Outsider Team'),
      users: [{ displayName: 'Otto Outsider', role: 'Editor' }],
    })

    const [editor, commenter, viewer] = team.users
    const outsider = outsiderTeam.users[0]

    const ws = await createIsolatedWorkspace(editor.api, {
      name: uniqueName('RBAC Workspace'),
      teamId: team.teamId,
      modelName: 'Architektur',
      packageName: 'Applikationen',
      viewName: 'Kern-View',
    })
    await createNodeWithElement(editor.api, ws.project.id, ws.view!.id, {
      packageId: ws.pkg!.id,
      elementType: 'ArchiMate_ApplicationComponent',
      title: 'Kundenportal',
      x: 120,
      y: 120,
    })

    const [editorPage, commenterPage, viewerPage, outsiderPage] = await Promise.all([
      openSessionPage(editor.session),
      openSessionPage(commenter.session),
      openSessionPage(viewer.session),
      openSessionPage(outsider.session),
    ])

    await Promise.all([
      editorPage.goto(ws.viewUrl!),
      commenterPage.goto(ws.viewUrl!),
      viewerPage.goto(ws.viewUrl!),
    ])
    await Promise.all([
      waitForStudioReady(editorPage),
      waitForStudioReady(commenterPage),
      waitForStudioReady(viewerPage),
    ])

    // 1. Commenter: sees Kommentieren badge, cannot model, can @mention Editor (but NEVER Viewer)
    await expect(commenterPage.getByRole('banner').getByText('Kommentieren', { exact: true })).toBeVisible()
    await expect(commenterPage.getByRole('button', { name: 'Neu anlegen', exact: true })).toHaveCount(0)
    await expect(commenterPage.getByRole('button', { name: 'Einfügen', exact: true })).toHaveCount(0)

    await canvasNode(commenterPage, 'Kundenportal').click()
    await commenterPage.getByRole('tab', { name: /Kommentare/ }).click()

    const composer = commenterPage.getByPlaceholder(/Neuen Kommentar schreiben/)
    await composer.fill('Bitte prüfen @')
    const mentionList = commenterPage.locator('.mention-dropdown[role="listbox"]')
    await expect(mentionList).toBeVisible()
    await expect(mentionList).toContainText('Clara Editor')
    await expect(mentionList).not.toContainText('Vera Viewer')

    await mentionList.getByRole('option', { name: /Clara Editor/ }).click()
    await expect(composer).toHaveValue('Bitte prüfen @Clara Editor ')
    await composer.fill('Bitte prüfen @Clara Editor – Schnittstelle klären.')
    await commenterPage.getByRole('button', { name: 'Kommentieren', exact: true }).click()

    await expect(commenterPage.locator('.thread-card').first()).toContainText('Schnittstelle klären.')

    // 2. Editor: sees comment live via SignalR, navigates via Kommentare area, replies, resolves & reopens
    await openWorkspaceArea(editorPage, 'Kommentare')
    await expect(editorPage).toHaveURL(new RegExp(`/projects/${ws.project.id}/comments$`))
    const commentCard = editorPage.getByRole('region', { name: 'Kommentar-Übersicht' })
    await expect(commentCard).toContainText('Schnittstelle klären.')

    // Jump from Kommentare area back to element thread in Modell
    await commentCard.getByText('Schnittstelle klären.').click()
    await expect(editorPage).toHaveURL(new RegExp(`/v/${ws.view!.shortCode}|/projects/${ws.project.id}$`))
    await expect(editorPage.locator('.thread-card').first()).toContainText('Schnittstelle klären.')

    // Reply
    await editorPage.getByRole('button', { name: 'Antworten', exact: true }).click()
    await editorPage.getByPlaceholder(/Antwort schreiben/).fill('Wird im nächsten Sprint angepasst.')
    await editorPage.locator('.reply-composer').getByRole('button', { name: 'Antworten', exact: true }).click()
    await expect(editorPage.locator('.reply-item').first()).toContainText(
      'Wird im nächsten Sprint angepasst.',
    )

    // Resolve and check Erledigt filter, then reopen
    await editorPage.getByRole('button', { name: 'Als erledigt markieren' }).first().click()
    await editorPage.getByRole('button', { name: /Erledigt/ }).click()
    await expect(editorPage.locator('.resolved-banner')).toBeVisible()
    await editorPage.getByRole('button', { name: 'Thread wieder öffnen' }).first().click()
    await editorPage.getByRole('button', { name: /Offen/ }).click()
    await expect(editorPage.locator('.thread-card').first()).toContainText('Schnittstelle klären.')

    // 3. Viewer: sees "Nur lesen", zero comment access in Inspector & rail, export allowed
    await expect(viewerPage.getByRole('banner').getByText('Nur lesen', { exact: true })).toBeVisible()
    await canvasNode(viewerPage, 'Kundenportal').click()
    await expect(viewerPage.getByRole('tab', { name: /Kommentare/ })).toHaveCount(0)
    await expect(
      viewerPage.getByRole('navigation', { name: 'Workspace-Bereiche' }).getByRole('link', {
        name: 'Kommentare',
        exact: true,
      }),
    ).toHaveCount(0)

    // Direct navigation to /comments must redirect Viewer back to Modell without leaking threads
    await viewerPage.goto(`/projects/${ws.project.id}/comments`)
    await expect(viewerPage).toHaveURL(
      new RegExp(`/v/${ws.view!.shortCode}|/projects/${ws.project.id}$`),
    )
    await expect(viewerPage.getByText('Schnittstelle klären.')).toHaveCount(0)

    // Viewer can still export PNG
    await viewerPage.getByRole('button', { name: 'Teilen', exact: true }).click()
    const [viewerPng] = await Promise.all([
      viewerPage.waitForEvent('download'),
      viewerPage.getByRole('menuitem', { name: 'Als PNG exportieren' }).click(),
    ])
    expect(viewerPng.suggestedFilename()).toMatch(/\.png$/i)

    // 4. Cross-tenant / non-member anti-probing (strictly 404, never 403)
    const [wsResp, shortCodeResp] = await Promise.all([
      outsider.api.raw(`/api/projects/${ws.project.id}/workspace`),
      outsider.api.raw(`/api/views/by-code/${ws.view!.shortCode}`),
    ])
    expect(wsResp.status()).toBe(404)
    expect(shortCodeResp.status()).toBe(404)

    await outsiderPage.goto(ws.viewUrl!)
    await expect(outsiderPage.locator('.vue-flow__node')).toHaveCount(0)

    // 5. Live AccessRevoked: removing Commenter from team evicts open studio session
    await adminApi.delete(`/api/admin/teams/${team.teamId}/members/${commenter.id}`)
    await expect(commenterPage).toHaveURL(/\/projects$/, { timeout: 15_000 })
  })
})
