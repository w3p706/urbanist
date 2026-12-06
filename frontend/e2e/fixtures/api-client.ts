import { expect, type APIRequestContext, type APIResponse } from '@playwright/test'
import { readFileSync } from 'node:fs'
import { dirname, resolve } from 'node:path'
import { fileURLToPath } from 'node:url'
import type {
  AuthResponse,
  CreateElementAndNodeResponse,
  CreateRelationshipResponse,
  DiagramViewDto,
  ModelElementDto,
  ModelNotation,
  ModelRootDto,
  PackageDto,
  ProjectSummaryDto,
  TeamRole,
  ViewType,
} from '@/types/models'

const REPO_ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..')

export function uniqueName(prefix: string): string {
  return `${prefix} ${crypto.randomUUID().slice(0, 8)}`
}

export interface ApiClientOptions {
  token: string
  tenantId?: string | null
}

export interface RawRequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  data?: unknown
  headers?: Record<string, string>
}

export class E2eApiClient {
  readonly request: APIRequestContext
  readonly token: string
  readonly tenantId?: string | null

  constructor(request: APIRequestContext, options: ApiClientOptions) {
    this.request = request
    this.token = options.token
    this.tenantId = options.tenantId
  }

  private buildHeaders(extra?: Record<string, string>): Record<string, string> {
    const headers: Record<string, string> = {
      Authorization: `Bearer ${this.token}`,
      ...extra,
    }
    if (this.tenantId) {
      headers['X-Tenant-Id'] = this.tenantId
    }
    return headers
  }

  async raw(path: string, options: RawRequestOptions = {}): Promise<APIResponse> {
    const method = options.method ?? 'GET'
    const headers = this.buildHeaders(options.headers)
    return this.request.fetch(path, {
      method,
      headers,
      data: options.data,
    })
  }

  private async requestJson<T>(
    method: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE',
    path: string,
    data?: unknown,
    extraHeaders?: Record<string, string>,
  ): Promise<T> {
    const response = await this.raw(path, { method, data, headers: extraHeaders })
    if (!response.ok()) {
      const body = await response.text()
      expect(response.ok(), `${method} ${path} -> ${response.status()}: ${body}`).toBeTruthy()
    }
    if (response.status() === 204) {
      return undefined as T
    }
    const text = await response.text()
    if (!text) {
      return undefined as T
    }
    return JSON.parse(text) as T
  }

  get<T = Record<string, unknown>>(path: string): Promise<T> {
    return this.requestJson<T>('GET', path)
  }

  post<T = Record<string, unknown>>(
    path: string,
    data?: unknown,
    extraHeaders?: Record<string, string>,
  ): Promise<T> {
    return this.requestJson<T>('POST', path, data, extraHeaders)
  }

  put<T = Record<string, unknown>>(path: string, data?: unknown): Promise<T> {
    return this.requestJson<T>('PUT', path, data)
  }

  patch<T = Record<string, unknown>>(path: string, data?: unknown): Promise<T> {
    return this.requestJson<T>('PATCH', path, data)
  }

  delete<T = void>(path: string): Promise<T> {
    return this.requestJson<T>('DELETE', path)
  }
}

export interface CreateWorkspaceOptions {
  name?: string
  description?: string
  teamId?: string
  withStarterModel?: boolean
  modelName?: string
  notation?: ModelNotation
  packageName?: string
  viewName?: string
  viewType?: ViewType
}

export interface IsolatedWorkspaceResult {
  project: ProjectSummaryDto
  basePath: string
  modelRoot?: ModelRootDto
  pkg?: PackageDto
  view?: DiagramViewDto
  viewUrl?: string
}

export async function createIsolatedWorkspace(
  api: E2eApiClient,
  options: CreateWorkspaceOptions = {},
): Promise<IsolatedWorkspaceResult> {
  const project = await api.post<ProjectSummaryDto>('/api/projects', {
    name: options.name ?? uniqueName('E2E Workspace'),
    ...(options.description ? { description: options.description } : {}),
    ...(options.teamId ? { teamId: options.teamId } : {}),
  })
  const basePath = `/api/projects/${project.id}`

  if (options.withStarterModel === false) {
    return { project, basePath }
  }

  const notation = options.notation ?? 'ArchiMate'
  const modelRoot = await api.post<ModelRootDto>(`${basePath}/model-roots`, {
    name: options.modelName ?? 'Architektur',
    notation,
  })
  const pkg = await api.post<PackageDto>(`${basePath}/packages`, {
    name: options.packageName ?? 'Kern',
    modelRootId: modelRoot.id,
  })
  const view = await api.post<DiagramViewDto>(`${basePath}/views`, {
    name: options.viewName ?? 'Übersicht',
    packageId: pkg.id,
    viewType:
      options.viewType ??
      (notation === 'UML'
        ? 'UmlClass'
        : notation === 'BPMN'
          ? 'BpmnProcess'
          : 'ArchiMateLayered'),
  })

  return {
    project,
    basePath,
    modelRoot,
    pkg,
    view,
    viewUrl: `/v/${view.shortCode}`,
  }
}

