import { expect, test, type Page } from '@playwright/test'

async function login(page: Page, email: string) {
  await page.goto('/login')
  await page.getByLabel('E-Mail-Adresse').fill(email)
  await page.getByLabel('Passwort', { exact: true }).fill('Demo1234!')
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
  await expect(page).toHaveURL(/\/projects$/)
}

async function createAuthedApi(page: Page) {
  const token = await page.evaluate(() => sessionStorage.getItem('ea_auth_token'))
  expect(token).toBeTruthy()
  const headers = { Authorization: `Bearer ${token}` }

  return {
    async get<T = Record<string, unknown>>(path: string): Promise<T> {
      const response = await page.request.get(path, { headers })
      await expect(response).toBeOK()
      return response.json() as Promise<T>
    },
    async post<T = Record<string, unknown>>(path: string, data: Record<string, unknown>): Promise<T> {
      const response = await page.request.post(path, { headers, data })
      await expect(response).toBeOK()
      return response.json() as Promise<T>
    },
    async patch<T = Record<string, unknown>>(path: string, data: Record<string, unknown>): Promise<T> {
      const response = await page.request.patch(path, { headers, data })
      await expect(response).toBeOK()
      return response.json() as Promise<T>
    },
  }
}

interface IdDto {
  id: string
}

interface ViewDto extends IdDto {
  shortCode: string
}

interface CreateElementNodeResponse {
  element: IdDto
  node: IdDto
}

