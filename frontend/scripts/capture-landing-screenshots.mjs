import { readFileSync, mkdirSync } from 'node:fs'
import { dirname, join, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const require = createRequire(import.meta.url)
const { chromium } = require(resolve(dirname(fileURLToPath(import.meta.url)), '../node_modules/@playwright/test'))

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '../..')
const WERO_DIR = join(ROOT, 'samples', 'EA-Modell WERO Finanzmanufaktur')
const OUT_DIR = join(ROOT, 'landing', 'public', 'screenshots')
const BASE_URL = (process.env.E2E_BASE_URL || 'http://localhost:8080').replace(/\/$/, '')
const DEMO_PW = 'WeroDemo1234!'

async function api(method, path, { token, tenantId, body } = {}) {
  const headers = { 'Content-Type': 'application/json' }
  if (token) headers.Authorization = `Bearer ${token}`
  if (tenantId) headers['X-Tenant-Id'] = tenantId

  const res = await fetch(`${BASE_URL}/api${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  })
  const text = await res.text()
  let data = null
  try {
    data = text ? JSON.parse(text) : null
  } catch {
    data = text
  }
  if (!res.ok) {
    throw new Error(`${method} /api${path} -> ${res.status}: ${typeof data === 'string' ? data : JSON.stringify(data)}`)
  }
  return data
}

async function loginApi(email, password) {
  return api('POST', '/auth/login', { body: { email, password } })
}

async function seedWero() {
  const adminLogin = await loginApi('admin@example.com', 'Admin1234!')
  const adminToken = adminLogin.token
  const adminId = adminLogin.user.id

  const tenant = await api('POST', '/tenants', {
    token: adminToken,
    body: { name: 'WERO Finanzmanufaktur AG', administratorUserId: adminId },
  })
  const tid = tenant.id

  const teamSpecs = [
    ['Enterprise Architecture & IT-Strategie', 'Zentrales EA-Team, Owner des Kern-Repositorys und des Mandantenkatalogs.'],
    ['Digital Assets & Krypto', 'Programmteam Crypto-4-All (Zürich & Singapur).'],
    ['IT-Infrastruktur & Cloud', 'Plattform-, Betriebs- und Cloud-Team (Programm All-2-Cloud).'],
    ['Compliance, Risk & Security (GRC)', 'CISO-Office, Compliance und Risk – kommentiert und prüft.'],
    ['Geschäftsleitung', 'Vorstand – liest Entscheidungs-Sichten.'],
  ]

  const teams = {}
  for (const [name, description] of teamSpecs) {
    const created = await api('POST', `/tenants/${tid}/teams`, {
      token: adminToken,
      tenantId: tid,
      body: { name, description, tenantId: tid },
    })
    teams[name] = created.id
  }

  const userSpecs = [
    ['Andrea Frei', 'andrea.frei@wero.test', 'Enterprise Architecture & IT-Strategie', 'Editor'],
    ['Laura Kessler', 'laura.kessler@wero.test', 'Enterprise Architecture & IT-Strategie', 'Editor'],
    ['Kevin Baumann', 'kevin.baumann@wero.test', 'Enterprise Architecture & IT-Strategie', 'Editor'],
    ['Thomas Lim', 'thomas.lim@wero.test', 'Digital Assets & Krypto', 'Editor'],
    ['Elena Moser', 'elena.moser@wero.test', 'Digital Assets & Krypto', 'Editor'],
    ['Sarah Collins', 'sarah.collins@wero.test', 'IT-Infrastruktur & Cloud', 'Editor'],
    ['Marc Gerber', 'marc.gerber@wero.test', 'IT-Infrastruktur & Cloud', 'Editor'],
    ['Priya Nair', 'priya.nair@wero.test', 'Compliance, Risk & Security (GRC)', 'Commenter'],
    ['Daniel Wong', 'daniel.wong@wero.test', 'Compliance, Risk & Security (GRC)', 'Commenter'],
    ['Marco Zingg', 'marco.zingg@wero.test', 'Geschäftsleitung', 'Commenter'],
    ['Urs Fankhauser', 'urs.fankhauser@wero.test', 'Geschäftsleitung', 'Commenter'],
    ['Mike Johnson', 'mike.johnson@wero.test', 'Compliance, Risk & Security (GRC)', 'Viewer'],
  ]

  const users = {}
  for (const [displayName, email, teamName, role] of userSpecs) {
    const u = await api('POST', '/admin/users', {
      token: adminToken,
      tenantId: tid,
      body: {
        email,
        displayName,
        password: DEMO_PW,
        initialTeamId: teams[teamName],
        initialTeamRole: role,
        isSuperAdmin: false,
      },
    })
    users[email] = u.id
  }

  const andreaLogin = await loginApi('andrea.frei@wero.test', DEMO_PW)
  const thomasLogin = await loginApi('thomas.lim@wero.test', DEMO_PW)
  const sarahLogin = await loginApi('sarah.collins@wero.test', DEMO_PW)
  const priyaLogin = await loginApi('priya.nair@wero.test', DEMO_PW)

  const createWorkspace = async (token, name, description, teamName, shares) => {
    const proj = await api('POST', '/projects', {
      token,
      tenantId: tid,
      body: { name, description, teamId: teams[teamName] },
    })
    for (const [shareTeam, role] of shares) {
      await api('PUT', `/projects/${proj.id}/shares/${teams[shareTeam]}`, {
        token,
        tenantId: tid,
        body: { role },
      })
    }
    return proj.id
  }

  const coreId = await createWorkspace(
    andreaLogin.token,
    'WERO Kern-Repository',
    'Konzernweite Enterprise Architecture: Strategie, Fähigkeiten, Applikationsportfolio & Infrastruktur.',
    'Enterprise Architecture & IT-Strategie',
    [
      ['Digital Assets & Krypto', 'Editor'],
      ['IT-Infrastruktur & Cloud', 'Editor'],
      ['Compliance, Risk & Security (GRC)', 'Commenter'],
      ['Geschäftsleitung', 'Viewer'],
    ],
  )

  const cryptoId = await createWorkspace(
    thomasLogin.token,
    'Programm Crypto-4-All',
    'Lösungsarchitektur und Go-Live-Übergang für Krypto-Handel und -Verwahrung.',
    'Digital Assets & Krypto',
    [
      ['Enterprise Architecture & IT-Strategie', 'Editor'],
      ['IT-Infrastruktur & Cloud', 'Viewer'],
      ['Compliance, Risk & Security (GRC)', 'Commenter'],
      ['Geschäftsleitung', 'Viewer'],
    ],
  )

  const cloudId = await createWorkspace(
    sarahLogin.token,
    'Programm All-2-Cloud',
    'Landing Zone, API-Gateway-Fassade und schrittweise Migration auf Swiss Sovereign Hybrid Cloud.',
    'IT-Infrastruktur & Cloud',
    [
      ['Enterprise Architecture & IT-Strategie', 'Editor'],
      ['Digital Assets & Krypto', 'Viewer'],
      ['Compliance, Risk & Security (GRC)', 'Commenter'],
      ['Geschäftsleitung', 'Viewer'],
    ],
  )

  const importJson = async (projectId, token, fileName) => {
    const payload = JSON.parse(readFileSync(join(WERO_DIR, fileName), 'utf8'))
    await api('POST', `/projects/${projectId}/import`, {
      token,
      tenantId: tid,
      body: payload,
    })
  }

  await importJson(coreId, andreaLogin.token, 'wero-kern-repository.v1.json')
  await importJson(cryptoId, thomasLogin.token, 'wero-programm-crypto-4-all.v1.json')
  await importJson(cloudId, sarahLogin.token, 'wero-programm-all-2-cloud.v1.json')

  const coreWs = await api('GET', `/projects/${coreId}/workspace`, {
    token: andreaLogin.token,
    tenantId: tid,
  })
  const coreByAlias = Object.fromEntries(coreWs.elements.map((e) => [e.alias, e]))

  // Publish Shared Core elements into the tenant catalog
  const publishSpec = [
    ['S-07', 'Capability', 'Andrea Frei'],
    ['M-06', 'Goal', 'Andrea Frei'],
    ['M-08', 'Outcome', 'Andrea Frei'],
    ['M-09', 'Outcome', 'Andrea Frei'],
    ['M-13', 'Standard', 'Andrea Frei'],
    ['B-08', 'Data', 'Kevin Baumann'],
    ['A-01', 'CoreSystem', 'Laura Kessler'],
    ['A-02', 'CoreSystem', 'Laura Kessler'],
    ['A-03', 'CoreSystem', 'Laura Kessler'],
    ['A-05', 'CoreSystem', 'Laura Kessler'],
    ['A-06', 'CoreSystem', 'Laura Kessler'],
    ['A-17', 'CoreSystem', 'Laura Kessler'],
    ['A-19', 'CoreSystem', 'Marc Gerber'],
    ['A-20', 'CoreSystem', 'Sarah Collins'],
    ['T-04', 'Standard', 'Sarah Collins'],
  ]

  const catalogIds = {}
  for (const [alias, category, owner] of publishSpec) {
    const el = coreByAlias[alias]
    if (!el) continue
    const isApp = el.elementType === 'ArchiMate_ApplicationComponent'
    const pub = await api('POST', `/projects/${coreId}/elements/${el.id}/publications`, {
      token: andreaLogin.token,
      tenantId: tid,
      body: {
        title: el.title,
        alias: el.alias || '',
        description: el.description || '',
        category,
        expectedVersion: 0,
        ...(isApp ? { owner, standardStatus: 'Approved' } : {}),
      },
    })
    catalogIds[alias] = pub.id
  }

  // Adopt Shared Core references into Crypto-4-All & All-2-Cloud
  const adoptInto = async (projectId, token, aliases, viewCode) => {
    const ws = await api('GET', `/projects/${projectId}/workspace`, { token, tenantId: tid })
    const pkg = ws.packages.find((p) => p.name.startsWith('90_')) || ws.packages[0]
    const view = ws.views.find((v) => v.name.startsWith(viewCode)) || ws.views[0]
    const baseY = Math.max(...view.nodes.map((n) => n.y + n.height), 0) + 110
    for (let i = 0; i < aliases.length; i += 1) {
      const alias = aliases[i]
      if (!catalogIds[alias]) continue
      await api('POST', `/projects/${projectId}/catalog-references`, {
        token,
        tenantId: tid,
        body: {
          entryId: catalogIds[alias],
          packageId: pkg.id,
          viewId: view.id,
          x: 40 + i * 250,
          y: baseY,
        },
      })
    }
  }

  await adoptInto(cryptoId, thomasLogin.token, ['S-07', 'M-06', 'M-08', 'A-01', 'A-05', 'T-04'], 'CV01')
  await adoptInto(cloudId, sarahLogin.token, ['T-04', 'M-13', 'A-01', 'A-03', 'A-20', 'A-02'], 'KV01')

  // Assign personal owners (Editors only) to core elements & views
  const ownerPlan = {
    'andrea.frei@wero.test': ['S-02', 'A-10', 'G-01', 'G-02', 'V01', 'V02', 'V04', 'V06', 'V07', 'V08'],
    'kevin.baumann@wero.test': ['S-03', 'S-04', 'S-05', 'S-06', 'B-03', 'B-06', 'B-07', 'B-08', 'V03'],
    'laura.kessler@wero.test': ['S-08', 'B-04', 'B-09', 'A-01', 'A-02', 'A-03', 'A-07', 'A-15'],
    'thomas.lim@wero.test': ['S-07', 'G-06'],
    'marc.gerber@wero.test': ['A-09', 'A-11', 'A-19', 'T-01', 'T-02', 'T-03', 'T-05', 'T-06', 'T-08', 'V05'],
    'sarah.collins@wero.test': ['T-04', 'A-20', 'G-05'],
  }

  const coreViewByCode = Object.fromEntries(coreWs.views.map((v) => [v.name.split(' ')[0], v]))
  for (const [email, aliases] of Object.entries(ownerPlan)) {
    const ownerUserId = users[email]
    for (const alias of aliases) {
      if (coreViewByCode[alias]) {
        await api('PATCH', `/projects/${coreId}/views/${coreViewByCode[alias].id}`, {
          token: andreaLogin.token,
          tenantId: tid,
          body: { ownerUserId },
        })
      } else if (coreByAlias[alias]) {
        try {
          await api('PATCH', `/projects/${coreId}/elements/${coreByAlias[alias].id}`, {
            token: andreaLogin.token,
            tenantId: tid,
            body: { ownerUserId },
          })
        } catch (err) {
          if (!String(err).includes('persönlicher Owner')) throw err
        }
      }
    }
  }

  // Ensure SLA tag on A-01, T-03 & M-09 for realistic SLA budget in Impact Analysis
  for (const alias of ['A-01', 'T-03', 'M-09']) {
    const el = coreByAlias[alias]
    if (!el) continue
    const tags = [...(el.tags || []).filter((t) => t.key !== 'slaPercent'), { key: 'slaPercent', value: '99.95' }]
    await api('PATCH', `/projects/${coreId}/elements/${el.id}`, {
      token: andreaLogin.token,
      tenantId: tid,
      body: { tags },
    })
  }

  await relayoutWorkspace(coreId, andreaLogin.token, tid)

  // Add a review comment from CISO Priya Nair on A-01
  if (coreByAlias['A-01']) {
    await api('POST', `/projects/${coreId}/comments`, {
      token: priyaLogin.token,
      tenantId: tid,
      body: {
        targetType: 'Element',
        targetId: coreByAlias['A-01'].id,
        body: 'BYOK-Schlüsselrotation vor Welle 1 mit @Laura Kessler im Sicherheitsreview bestätigen.',
        mentionedUserIds: [users['laura.kessler@wero.test']],
      },
    })
  }

  return { tid, coreId, coreWs, coreViewByCode, coreByAlias }
}

async function relayoutWorkspace(projectId, token, tenantId) {
  const W = 220
  const H = 98
  const GX = 90
  const GY = 130
  const ws = await api('GET', `/projects/${projectId}/workspace`, { token, tenantId })
  const refPkgs = new Set(ws.packages.filter((p) => p.name.startsWith('90_')).map((p) => p.id))
  const refEls = new Set(ws.elements.filter((e) => refPkgs.has(e.packageId)).map((e) => e.id))

  for (const v of ws.views) {
    const nodes = v.nodes.filter((n) => !n.parentNodeId && !refEls.has(n.elementId))
    const refs = v.nodes.filter((n) => refEls.has(n.elementId))
    const rows = []
    for (const n of [...nodes].sort((a, b) => a.y - b.y || a.x - b.x)) {
      if (rows.length > 0 && Math.abs(rows[rows.length - 1][0].y - n.y) < 40) {
        rows[rows.length - 1].push(n)
      } else {
        rows.push([n])
      }
    }
    if (refs.length > 0) rows.push([...refs].sort((a, b) => a.x - b.x))
    if (rows.length === 0) continue

    const widest = Math.max(...rows.map((r) => r.length))
    const pos = {}
    const layoutNodes = []
    rows.forEach((row, ri) => {
      if (!(refs.length > 0 && ri === rows.length - 1)) {
        row.sort((a, b) => a.x - b.x)
      }
      const off = ((widest - row.length) * (W + GX)) / 2
      row.forEach((n, ci) => {
        const x = Math.round(40 + off + ci * (W + GX))
        const y = 40 + ri * (H + GY)
        pos[n.id] = [x, y, ri]
        layoutNodes.push({ nodeId: n.id, x, y, width: W, height: H })
      })
    })

    const layoutEdges = []
    for (const e of v.edges) {
      if (!pos[e.sourceNodeId] || !pos[e.targetNodeId]) continue
      const [sx, , sr] = pos[e.sourceNodeId]
      const [tx, , tr] = pos[e.targetNodeId]
      let sourceHandle = 'bottom'
      let targetHandle = 'top'
      if (sr === tr) {
        ;[sourceHandle, targetHandle] = sx < tx ? ['right', 'left'] : ['left', 'right']
      } else if (sr > tr) {
        ;[sourceHandle, targetHandle] = ['top', 'bottom']
      }
      layoutEdges.push({ edgeId: e.id, sourceHandle, targetHandle, waypoints: [] })
    }

    await api('PUT', `/projects/${projectId}/views/${v.id}/layout`, {
      token,
      tenantId,
      body: { nodes: layoutNodes, edges: layoutEdges },
    })
  }
}

async function loginPage(page, email, password) {
  await page.goto(`${BASE_URL}/login`, { waitUntil: 'networkidle' })
  await page.getByLabel('E-Mail-Adresse').fill(email)
  await page.getByLabel('Passwort', { exact: true }).fill(password)
  await page.getByRole('button', { name: 'Anmelden', exact: true }).click()
  await page.waitForURL(/\/projects/, { timeout: 15000 })
}

async function settle(page, ms = 600) {
  await page.evaluate(() => document.fonts.ready)
  const toasts = page.locator('.toast-item button')
  const count = await toasts.count()
  for (let i = 0; i < count; i += 1) {
    await toasts.first().click({ timeout: 500 }).catch(() => {})
  }
  await page.waitForTimeout(ms)
}

async function main() {
  mkdirSync(OUT_DIR, { recursive: true })
  console.log(`Seeding WERO Finanzmanufaktur AG against ${BASE_URL} …`)
  const { coreId, coreViewByCode } = await seedWero()

  const browser = await chromium.launch({ headless: true })
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2 })
  const page = await context.newPage()

  // Second user context for live SignalR presence avatar in Studio
  const peerContext = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2 })
  const peerPage = await peerContext.newPage()

  try {
    await Promise.all([
      loginPage(page, 'andrea.frei@wero.test', DEMO_PW),
      loginPage(peerPage, 'laura.kessler@wero.test', DEMO_PW),
    ])

    // 1. Mandanten-Übersicht & Cockpit
    await page.waitForSelector('.tenant-dashboard .grid', { timeout: 15000 })
    await page.waitForSelector('.dash-loading', { state: 'detached', timeout: 15000 }).catch(() => {})
    await settle(page, 900)
    await page.screenshot({ path: join(OUT_DIR, '01-cockpit.png') })
    console.log('Captured 01-cockpit.png')

    // 2. Studio (V04 Application Cooperation & Integration) with live presence & selected element
    const v04 = coreViewByCode.V04
    const v04Url = `${BASE_URL}/v/${v04.shortCode}`
    await Promise.all([
      page.goto(v04Url, { waitUntil: 'networkidle' }),
      peerPage.goto(v04Url, { waitUntil: 'networkidle' }),
    ])
    await page.waitForSelector('.vue-flow__node', { timeout: 15000 })
    await settle(page, 800)
    const fitBtn = page.getByRole('button', { name: 'Ansicht einpassen' })
    if (await fitBtn.isVisible()) await fitBtn.click()
    await settle(page, 500)
    await page.locator('.explorer-panel').getByText('04_Application', { exact: false }).first().click()
    await settle(page, 250)
    await page.locator('.explorer-panel').getByText('Avaloq Kernbankensystem', { exact: false }).first().click()
    await settle(page, 700)
    await page.screenshot({ path: join(OUT_DIR, '02-studio.png') })
    console.log('Captured 02-studio.png')

    // 3. Applikationsportfolio (TIME-Matrix & Übersicht)
    await page.goto(`${BASE_URL}/projects/${coreId}/portfolio/overview`, { waitUntil: 'networkidle' })
    await page.waitForSelector('.matrix-shell', { timeout: 15000 })
    await settle(page, 800)
    await page.screenshot({ path: join(OUT_DIR, '03-portfolio.png') })
    console.log('Captured 03-portfolio.png')

    // 4. Transformation (Roadmap)
    await page.goto(`${BASE_URL}/projects/${coreId}/transformation/roadmap?horizon=3y`, { waitUntil: 'networkidle' })
    await page.waitForSelector('.rm-head', { timeout: 15000 })
    await settle(page, 800)
    await page.screenshot({ path: join(OUT_DIR, '04-transformation.png') })
    console.log('Captured 04-transformation.png')

    // 5. Auswirkungsanalyse (Blast Radius on V06 End-to-End Traceability)
    const v06 = coreViewByCode.V06
    const v06Url = `${BASE_URL}/v/${v06.shortCode}`
    await page.goto(v06Url, { waitUntil: 'networkidle' })
    await page.waitForSelector('.vue-flow__node', { timeout: 15000 })
    await settle(page, 600)
    if (await fitBtn.isVisible()) await fitBtn.click()
    await settle(page, 400)
    await page.locator('.explorer-panel').getByText('05_Technology', { exact: false }).first().click()
    await settle(page, 250)
    await page.locator('.explorer-panel').getByText('Oracle Database 19c', { exact: false }).first().click()
    await settle(page, 400)
    const impactTrigger = page.locator('button[title="Auswirkung dieses Elements analysieren"]')
    if (await impactTrigger.isVisible()) {
      await impactTrigger.click()
    } else {
      await page.getByRole('button', { name: 'Auswirkung', exact: true }).first().click()
    }
    await settle(page, 500)
    const calcBtn = page.getByRole('button', { name: 'Auswirkung berechnen' })
    if (await calcBtn.isVisible()) await calcBtn.click()
    await settle(page, 800)
    if (await fitBtn.isVisible()) await fitBtn.click()
    await settle(page, 600)
    await page.screenshot({ path: join(OUT_DIR, '05-impact.png') })
    console.log('Captured 05-impact.png')

    // 6. Mandantenweiter KI-Chat (BYOK) mit deterministischen Antworten über echte HomeChatPanel-UI
    const chatThreadId = '11111111-1111-4111-8111-111111111111'
    const nowIso = new Date().toISOString()
    await page.route('**/api/ai/status', async (route) => {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          configured: true,
          provider: 'Gemini',
          model: 'gemini-2.5-flash',
          defaultProvider: 'Gemini',
          defaultModelId: 'gemini-2.5-flash',
          defaultReasoningEffort: 'medium',
          models: [
            { provider: 'Gemini', modelId: 'gemini-2.5-flash', displayName: 'Gemini 2.5 Flash (BYOK)', supportsThinking: true, isDefault: true },
            { provider: 'OpenAI', modelId: 'gpt-5', displayName: 'GPT-5 (BYOK)', supportsThinking: true, isDefault: false },
            { provider: 'Anthropic', modelId: 'claude-sonnet-4-5', displayName: 'Claude Sonnet 4.5 (BYOK)', supportsThinking: true, isDefault: false },
          ],
        }),
      })
    })
    await page.route('**/api/me/ai/chat/threads', async (route) => {
      if (route.request().method() === 'GET') {
        await route.fulfill({
          status: 200,
          contentType: 'application/json',
          body: JSON.stringify([
            {
              id: chatThreadId,
              projectId: null,
              title: 'Wo hakt es bei der Transformation …',
              allowMutations: true,
              messageCount: 2,
              createdAt: nowIso,
              updatedAt: nowIso,
              preferredProvider: 'Gemini',
              preferredModelId: 'gemini-2.5-flash',
              reasoningEffort: 'medium',
              aiAudience: 'management',
            },
          ]),
        })
      } else {
        await route.continue()
      }
    })
    await page.route(`**/api/me/ai/chat/threads/${chatThreadId}`, async (route) => {
      await route.fulfill({
        status: 200,
        contentType: 'application/json',
        body: JSON.stringify({
          id: chatThreadId,
          projectId: null,
          title: 'Wo hakt es bei der Transformation …',
          allowMutations: true,
          createdAt: nowIso,
          updatedAt: nowIso,
          preferredProvider: 'Gemini',
          preferredModelId: 'gemini-2.5-flash',
          reasoningEffort: 'medium',
          aiAudience: 'management',
          messages: [
            {
              id: '22222222-2222-4222-8222-222222222221',
              threadId: chatThreadId,
              role: 'user',
              content: 'Wo hakt es bei der Transformation (Synchronisationspunkte, Ablösungen, Ausnahmen) und was ist am dringendsten?',
              toolCalls: [],
              createdAt: nowIso,
            },
            {
              id: '22222222-2222-4222-8222-222222222222',
              threadId: chatThreadId,
              role: 'assistant',
              modelLabel: 'Gemini 2.5 Flash (BYOK)',
              toolCalls: [
                { toolName: 'get_tenant_dashboard', kind: 'read', summary: 'Mandanten-Übersicht geladen', success: true },
                { toolName: 'get_synchronization_points', kind: 'read', summary: 'Synchronisationspunkte geladen (2)', success: true },
                { toolName: 'get_synchronization_points', kind: 'read', summary: 'Synchronisationspunkte geladen (1)', success: true },
                { toolName: 'get_application_portfolio', kind: 'read', summary: 'Applikationsportfolio geladen (16 Applikationen)', success: true },
              ],
              content: [
                'Über alle drei WERO-Workspaces zeigt die Transformationsauswertung drei zentrale Schwerpunkte:',
                '',
                '### 1. Synchronisationspunkte & Abnahmekriterien',
                '- **All-2-Cloud – Landing Zone (Solltermin 30.06.2027):** Drei von vier Abnahmekriterien sind noch offen, darunter das *FINMA-Auslagerungsdossier inkl. Exit-Plan* und die *BYOK-Schlüsselzeremonie (HSM)*.',
                '- **All-2-Cloud – ESB-Abschaltung Welle 1 (Solltermin Q1 2028):** Noch 0 von 2 Kriterien bestätigt.',
                '- **Crypto-4-All – Go-Live Krypto-Verwahrung (Solltermin 30.09.2027):** Vier von fünf Kriterien offen (u. a. *Penetrationstest-Bericht*).',
                '',
                '### 2. Kritische Altlasten & offene Ausnahmen',
                '- **Microsoft Exchange 2019 & Office (On-Prem):** Herstellersupport bereits abgelaufen; die Ablösung durch **Microsoft 365** hängt an der Cloud-Landing-Zone.',
                '- **Isoliertes Legacy-IAM-Modul (A-06):** Läuft mit offener Ausnahme bis zur vollständigen Übernahme durch **SailPoint & AD Zentral-IAM**.',
                '',
                '### Priorität 1 (jetzt angehen)',
                '1. **Regulatorisches Fundament:** FINMA-Auslagerungsdossier und BYOK-Schlüsselkonzept abschliessen, da sonst die gesamte Cloud-Migration blockiert.',
                '2. **Support-Risiko schliessen:** Exchange-2019-Ablösung auf Welle 1 vorziehen und Legacy-IAM-Restanten bereinigen.',
              ].join('\n'),
              createdAt: nowIso,
            },
          ],
        }),
      })
    })

    await page.goto(`${BASE_URL}/projects?tab=chat`, { waitUntil: 'networkidle' })
    await page.waitForSelector('.hc-main', { timeout: 15000 })
    await page.waitForSelector('.hc-main :text("Synchronisationspunkte")', { timeout: 15000 })
    await settle(page, 700)
    await page.screenshot({ path: join(OUT_DIR, '06-ai-chat.png') })
    console.log('Captured 06-ai-chat.png')
  } finally {
    await peerContext.close()
    await context.close()
    await browser.close()
  }
}

main().catch((err) => {
  console.error(err)
  process.exit(1)
})