export async function importSampleIntoWorkspace(
  api: E2eApiClient,
  projectId: string,
  sampleFileName: string,
): Promise<Record<string, unknown>> {
  const samplePath = resolve(REPO_ROOT, 'samples', sampleFileName)
  const rawJson = readFileSync(samplePath, 'utf8')
  const response = await api.raw(`/api/projects/${projectId}/import`, {
    method: 'POST',
    data: rawJson,
    headers: { 'Content-Type': 'application/json' },
  })
  expect(response.ok(), `Import ${sampleFileName} failed: ${await response.text()}`).toBeTruthy()
  return (await response.json()) as Record<string, unknown>
}

export function getSampleFilePath(sampleFileName: string): string {
  return resolve(REPO_ROOT, 'samples', sampleFileName)
}

export async function createNodeWithElement(
  api: E2eApiClient,
  projectId: string,
  viewId: string,
  payload: {
    packageId: string
    elementType: string
    title: string
    alias?: string
    description?: string
    x?: number
    y?: number
    tags?: Array<{ key: string; value: string }>
  },
): Promise<CreateElementAndNodeResponse> {
  return api.post<CreateElementAndNodeResponse>(
    `/api/projects/${projectId}/views/${viewId}/nodes/create-element`,
    payload,
  )
}

export async function createModelElement(
  api: E2eApiClient,
  projectId: string,
  payload: {
    packageId: string
    elementType: string
    title: string
    alias?: string
    description?: string
  },
): Promise<ModelElementDto> {
  return api.post<ModelElementDto>(`/api/projects/${projectId}/elements`, payload)
}

export async function createRelationship(
  api: E2eApiClient,
  projectId: string,
  payload: {
    sourceElementId: string
    targetElementId: string
    relationshipType: string
    name?: string
    viewId?: string
    sourceNodeId?: string
    targetNodeId?: string
  },
): Promise<CreateRelationshipResponse> {
  return api.post<CreateRelationshipResponse>(`/api/projects/${projectId}/relationships`, payload)
}

export interface ProvisionedUserSpec {
  displayName: string
  role: TeamRole
  password?: string
}

export interface ProvisionedUserResult {
  id: string
  email: string
  displayName: string
  password: string
  role: TeamRole
  token: string
  refreshToken?: string | null
  session: AuthResponse
  api: E2eApiClient
}

export interface ProvisionedTeamResult {
  tenantId?: string
  teamId: string
  teamName: string
  users: ProvisionedUserResult[]
}

export async function createProvisionedTeamAndUsers(
  adminApi: E2eApiClient,
  options: {
    teamName?: string
    tenantName?: string
    users: ProvisionedUserSpec[]
  },
): Promise<ProvisionedTeamResult> {
  const teamName = options.teamName ?? uniqueName('E2E Team')

  let tenantId: string | undefined
  let teamId: string

  if (options.tenantName) {
    const tenant = await adminApi.post<{ id: string }>('/api/tenants', {
      name: options.tenantName,
    })
    tenantId = tenant.id
    const team = await adminApi.post<{ id: string }>(`/api/tenants/${tenantId}/teams`, {
      name: teamName,
    })
    teamId = team.id
  } else {
    const team = await adminApi.post<{ id: string }>('/api/admin/teams', {
      name: teamName,
    })
    teamId = team.id
  }

  const users: ProvisionedUserResult[] = []
  for (const spec of options.users) {
    const suffix = crypto.randomUUID().slice(0, 10)
    const email = `e2e-${suffix}@example.org`
    const password = spec.password ?? 'E2eTest123!'

    let userId: string
    if (tenantId) {
      const created = await adminApi.post<{ id: string }>('/api/admin/users', {
        email,
        displayName: spec.displayName,
        password,
        isSuperAdmin: false,
      })
      userId = created.id
      await adminApi.put(`/api/tenants/${tenantId}/teams/${teamId}/members/${userId}`, {
        role: spec.role,
      })
    } else {
      const created = await adminApi.post<{ id: string }>('/api/admin/users', {
        email,
        displayName: spec.displayName,
        password,
        isSuperAdmin: false,
        initialTeamId: teamId,
        initialTeamRole: spec.role,
      })
      userId = created.id
    }

    const loginResp = await adminApi.request.post('/api/auth/login', {
      data: { email, password },
    })
    expect(loginResp.ok(), `Provisioned login failed for ${email}: ${await loginResp.text()}`).toBeTruthy()
    const auth = (await loginResp.json()) as AuthResponse

    users.push({
      id: userId,
      email,
      displayName: spec.displayName,
      password,
      role: spec.role,
      token: auth.token,
      refreshToken: auth.refreshToken,
      session: auth,
      api: new E2eApiClient(adminApi.request, { token: auth.token, tenantId }),
    })
  }

  return {
    tenantId,
    teamId,
    teamName,
    users,
  }
}