async function createImpactScenario(page: Page) {
  const api = await createAuthedApi(page)
  const project = await api.post<IdDto>('/api/projects', { name: 'Playwright Impact Analysis' })
  const base = `/api/projects/${project.id}`
  const model = await api.post<IdDto>(`${base}/model-roots`, {
    name: 'Architektur',
    notation: 'ArchiMate',
  })
  const pkg = await api.post<IdDto>(`${base}/packages`, {
    name: 'Landschaft',
    modelRootId: model.id,
  })
  const view = await api.post<ViewDto>(`${base}/views`, {
    name: 'Systemlandschaft',
    packageId: pkg.id,
    viewType: 'ArchiMateLayered',
  })

  const createNode = async (
    elementType: string,
    title: string,
    alias: string,
    x: number,
    y: number,
    extra: Record<string, unknown> = {},
  ) =>
    api.post<CreateElementNodeResponse>(`${base}/views/${view.id}/nodes/create-element`, {
      packageId: pkg.id,
      elementType,
      title,
      alias,
      description: `Beschreibung für ${title}`,
      x,
      y,
      ...extra,
    })

  // Chain: T-01 -> T-03 -> T-05 -> A-01 -> B-04 -> M-09
  const t01 = await createNode('ArchiMate_Node', 'RZ Primary Cluster', 'T-01', 60, 60)
  const t03 = await createNode('ArchiMate_SystemSoftware', 'PostgreSQL HA', 'T-03', 300, 60)
  const t05 = await createNode('ArchiMate_TechnologyService', 'DB Hosting', 'T-05', 540, 60)
  const a01 = await createNode('ArchiMate_ApplicationComponent', 'Core Banking', 'A-01', 780, 60)
  const b04 = await createNode('ArchiMate_BusinessProcess', 'Zahlungsverkehr', 'B-04', 780, 240)
  const m09 = await createNode('ArchiMate_Requirement', 'Verfügbarkeit 99.95%', 'M-09', 540, 240, {
    tags: [{ key: 'slaPercent', value: '99.95' }],
  })
  // Association branch (excluded by default) + isolated application (dimmed during impact overlay)
  const t04 = await createNode('ArchiMate_SystemSoftware', 'Monitoring Agent', 'T-04', 300, 240)
  const a99 = await createNode('ArchiMate_ApplicationComponent', 'Unverbundene App', 'A-99', 60, 240)

  // Initialize portfolio defaults and annotate A-01 with operating cost & criticality
  await api.get(`${base}/portfolio`)
  await api.patch(`${base}/portfolio/elements/${a01.element.id}/metadata`, {
    annualOperatingCost: 480000,
    businessCriticality: 'VeryHigh',
    lifecycleStatus: 'Active',
    owner: 'Core IT',
    justification: 'E2E Testdaten',
  })

  const link = async (
    relationshipType: string,
    src: CreateElementNodeResponse,
    tgt: CreateElementNodeResponse,
  ) =>
    api.post(`${base}/relationships`, {
      sourceElementId: src.element.id,
      targetElementId: tgt.element.id,
      relationshipType,
      viewId: view.id,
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
    viewUrl: `/v/${view.shortCode}`,
    b04Id: b04.element.id,
    a99Id: a99.element.id,
  }
}

async function createConsistencyScenario(page: Page) {
  const api = await createAuthedApi(page)
  const project = await api.post<IdDto>('/api/projects', { name: 'Playwright Consistency Audit' })
  const base = `/api/projects/${project.id}`
  const model = await api.post<IdDto>(`${base}/model-roots`, {
    name: 'Architektur',
    notation: 'ArchiMate',
  })
  const pkg = await api.post<IdDto>(`${base}/packages`, {
    name: 'Audit-Paket',
    modelRootId: model.id,
  })
  const view = await api.post<ViewDto>(`${base}/views`, {
    name: 'Kernansicht',
    packageId: pkg.id,
    viewType: 'ArchiMateLayered',
  })

  const createOnView = async (
    elementType: string,
    title: string,
    alias: string,
    x: number,
    y: number,
  ) =>
    api.post<CreateElementNodeResponse>(`${base}/views/${view.id}/nodes/create-element`, {
      packageId: pkg.id,
      elementType,
      title,
      alias,
      description: `Beschreibung für ${title}`,
      x,
      y,
    })

  const spofDb = await createOnView('ArchiMate_SystemSoftware', 'Legacy Oracle 11g', 'T-01', 100, 100)
  const app1 = await createOnView('ArchiMate_ApplicationComponent', 'App Alpha', 'A-01', 360, 60)
  const bizProc = await createOnView('ArchiMate_BusinessProcess', 'Abrechnung', 'B-01', 360, 220)

  // Two additional served apps + one semantic orphan outside the active view
  const app2 = await api.post<IdDto>(`${base}/elements`, {
    packageId: pkg.id,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'App Beta',
    alias: 'A-02',
    description: 'Beschreibung für App Beta',
  })
  const app3 = await api.post<IdDto>(`${base}/elements`, {
    packageId: pkg.id,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'App Gamma',
    alias: 'A-03',
    description: 'Beschreibung für App Gamma',
  })
  await api.post<IdDto>(`${base}/elements`, {
    packageId: pkg.id,
    elementType: 'ArchiMate_ApplicationComponent',
    title: 'Verwaiste App',
    alias: 'A-99',
    description: '',
  })

  // SPoF (>= 3 apps) + direct Tech->Business layer bypass
  await api.post(`${base}/relationships`, {
    sourceElementId: spofDb.element.id,
    targetElementId: app1.element.id,
    relationshipType: 'Serving',
    viewId: view.id,
    sourceNodeId: spofDb.node.id,
    targetNodeId: app1.node.id,
  })
  await api.post(`${base}/relationships`, {
    sourceElementId: spofDb.element.id,
    targetElementId: app2.id,
    relationshipType: 'Serving',
  })
  await api.post(`${base}/relationships`, {
    sourceElementId: spofDb.element.id,
    targetElementId: app3.id,
    relationshipType: 'Serving',
  })
  await api.post(`${base}/relationships`, {
    sourceElementId: spofDb.element.id,
    targetElementId: bizProc.element.id,
    relationshipType: 'Serving',
    viewId: view.id,
    sourceNodeId: spofDb.node.id,
    targetNodeId: bizProc.node.id,
  })

  // Mark database as Retired with expired vendor support
  await api.patch(`${base}/portfolio/technologies/${spofDb.element.id}`, {
    vendorSupportEndDate: '2023-12-31',
    technologyStandardStatus: 'Retired',
  })

  return { viewUrl: `/v/${view.shortCode}` }
}

test('Live Impact Analysis overlays blast radius, toggles options, focuses path, and switches upstream', async ({
  page,
}) => {
  await login(page, 'alice@example.com')
  const { viewUrl, b04Id } = await createImpactScenario(page)
  await page.goto(viewUrl)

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
  await drawer.getByRole('button', { name: /Abhängigkeiten \(Unterbau\)/ }).click()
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
  page,
}) => {
  await login(page, 'alice@example.com')
  const { viewUrl } = await createConsistencyScenario(page)
  await page.goto(viewUrl)

  await expect(page.locator('.vue-flow__node', { hasText: 'Legacy Oracle 11g' })).toBeVisible()

  // Open the inspector analysis tab and switch to the consistency check
  await page.getByRole('tab', { name: 'Analyse', exact: true }).click()
  const drawer = page.locator('.analysis-embedded')
  await expect(drawer).toBeVisible()

  await drawer.getByRole('tab', { name: /Konsistenz-Check/ }).click()

  // Project-wide scope shows all 6 elements including the semantic orphan and SPoF / EoL findings
  const elementsMetric = drawer.locator('.metric-tile', { hasText: 'Elemente' })
  await expect(elementsMetric).toContainText('6')
  await expect(drawer.locator('.metric-tile', { hasText: 'Waisen (0 Rel.)' })).toContainText('1')
  const rulesList = drawer.locator('.rules-list')
  await expect(rulesList).toContainText('Verwaiste App')
  await expect(rulesList).toContainText('Legacy Oracle 11g')

  // Switching scope to Active View restricts checks to the 3 elements placed on Kernansicht
  await drawer.getByRole('button', { name: 'Aktive View', exact: true }).click()
  await expect(elementsMetric).toContainText('3')
  await expect(rulesList).not.toContainText('Verwaiste App')

  // Switch back to full project and launch Impact Analysis directly from a Legacy Oracle 11g finding
  await drawer.getByRole('button', { name: 'Gesamter Workspace', exact: true }).click()
  await expect(elementsMetric).toContainText('6')

  const oracleImpactFinding = drawer
    .locator('.finding-item', { hasText: 'Legacy Oracle 11g' })
    .filter({ has: page.getByRole('button', { name: 'Auswirkung', exact: true }) })
    .first()
  await expect(oracleImpactFinding).toBeVisible()
  await oracleImpactFinding.getByRole('button', { name: 'Auswirkung', exact: true }).click()

  // Drawer switches to Impact tab and activates the Live Impact Overlay with Legacy Oracle 11g as root
  await expect(drawer.getByRole('tab', { name: /Auswirkung/ })).toHaveAttribute(
    'aria-selected',
    'true',
  )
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
