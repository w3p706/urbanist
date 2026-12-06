import {
  createIsolatedWorkspace,
  createModelElement,
  createNodeWithElement,
  createRelationship,
  expect,
  openWorkspaceArea,
  test,
  uniqueName,
  waitForStudioReady,
  type E2eApiClient,
} from './fixtures'

async function createImpactScenario(api: E2eApiClient) {
  const ws = await createIsolatedWorkspace(api, {
    name: uniqueName('Playwright Impact Analysis'),
    modelName: 'Architektur',
    notation: 'ArchiMate',
    packageName: 'Landschaft',
    viewName: 'Systemlandschaft',
    viewType: 'ArchiMateLayered',
  })
  const projectId = ws.project.id
  const pkgId = ws.pkg!.id
  const viewId = ws.view!.id

  // Chain: T-01 -> T-03 -> T-05 -> A-01 -> B-04 -> M-09
  const t01 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_Node',
    title: 'RZ Primary Cluster',
    alias: 'T-01',
    description: 'Beschreibung für RZ Primary Cluster',
    x: 60,
    y: 60,
  })
  const t03 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_SystemSoftware',
    title: 'PostgreSQL HA',
    alias: 'T-03',
    description: 'Beschreibung für PostgreSQL HA',
    x: 300,
    y: 60,
  })
  const t05 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_TechnologyService',
    title: 'DB Hosting',
    alias: 'T-05',
    description: 'Beschreibung für DB Hosting',
    x: 540,
    y: 60,
  })
  const a01 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'Core Banking',
    alias: 'A-01',
    description: 'Beschreibung für Core Banking',
    x: 780,
    y: 60,
  })
  const b04 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_BusinessProcess',
    title: 'Zahlungsverkehr',
    alias: 'B-04',
    description: 'Beschreibung für Zahlungsverkehr',
    x: 780,
    y: 240,
  })
  const m09 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_Requirement',
    title: 'Verfügbarkeit 99.95%',
    alias: 'M-09',
    description: 'Beschreibung für Verfügbarkeit 99.95%',
    x: 540,
    y: 240,
    tags: [{ key: 'slaPercent', value: '99.95' }],
  })
  // Association branch (excluded by default) + isolated application (dimmed during impact overlay)
  const t04 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_SystemSoftware',
    title: 'Monitoring Agent',
    alias: 'T-04',
    description: 'Beschreibung für Monitoring Agent',
    x: 300,
    y: 240,
  })
  await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'Unverbundene App',
    alias: 'A-99',
    description: 'Beschreibung für Unverbundene App',
    x: 60,
    y: 240,
  })

  // Initialize portfolio defaults and annotate A-01 with operating cost & criticality
  await api.get(`${ws.basePath}/portfolio`)
  await api.patch(`${ws.basePath}/portfolio/elements/${a01.element.id}/metadata`, {
    annualOperatingCost: 480000,
    businessCriticality: 'VeryHigh',
    lifecycleStatus: 'Active',
    owner: 'Core IT',
    justification: 'E2E Testdaten',
  })

  const link = (
    relationshipType: string,
    src: typeof t01,
    tgt: typeof t01,
  ) =>
    createRelationship(api, projectId, {
      sourceElementId: src.element.id,
      targetElementId: tgt.element.id,
      relationshipType,
      viewId,
      sourceNodeId: src.node.id,
      targetNodeId: tgt.node.id,
    })

  await link('Composition', t01, t03)
  await link('Realization', t03, t05)
  await link('Serving', t05, a01)
  await link('Serving', a01, b04)
  await link('Realization', b04, m09)
  await link('Association', t03, t04)

  return {
    viewUrl: ws.viewUrl!,
    b04Id: b04.element.id,
  }
}

