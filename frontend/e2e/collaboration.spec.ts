import {
  createIsolatedWorkspace,
  createNodeWithElement,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
} from './fixtures'

test('Bob sees Alice rename and move a diagram element live and after reload', async ({
  aliceApi,
  aliceSession,
  bobSession,
  openSessionPage,
}) => {
  const originalTitle = 'Billing'
  const updatedTitle = 'Billing Service'

  const ws = await createIsolatedWorkspace(aliceApi, {
    name: uniqueName('Playwright Collaboration'),
    modelName: 'Architecture',
    notation: 'ArchiMate',
    packageName: 'Applications',
    viewName: 'Application landscape',
    viewType: 'ArchiMateApplication',
  })
  await createNodeWithElement(aliceApi, ws.project.id, ws.view!.id, {
    packageId: ws.pkg!.id,
    elementType: 'ArchiMate_ApplicationComponent',
    title: originalTitle,
    x: 100,
    y: 100,
  })

  const [alice, bob] = await Promise.all([
    openSessionPage(aliceSession),
    openSessionPage(bobSession),
  ])

  await Promise.all([alice.goto(ws.viewUrl!), bob.goto(ws.viewUrl!)])
  await Promise.all([waitForStudioReady(alice), waitForStudioReady(bob)])

  const aliceNode = alice.locator('.vue-flow__node')
  const bobNode = bob.locator('.vue-flow__node')
  await expect(bobNode.getByText(originalTitle, { exact: true })).toBeVisible()
  await expect(alice.getByRole('banner').getByText('Bob Klein', { exact: true })).toBeVisible()

  // Live rename
  await aliceNode.getByText(originalTitle, { exact: true }).click()
  await alice.getByLabel('Titel *', { exact: true }).fill(updatedTitle)
  await alice.getByRole('button', { name: 'Speichern', exact: true }).click()

  await expect(bobNode.getByText(updatedTitle, { exact: true })).toBeVisible()

  // Live move: Alice drags the node on the canvas and Bob sees the updated position live
  const aliceBoxBefore = await aliceNode.first().boundingBox()
  const bobBoxBefore = await bobNode.first().boundingBox()
  expect(aliceBoxBefore).not.toBeNull()
  expect(bobBoxBefore).not.toBeNull()

  const startX = aliceBoxBefore!.x + aliceBoxBefore!.width / 2
  const startY = aliceBoxBefore!.y + aliceBoxBefore!.height / 2
  await alice.mouse.move(startX, startY)
  await alice.mouse.down()
  await alice.mouse.move(startX + 160, startY + 80, { steps: 10 })
  await alice.mouse.up()

  await expect
    .poll(async () => {
      const box = await bobNode.first().boundingBox()
      return box ? Math.round(box.x - bobBoxBefore!.x) : 0
    })
    .toBeGreaterThan(80)

  // Verify persistence after reload
  await bob.reload()
  await waitForStudioReady(bob)
  await expect(bobNode.getByText(updatedTitle, { exact: true })).toBeVisible()

  // Sanity check that area navigation still resolves cleanly for Bob
  await openWorkspaceArea(bob, 'Modell')
  await expect(bobNode.getByText(updatedTitle, { exact: true })).toBeVisible()
})