async function createConsistencyScenario(api: E2eApiClient) {
  const ws = await createIsolatedWorkspace(api, {
    name: uniqueName('Playwright Consistency Audit'),
    modelName: 'Architektur',
    notation: 'ArchiMate',
    packageName: 'Audit-Paket',
    viewName: 'Kernansicht',
    viewType: 'ArchiMateLayered',
  })
  const projectId = ws.project.id
  const pkgId = ws.pkg!.id
  const viewId = ws.view!.id

  const spofDb = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_SystemSoftware',
    title: 'Legacy Oracle 11g',
    alias: 'T-01',
    description: 'Beschreibung für Legacy Oracle 11g',
    x: 100,
    y: 100,
  })
  const app1 = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'App Alpha',
    alias: 'A-01',
    description: 'Beschreibung für App Alpha',
    x: 360,
    y: 60,
  })
  const bizProc = await createNodeWithElement(api, projectId, viewId, {
    packageId: pkgId,
    elementType: 'ArchiMate_BusinessProcess',
    title: 'Abrechnung',
    alias: 'B-01',
    description: 'Beschreibung für Abrechnung',
    x: 360,
    y: 220,
  })

  // Two additional served apps + one semantic orphan outside the active view
  const app2 = await createModelElement(api, projectId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'App Beta',
    alias: 'A-02',
    description: 'Beschreibung für App Beta',
  })
  const app3 = await createModelElement(api, projectId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'App Gamma',
    alias: 'A-03',
    description: 'Beschreibung für App Gamma',
  })
  await createModelElement(api, projectId, {
    packageId: pkgId,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'Verwaiste App',
    alias: 'A-99',
    description: '',
  })

  // SPoF (>= 3 apps) + direct Tech->Business layer bypass
  await createRelationship(api, projectId, {
    sourceElementId: spofDb.element.id,
    targetElementId: app1.element.id,
    relationshipType: 'Serving',
    viewId,
    sourceNodeId: spofDb.node.id,
    targetNodeId: app1.node.id,
  })
  await createRelationship(api, projectId, {
    sourceElementId: spofDb.element.id,
    targetElementId: app2.id,
    relationshipType: 'Serving',
  })
  await createRelationship(api, projectId, {
    sourceElementId: spofDb.element.id,
    targetElementId: app3.id,
    relationshipType: 'Serving',
  })
  await createRelationship(api, projectId, {
    sourceElementId: spofDb.element.id,
    targetElementId: bizProc.element.id,
    relationshipType: 'Serving',
    viewId,
    sourceNodeId: spofDb.node.id,
    targetNodeId: bizProc.node.id,
  })

  // Mark database as Retired with expired vendor support
  await api.patch(`${ws.basePath}/portfolio/technologies/${spofDb.element.id}`, {
    vendorSupportEndDate: '2023-12-31',
    technologyStandardStatus: 'Retired',
  })

  return { viewUrl: ws.viewUrl! }
}

test('Live Impact Analysis overlays blast radius, toggles options, focuses path, and switches upstream', async ({
  aliceApi,
  alicePage: page,
}) => {
  const { viewUrl, b04Id } = await createImpactScenario(aliceApi)
  await page.goto(viewUrl)
  await waitForStudioReady(page)

  const nodeWrap = (title: string) =>
    page.locator('.vue-flow__node', { hasText: title }).locator('.ea-node-wrap')

  await expect(nodeWrap('RZ Primary Cluster')).toBeVisible()

  // Start Impact Analysis from the ElementInspector for T-01
  await nodeWrap('RZ Primary Cluster').click()
  await page.getByRole('button', { name: 'Auswirkung', exact: true }).click()

  const drawer = page.locator('.analysis-embedded')
  await expect(drawer).toBeVisible()

  // Live canvas banner & default downstream blast radius (5 impacted; Association & isolated app excluded)
  const banner = page.locator('.impact-canvas-banner')
  await expect(banner).toBeVisible()
  await expect(banner).toContainText('[T-01] RZ Primary Cluster')
  await expect(banner).toContainText('Wirkungsbereich')
  await expect(banner).toContainText('5 betroffen')

  // Visual node & edge highlighting on canvas
  await expect(nodeWrap('RZ Primary Cluster')).toHaveClass(/is-impact-root/)
  await expect(nodeWrap('Core Banking')).toHaveClass(/is-impact-hit/)
  await expect(nodeWrap('Monitoring Agent')).toHaveClass(/is-impact-dimmed/)
  await expect(nodeWrap('Unverbundene App')).toHaveClass(/is-impact-dimmed/)
  await expect(page.locator('.ea-edge-group.is-impact-edge')).toHaveCount(5)

  // KPI scorecards & SLA budget calculation (99.95% -> 4.38 h/year)
  await expect(drawer.locator('.kpi-grid')).toContainText('1 / 2')
  await expect(drawer.locator('.kpi-grid')).toContainText('50 %')
  await expect(drawer.locator('.kpi-grid')).toContainText('Betriebskosten im Wirkungsbereich')
  await expect(drawer.locator('.sla-box')).toContainText('99.95 %')
  await expect(drawer.locator('.sla-box')).toContainText('4.38 Std./Jahr')

  // Enabling Association includes Monitoring Agent in blast radius and highlights it on canvas
  await drawer.getByLabel('Association').check()
  await expect(banner).toContainText('6 betroffen')
  await expect(nodeWrap('Monitoring Agent')).toHaveClass(/is-impact-hit/)
  await expect(nodeWrap('Monitoring Agent')).not.toHaveClass(/is-impact-dimmed/)
  await expect(page.locator('.ea-edge-group.is-impact-edge')).toHaveCount(6)

  // Path Focus on Core Banking narrows the overlay to T-01 -> T-03 -> T-05 -> A-01
  await drawer
    .locator('.impact-row', { hasText: 'Core Banking' })
    .getByRole('button', { name: /Kette/ })
    .click()
  await expect(banner).toContainText('Pfad-Fokus (Kette)')
  await expect(drawer).toContainText('Fokussierte Wirkungskette → A-01 Core Banking')
  await expect(nodeWrap('Core Banking')).toHaveClass(/is-impact-hit/)
  await expect(nodeWrap('Zahlungsverkehr')).toHaveClass(/is-impact-dimmed/)
  await expect(page.locator('.ea-edge-group.is-impact-edge')).toHaveCount(3)

  // Uncheck Association and switch to Upstream dependencies starting from B-04 (Zahlungsverkehr)
  await drawer.getByLabel('Association').uncheck()
  await drawer.getByLabel('Start-Element (System, DB, Prozess, Ziel)').selectOption(b04Id)
  await drawer.getByRole('button', { name: 'Abhängigkeiten', exact: true }).click()
  await expect(banner).toContainText('[B-04] Zahlungsverkehr')
  await expect(banner).toContainText('Abhängigkeiten')
  await expect(banner).toContainText('4 betroffen')
  await expect(nodeWrap('Zahlungsverkehr')).toHaveClass(/is-impact-root/)
  await expect(nodeWrap('RZ Primary Cluster')).toHaveClass(/is-impact-hit/)
  await expect(nodeWrap('Monitoring Agent')).toHaveClass(/is-impact-dimmed/)

  // Clear overlay removes banner and restores normal node styling
  await drawer.getByRole('button', { name: 'Hervorhebung beenden', exact: true }).click()
  await expect(banner).toBeHidden()
  await expect(nodeWrap('Unverbundene App')).not.toHaveClass(/is-impact-dimmed/)
  await expect(nodeWrap('Zahlungsverkehr')).not.toHaveClass(/is-impact-root/)
})

test('Consistency Check detects project issues, filters by active view, and launches impact analysis from a finding', async ({
  aliceApi,
  alicePage: page,
}) => {
  const { viewUrl } = await createConsistencyScenario(aliceApi)
  await page.goto(viewUrl)
  await waitForStudioReady(page)

  await expect(page.locator('.vue-flow__node', { hasText: 'Legacy Oracle 11g' })).toBeVisible()

  // Navigate to the "Qualität" area -> "Konsistenz-Check" tab
  await openWorkspaceArea(page, 'Qualität')
  await page.getByRole('link', { name: 'Konsistenz-Check', exact: true }).click()

  const panel = page.getByRole('region', { name: 'Konsistenz-Check' })
  await expect(panel).toBeVisible()

  // Project-wide scope shows all 6 elements including the semantic orphan and SPoF / EoL findings
  const elementsMetric = panel.locator('.metric-tile', { hasText: 'Elemente' })
  await expect(elementsMetric).toContainText('6')
  await expect(panel.locator('.metric-tile', { hasText: 'Waisen (0 Rel.)' })).toContainText('1')
  const rulesList = panel.locator('.rules-list')
  await expect(rulesList).toContainText('Verwaiste App')
  await expect(rulesList).toContainText('Legacy Oracle 11g')

  // Switching scope to Active View restricts checks to the 3 elements placed on Kernansicht
  await panel.getByRole('button', { name: 'Aktive View', exact: true }).click()
  await expect(elementsMetric).toContainText('3')
  await expect(rulesList).not.toContainText('Verwaiste App')

  // Switch back to full workspace and launch Impact Analysis directly from a Legacy Oracle 11g finding
  await panel.getByRole('button', { name: 'Gesamter Workspace', exact: true }).click()
  await expect(elementsMetric).toContainText('6')

  const oracleImpactFinding = panel
    .locator('.finding-item', { hasText: 'Legacy Oracle 11g' })
    .filter({ has: page.getByRole('button', { name: 'Auswirkung', exact: true }) })
    .first()
  await expect(oracleImpactFinding).toBeVisible()
  await oracleImpactFinding.getByRole('button', { name: 'Auswirkung', exact: true }).click()

  // Switches back to Modell area, opens Auswirkung tab, and activates Live Impact Overlay
  const drawer = page.locator('.analysis-embedded')
  await expect(drawer).toBeVisible()
  await expect(page.getByRole('tab', { name: /Auswirkung/ })).toHaveAttribute('aria-selected', 'true')

  const banner = page.locator('.impact-canvas-banner')
  await expect(banner).toBeVisible()
  await expect(banner).toContainText('[T-01] Legacy Oracle 11g')
  await expect(banner).toContainText('4 betroffen')
  await expect(
    page.locator('.vue-flow__node', { hasText: 'Legacy Oracle 11g' }).locator('.ea-node-wrap'),
  ).toHaveClass(/is-impact-root/)
  await expect(
    page.locator('.vue-flow__node', { hasText: 'App Alpha' }).locator('.ea-node-wrap'),
  ).toHaveClass(/is-impact-hit/)
})
