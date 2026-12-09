import type { ViewpointDto, SaveViewpoint } from '@/types/models'
import type {
  PublicPortfolio,
  AccessType,
  AdminAiProviderConfigDto,
  AdminInvitationDto,
  AdminPersonalAccessTokenDto,
  AdminTeamDto,
  AdminTeamMemberDto,
  AdminTenantSummaryDto,
  AdminUserDto,
  TenantMemberDto,
  AiAudience,
  AiChatJobStatusResponse,
  AssignableOwnerDto,
  AiChatThreadDetailDto,
  AiChatThreadSummaryDto,
  AiDiagramDraftResponse,
  AiDiagramJobStatusResponse,
  AiLayoutJobStatusResponse,
  AiProviderId,
  AiReasoningEffort,
  AiStatusResponse,
  ApplicationPortfolioItemDto,
  ApplyAiDiagramRequest,
  ApplyAiDiagramResponse,
  ArchiMateConflictPolicy,
  ArchiMateImportMode,
  ArchiMateImportResultDto,
  AuthResponse,
  BatchUpdateViewLayoutRequest,
  BpmnEventDefinition,
  BpmnLoopCharacteristic,
  CloseApplicationExceptionRequest,
  CommentDto,
  CommentTargetType,
  ConfirmElementReviewRequest,
  ConsistencyCheckResponseDto,
  DashboardBriefingDto,
  DashboardFilterRequest,
  TenantDashboardDto,
  MyOwnedEntitiesDto,
  ProjectOwnershipOverviewDto,
  SynchronizationPointDto,
  UpsertSynchronizationPointRequest,
  CreateSynchronizationPointCriterionRequest,
  PatchSynchronizationPointCriterionRequest,
  ConfirmSynchronizationPointCriterionRequest,
  CreateApplicationExceptionRequest,
  CreateApplicationSuccessionRequest,
  CreateElementAndNodeResponse,
  CreatePersonalAccessTokenRequest,
  CreatePersonalAccessTokenResponse,
  CreateProjectFromImportResultDto,
  CreateRelationshipResponse,
  DiagramViewDto,
  EdgeHandleId,
  EdgeWaypointDto,
  ElementTagDto,
  ElementType,
  GenerateAiDiagramRequest,
  ImpactAnalysisDirection,
  ImpactAnalysisResponseDto,
  InformationFlowResponseDto,
  ImportErrorDto,
  InboxPageDto,
  InboxSummaryDto,
  ImportResultDto,
  InvitationPreviewDto,
  McpViewExportSnapshotDto,
  MentionableUserDto,
  ModelElementDto,
  ModelElementReviewItemDto,
  ModelNotation,
  ModelRelationshipDto,
  ModelRootDto,
  OptimizeAiLayoutRequest,
  PackageDto,
  PatchApplicationExceptionRequest,
  PatchApplicationSuccessionRequest,
  PatchElementReviewRequest,
  PatchPortfolioMetadataRequest,
  PatchTechnologyGovernanceRequest,
  PersonalAccessTokensOverviewDto,
  PlaceNodeResponse,
  PortfolioHistoryChangeType,
  PortfolioHistoryEntryDto,
  PortfolioOverviewDto,
  ProjectSharesResponseDto,
  ProjectSummaryDto,
  ProjectTeamOptionDto,
  ProjectTeamShareDto,
  ProjectWorkspaceDto,
  ProjectAccessSnapshotDto,
  RelationshipType,
  ResolvedViewLinkDto,
  ResetPasswordPreviewDto,
  SaveInformationFlowViewRequest,
  SaveInformationFlowViewResponseDto,
  SendAiChatMessageRequest,
  SetApplicationPlateauStatusRequest,
  TeamRole,
  TechnologyPortfolioItemDto,
  TenantArchiMateImportResultDto,
  TenantArchiMateWorkspaceMode,
  TenantImportResultDto,
  TenantMissingUsersPolicy,
  TreeItemType,
  TreeReorderedEventDto,
  UpdateActivePlateauRequest,
  UpdateApplicationAssessmentRequest,
  UpdateManualRecommendationRequest,
  UpdatePortfolioConfigRequest,
  UserDto,
  ViewEdgeDto,
  ViewImportElementMatchMode,
  ViewImportResultDto,
  ViewNodeDto,
  ViewStatus,
  ViewType,
} from '@/types/models'

import {
  REFRESH_TOKEN_STORAGE_KEY,
  TOKEN_STORAGE_KEY,
  USER_STORAGE_KEY,
  emitAuthSessionExpired,
  emitAuthSessionRefreshed,
} from '@/services/authSession'
import { isJwtExpired, isJwtExpiringSoon } from '@/utils/jwt'

export class ApiError extends Error {
  status: number
  errors?: ImportErrorDto[]

  constructor(message: string, status: number, errors?: ImportErrorDto[]) {
    super(message)
    this.name = 'ApiError'
    this.status = status
    this.errors = errors
  }
}

export function getStoredToken(): string | null {
  return sessionStorage.getItem(TOKEN_STORAGE_KEY)
}

export function getStoredRefreshToken(): string | null {
  return sessionStorage.getItem(REFRESH_TOKEN_STORAGE_KEY)
}

export type TokenRefreshOutcome = 'valid' | 'refreshed' | 'unauthorized' | 'transient_error'

const SESSION_EXPIRED_MESSAGE = 'Deine Sitzung ist abgelaufen. Bitte melde dich erneut an.'

function isAnonymousAuthPath(path: string): boolean {
  return (
    /^\/auth\/(login|refresh|forgot-password|reset-password)(\/|$|\?)/.test(path) ||
    /^\/invitations\/(inspect|accept)(\/|$|\?)/.test(path)
  )
}

let inFlightRefresh: Promise<'refreshed' | 'unauthorized' | 'transient_error'> | null = null

async function performTokenRefresh(): Promise<'refreshed' | 'unauthorized' | 'transient_error'> {
  const refreshToken = getStoredRefreshToken()
  if (!refreshToken) {
    return 'unauthorized'
  }

  try {
    const response = await fetch('/api/auth/refresh', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken }),
    })

    if (response.ok) {
      const parsed = (await response.json()) as AuthResponse
      if (!parsed?.token || !parsed?.user) {
        return 'transient_error'
      }
      sessionStorage.setItem(TOKEN_STORAGE_KEY, parsed.token)
      sessionStorage.setItem(USER_STORAGE_KEY, JSON.stringify(parsed.user))
      if (parsed.refreshToken) {
        sessionStorage.setItem(REFRESH_TOKEN_STORAGE_KEY, parsed.refreshToken)
      }
      emitAuthSessionRefreshed(parsed)
      return 'refreshed'
    }

    if (response.status === 401 || response.status === 403) {
      sessionStorage.removeItem(TOKEN_STORAGE_KEY)
      sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
      return 'unauthorized'
    }

    return 'transient_error'
  } catch {
    // Network unreachable (e.g. waking from sleep before Wi-Fi reconnects): keep refresh token for next retry.
    return 'transient_error'
  }
}

function tryRefreshStoredToken(): Promise<'refreshed' | 'unauthorized' | 'transient_error'> {
  if (!inFlightRefresh) {
    inFlightRefresh = performTokenRefresh().finally(() => {
      inFlightRefresh = null
    })
  }
  return inFlightRefresh
}

export async function refreshSessionIfNeeded(
  force = false,
  bufferMs = 120_000,
): Promise<TokenRefreshOutcome> {
  const token = getStoredToken()
  if (!token) {
    if (!getStoredRefreshToken()) return 'unauthorized'
  } else if (!force && !isJwtExpiringSoon(token, bufferMs)) {
    return 'valid'
  }

  // If the access token is not yet actually expired and there is no refresh token (legacy tab), keep using it.
  if (token && !force && !isJwtExpired(token, 30_000) && !getStoredRefreshToken()) {
    return 'valid'
  }

  const outcome = await tryRefreshStoredToken()
  if (outcome === 'unauthorized') {
    sessionStorage.removeItem(TOKEN_STORAGE_KEY)
    sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
    emitAuthSessionExpired()
  }
  return outcome
}

async function executeAuthenticatedFetch(
  url: string,
  options: RequestInit,
  baseHeaders: Headers,
  requiresAuth: boolean,
): Promise<Response> {
  const initialToken = getStoredToken()
  const hadSessionCredentials = Boolean(initialToken || getStoredRefreshToken())

  if (requiresAuth && hadSessionCredentials) {
    const needsRefresh =
      !initialToken ||
      (isJwtExpiringSoon(initialToken) && Boolean(getStoredRefreshToken())) ||
      isJwtExpired(initialToken, 60_000)

    if (needsRefresh) {
      const outcome = await tryRefreshStoredToken()
      if (outcome === 'unauthorized') {
        sessionStorage.removeItem(TOKEN_STORAGE_KEY)
        sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
        emitAuthSessionExpired()
        throw new ApiError(SESSION_EXPIRED_MESSAGE, 401)
      }
    }
  }

  const buildHeaders = () => {
    const h = new Headers(baseHeaders)
    const currentToken = getStoredToken()
    if (currentToken) {
      h.set('Authorization', `Bearer ${currentToken}`)
      const tenant = sessionStorage.getItem('ea_active_tenant_id')
      if (tenant) h.set('X-Tenant-Id', tenant)
    }
    return h
  }

  let response = await fetch(url, {
    ...options,
    headers: buildHeaders(),
  })

  if (response.status === 401 && requiresAuth && hadSessionCredentials) {
    const outcome = await tryRefreshStoredToken()
    if (outcome === 'refreshed') {
      response = await fetch(url, {
        ...options,
        headers: buildHeaders(),
      })
    }

    if (outcome === 'unauthorized' || response.status === 401) {
      sessionStorage.removeItem(TOKEN_STORAGE_KEY)
      sessionStorage.removeItem(REFRESH_TOKEN_STORAGE_KEY)
      emitAuthSessionExpired()
      throw new ApiError(SESSION_EXPIRED_MESSAGE, 401)
    }
  }

  return response
}

async function request<T>(
  path: string,
  options: RequestInit = {},
  rawBody?: string,
): Promise<T> {
  const requiresAuth = !isAnonymousAuthPath(path)
  const headers = new Headers(options.headers || {})

  if (rawBody !== undefined) {
    headers.set('Content-Type', 'application/json')
  } else if (options.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json')
  }

  const response = await executeAuthenticatedFetch(
    `/api${path}`,
    {
      ...options,
      body: rawBody !== undefined ? rawBody : options.body,
    },
    headers,
    requiresAuth,
  )

  if (response.status === 204) {
    return undefined as T
  }

  const text = await response.text()
  let parsed: unknown = null
  if (text) {
    try {
      parsed = JSON.parse(text)
    } catch {
      parsed = null
    }
  }

  if (!response.ok) {
    const errObj = parsed as {
      message?: string
      title?: string
      detail?: string
      errors?: ImportErrorDto[] | Record<string, string[]>
    } | null

    const message =
      errObj?.message ||
      errObj?.detail ||
      errObj?.title ||
      (text && text.length < 300 ? text : `Anfrage fehlgeschlagen (HTTP ${response.status})`)

    const importErrors = Array.isArray(errObj?.errors) ? errObj.errors : undefined
    throw new ApiError(message, response.status, importErrors)
  }

  return parsed as T
}

export interface CatalogUsageGroup {
  projectId: string
  name: string
  views: { name: string; shortCode: string }[]
}

export interface CatalogItem extends PublicPortfolio {
  isSourceWorkspace: boolean
  id: string
  category: string
  title: string
  alias: string
  description: string
  publisher: string
  elementType: string
  version: number
  deprecated: boolean
}
export interface PublicationState {
  id: string
  version: number
  category: string
  deprecated: boolean
  current: PublicPortfolio & Pick<CatalogItem, 'title' | 'alias' | 'description'>
  workspaceCount: number
  visibleWorkspaces: { name: string; views: { name: string; shortCode: string }[] }[]
}

export interface BlobExportResponse {
  blob: Blob
  filename: string | null
  skipped: {
    elements: number
    relationships: number
    views: number
  }
}

async function fetchExportBlob(path: string, accept: string): Promise<BlobExportResponse> {
  const headers = new Headers({ Accept: accept })
  const response = await executeAuthenticatedFetch(
    `/api${path}`,
    { method: 'GET' },
    headers,
    true,
  )

  if (!response.ok) {
    const text = await response.text()
    let message = `Export fehlgeschlagen (HTTP ${response.status})`
    if (text) {
      try {
        const parsed = JSON.parse(text) as { message?: string; detail?: string; title?: string }
        message = parsed.message || parsed.detail || parsed.title || message
      } catch {
        if (text.length < 300) message = text
      }
    }
    throw new ApiError(message, response.status)
  }

  const disposition = response.headers.get('Content-Disposition')
  let filename: string | null = null
  if (disposition) {
    const utf8Match = /filename\*=UTF-8''([^;\n]+)/i.exec(disposition)
    if (utf8Match?.[1]) {
      try {
        filename = decodeURIComponent(utf8Match[1].trim().replace(/^"|"$/g, ''))
      } catch {
        filename = utf8Match[1].trim().replace(/^"|"$/g, '')
      }
    } else {
      const plainMatch = /filename="?([^";\n]+)"?/i.exec(disposition)
      if (plainMatch?.[1]) {
        filename = plainMatch[1].trim()
      }
    }
  }

  const parseCount = (headerName: string) => {
    const raw = response.headers.get(headerName)
    if (!raw) return 0
    const parsed = Number.parseInt(raw, 10)
    return Number.isFinite(parsed) && parsed > 0 ? parsed : 0
  }

  const blob = await response.blob()
  return {
    blob,
    filename,
    skipped: {
      elements: parseCount('X-Export-Skipped-Elements'),
      relationships: parseCount('X-Export-Skipped-Relationships'),
      views: parseCount('X-Export-Skipped-Views'),
    },
  }
}

/** Base path of the AI chat: workspace chat in the studio, tenant chat (`null`) on the home page. */
export function aiChatBase(projectId: string | null): string {
  return projectId ? `/projects/${projectId}/ai/chat` : '/me/ai/chat'
}

export const api = {
  catalogReferenceUsage: (projectId: string, referenceId: string, signal: AbortSignal) =>
    request<CatalogUsageGroup[]>(`/projects/${projectId}/catalog-references/${referenceId}/usage`, { signal }),
  catalog: (projectId: string) => request<CatalogItem[]>(`/projects/${projectId}/catalog`),
  publication: (projectId: string, id: string) =>
    request<PublicationState | undefined>(`/projects/${projectId}/elements/${id}/publication`),
  publish: (projectId: string, id: string, payload: PublicPortfolio & Pick<CatalogItem, 'title' | 'alias' | 'description' | 'category'> & { expectedVersion: number }) =>
    request<{ id: string; version: number }>(`/projects/${projectId}/elements/${id}/publications`, { method: 'POST', body: JSON.stringify(payload) }),
  retirePublication: (projectId: string, id: string, withdraw: boolean) =>
    request<void>(`/projects/${projectId}/elements/${id}/publication${withdraw ? '' : '/deprecate'}`, { method: withdraw ? 'DELETE' : 'POST' }),
  adoptReference: (projectId: string, entryId: string, packageId: string) =>
    request<ModelElementDto>(`/projects/${projectId}/catalog-references`, { method: 'POST', body: JSON.stringify({ entryId, packageId }) }),
  placeCatalogReference: (projectId: string, entryId: string, packageId: string, viewId: string, coords: { x: number; y: number }) =>
    request<{ element: ModelElementDto; node: ViewNodeDto }>(`/projects/${projectId}/catalog-references`, { method: 'POST', body: JSON.stringify({ entryId, packageId, viewId, ...coords }) }),
  releaseReference: (projectId: string, id: string) =>
    request<void>(`/projects/${projectId}/catalog-references/${id}`, { method: 'DELETE' }),
  getTenantSummary: (tenantId: string) =>
    request<AdminTenantSummaryDto>(`/tenants/${encodeURIComponent(tenantId)}/summary`),
  tenantMembers: (tenantId: string) =>
    request<TenantMemberDto[]>(`/tenants/${encodeURIComponent(tenantId)}/members`),
  removeTenantMember: (tenantId: string, userId: string) =>
    request<void>(`/tenants/${encodeURIComponent(tenantId)}/members/${encodeURIComponent(userId)}`, {
      method: 'DELETE',
    }),
  listAllTenants: () => request<AdminTenantSummaryDto[]>('/admin/tenants'),
  updateTenant: (id: string, changes: { name?: string; isActive?: boolean }) =>
    request<void>(`/admin/tenants/${encodeURIComponent(id)}`, { method: 'PATCH', body: JSON.stringify(changes) }),
  deleteTenant: (id: string) => request<void>(`/admin/tenants/${encodeURIComponent(id)}`, { method: 'DELETE' }),
  importTenant: (
    rawJson: string,
    options?: { missingUsersPolicy?: TenantMissingUsersPolicy; targetTenantName?: string | null },
  ) => {
    const params = new URLSearchParams()
    if (options?.missingUsersPolicy) params.set('missingUsersPolicy', options.missingUsersPolicy)
    const trimmedName = options?.targetTenantName?.trim()
    if (trimmedName) params.set('targetTenantName', trimmedName)
    const query = params.toString()
    return request<TenantImportResultDto>(
      `/admin/tenants/import${query ? `?${query}` : ''}`,
      { method: 'POST' },
      rawJson,
    )
  },
  exportTenant: (tenantId: string): Promise<BlobExportResponse> =>
    fetchExportBlob(`/tenants/${encodeURIComponent(tenantId)}/export`, 'application/json'),
  exportTenantArchiMate: (tenantId: string) =>
    fetchExportBlob(`/tenants/${encodeURIComponent(tenantId)}/export/archimate`, 'application/xml'),
  importTenantArchiMate: (
    tenantId: string,
    rawXml: string,
    options: {
      teamId: string
      workspaceMode?: TenantArchiMateWorkspaceMode
      strict?: boolean
      dryRun?: boolean
    },
  ): Promise<TenantArchiMateImportResultDto> => {
    const params = new URLSearchParams({ teamId: options.teamId })
    if (options.workspaceMode) params.set('workspaceMode', options.workspaceMode)
    if (options.strict !== undefined) params.set('strict', String(options.strict))
    if (options.dryRun !== undefined) params.set('dryRun', String(options.dryRun))
    return request<TenantArchiMateImportResultDto>(
      `/tenants/${encodeURIComponent(tenantId)}/import/archimate?${params.toString()}`,
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/xml; charset=utf-8' },
        body: rawXml,
      },
    )
  },
  createTenant: (name: string, administratorUserId: string) =>
    request<{ id: string; name: string }>('/tenants', { method: 'POST', body: JSON.stringify({ name, administratorUserId }) }),
  setTenantAdmin: (tenantId: string, userId: string, isTenantAdmin: boolean) =>
    request<void>(`/tenants/${encodeURIComponent(tenantId)}/administrators/${encodeURIComponent(userId)}`, {
      method: 'PUT',
      body: JSON.stringify({ isTenantAdmin }),
    }),
  getTenants: () => request<{ id: string; name: string; teamIds: string[]; isTenantAdmin: boolean }[]>('/tenants'),
  // Auth
  login(email: string, password: string): Promise<AuthResponse> {
    return request<AuthResponse>('/auth/login', {
      method: 'POST',
      body: JSON.stringify({ email, password }),
    })
  },

  refresh(refreshToken: string): Promise<AuthResponse> {
    return request<AuthResponse>('/auth/refresh', {
      method: 'POST',
      body: JSON.stringify({ refreshToken }),
    })
  },

  async logout(accessToken?: string | null, refreshToken?: string | null): Promise<void> {
    const headers = new Headers({ 'Content-Type': 'application/json' })
    if (accessToken) {
      headers.set('Authorization', `Bearer ${accessToken}`)
    }
    await fetch('/api/auth/logout', {
      method: 'POST',
      headers,
      body: JSON.stringify({ refreshToken: refreshToken || null }),
    })
  },

  refreshSessionIfNeeded,

  getMe(): Promise<UserDto> {
    return request<UserDto>('/auth/me')
  },

  updateMyPreferences(preferences: { aiAudience: AiAudience }): Promise<UserDto> {
    return request<UserDto>('/auth/preferences', {
      method: 'PUT',
      body: JSON.stringify(preferences),
    })
  },

  createHubTicket(): Promise<{ ticket: string; expiresAtUtc: string }> {
    return request<{ ticket: string; expiresAtUtc: string }>('/auth/hub-ticket', {
      method: 'POST',
    })
  },

  forgotPassword(email: string): Promise<{ message: string }> {
    return request<{ message: string }>('/auth/forgot-password', {
      method: 'POST',
      body: JSON.stringify({ email }),
    })
  },

  inspectResetPasswordToken(token: string): Promise<ResetPasswordPreviewDto> {
    return request<ResetPasswordPreviewDto>('/auth/reset-password/inspect', {
      method: 'POST',
      body: JSON.stringify({ token }),
    })
  },

  resetPassword(token: string, newPassword: string): Promise<{ message: string }> {
    return request<{ message: string }>('/auth/reset-password', {
      method: 'POST',
      body: JSON.stringify({ token, newPassword }),
    })
  },

  // Invitations (public accept flow)
  inspectInvitation(token: string): Promise<InvitationPreviewDto> {
    return request<InvitationPreviewDto>('/invitations/inspect', {
      method: 'POST',
      body: JSON.stringify({ token }),
    })
  },

  acceptInvitation(payload: {
    token: string
    displayName?: string
    password?: string
  }): Promise<AuthResponse> {
    return request<AuthResponse>('/invitations/accept', {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  // Tenant Administration (explicit tenantId, REQ-IA-09 AD-13)
  getTenantTeams(tenantId: string): Promise<AdminTeamDto[]> {
    return request<AdminTeamDto[]>(`/tenants/${encodeURIComponent(tenantId)}/teams`)
  },

  createTenantTeam(tenantId: string, payload: { name: string; description?: string }): Promise<AdminTeamDto> {
    return request<AdminTeamDto>(`/tenants/${encodeURIComponent(tenantId)}/teams`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateTenantTeam(
    tenantId: string,
    teamId: string,
    payload: { name?: string; description?: string },
  ): Promise<AdminTeamDto> {
    return request<AdminTeamDto>(`/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  deleteTenantTeam(tenantId: string, teamId: string): Promise<void> {
    return request<void>(`/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}`, {
      method: 'DELETE',
    })
  },

  getTenantTeamMembers(tenantId: string, teamId: string): Promise<AdminTeamMemberDto[]> {
    return request<AdminTeamMemberDto[]>(
      `/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}/members`,
    )
  },

  upsertTenantTeamMember(
    tenantId: string,
    teamId: string,
    userId: string,
    role: TeamRole,
  ): Promise<AdminTeamMemberDto> {
    return request<AdminTeamMemberDto>(
      `/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}/members/${encodeURIComponent(userId)}`,
      {
        method: 'PUT',
        body: JSON.stringify({ role }),
      },
    )
  },

  removeTenantTeamMember(tenantId: string, teamId: string, userId: string): Promise<void> {
    return request<void>(
      `/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}/members/${encodeURIComponent(userId)}`,
      { method: 'DELETE' },
    )
  },

  getTenantTeamInvitations(tenantId: string, teamId: string): Promise<AdminInvitationDto[]> {
    return request<AdminInvitationDto[]>(
      `/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}/invitations`,
    )
  },

  createTenantTeamInvitation(
    tenantId: string,
    teamId: string,
    payload: { email: string; role: TeamRole; expiresInDays?: number },
  ): Promise<AdminInvitationDto> {
    return request<AdminInvitationDto>(
      `/tenants/${encodeURIComponent(tenantId)}/teams/${encodeURIComponent(teamId)}/invitations`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  revokeTenantInvitation(tenantId: string, invitationId: string): Promise<void> {
    return request<void>(`/tenants/${encodeURIComponent(tenantId)}/invitations/${encodeURIComponent(invitationId)}`, {
      method: 'DELETE',
    })
  },

  adminGetUsers(): Promise<AdminUserDto[]> {
    return request<AdminUserDto[]>('/admin/users')
  },

  adminCreateUser(payload: {
    email: string
    displayName: string
    password: string
    isSuperAdmin?: boolean
    initialTeamId?: string | null
    initialTeamRole?: TeamRole | null
  }): Promise<AdminUserDto> {
    return request<AdminUserDto>('/admin/users', {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  adminUpdateUser(
    userId: string,
    payload: {
      displayName?: string
      isSuperAdmin?: boolean
      isActive?: boolean
      newPassword?: string
    },
  ): Promise<AdminUserDto> {
    return request<AdminUserDto>(`/admin/users/${userId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  adminSendPasswordReset(userId: string): Promise<{ message: string }> {
    return request<{ message: string }>(`/admin/users/${userId}/send-password-reset`, {
      method: 'POST',
    })
  },

  // Super Admin AI Multi-Provider Configuration
  adminGetAiProviders(): Promise<AdminAiProviderConfigDto[]> {
    return request<AdminAiProviderConfigDto[]>('/admin/ai/providers')
  },

  adminUpsertAiProvider(
    provider: AiProviderId,
    payload: { apiKey?: string; isEnabled?: boolean },
  ): Promise<AdminAiProviderConfigDto> {
    return request<AdminAiProviderConfigDto>(`/admin/ai/providers/${encodeURIComponent(provider)}`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    })
  },

  adminRefreshAiProviderModels(provider: AiProviderId): Promise<AdminAiProviderConfigDto> {
    return request<AdminAiProviderConfigDto>(
      `/admin/ai/providers/${encodeURIComponent(provider)}/refresh-models`,
      { method: 'POST' },
    )
  },

  adminUpdateAiProviderModels(
    provider: AiProviderId,
    models: Array<{ modelId: string; displayName?: string; supportsThinking?: boolean }>,
  ): Promise<AdminAiProviderConfigDto> {
    return request<AdminAiProviderConfigDto>(
      `/admin/ai/providers/${encodeURIComponent(provider)}/models`,
      {
        method: 'PUT',
        body: JSON.stringify({ models }),
      },
    )
  },

  adminSetDefaultAiModel(
    provider: string,
    modelId: string,
  ): Promise<{ provider: string; modelId: string }> {
    return request<{ provider: string; modelId: string }>('/admin/ai/default-model', {
      method: 'PUT',
      body: JSON.stringify({ provider, modelId }),
    })
  },

  adminDeleteAiProvider(provider: AiProviderId): Promise<void> {
    return request<void>(`/admin/ai/providers/${encodeURIComponent(provider)}`, {
      method: 'DELETE',
    })
  },

  // Projects
  getProjects(teamId?: string | null): Promise<ProjectSummaryDto[]> {
    const query = teamId ? `?teamId=${encodeURIComponent(teamId)}` : ''
    return request<ProjectSummaryDto[]>(`/projects${query}`)
  },

  createProject(payload: {
    name: string
    description?: string
    teamId?: string
  }): Promise<ProjectSummaryDto> {
    return request<ProjectSummaryDto>('/projects', {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateProject(
    projectId: string,
    payload: {
      name?: string
      description?: string
      defaultViewId?: string | null
    },
  ): Promise<ProjectSummaryDto> {
    return request<ProjectSummaryDto>(`/projects/${projectId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  deleteProject(projectId: string): Promise<void> {
    return request<void>(`/projects/${projectId}`, { method: 'DELETE' })
  },

  getWorkspace(projectId: string): Promise<ProjectWorkspaceDto> {
    return request<ProjectWorkspaceDto>(`/projects/${projectId}/workspace`)
  },

  // Inbox (global bar)
  getInboxSummary(): Promise<InboxSummaryDto> {
    return request<InboxSummaryDto>('/me/inbox/summary')
  },

  getInboxPage(
    tenantId: string,
    kind: 'notifications' | 'tasks',
    cursor?: string | null,
  ): Promise<InboxPageDto> {
    const params = new URLSearchParams({ tenantId, kind })
    if (cursor) params.set('cursor', cursor)
    return request<InboxPageDto>(`/me/inbox?${params.toString()}`)
  },

  markInboxItemRead(id: string): Promise<void> {
    return request<void>(`/me/inbox/${encodeURIComponent(id)}/read`, { method: 'POST' })
  },

  markAllInboxRead(tenantId: string): Promise<void> {
    return request<void>(`/me/inbox/read-all?tenantId=${encodeURIComponent(tenantId)}`, { method: 'POST' })
  },

  getProjectAccess(projectId: string): Promise<ProjectAccessSnapshotDto> {
    return request<ProjectAccessSnapshotDto>(`/projects/${projectId}/access`)
  },

  // Model Roots
  createModelRoot(
    projectId: string,
    payload: { name: string; notation: ModelNotation },
  ): Promise<ModelRootDto> {
    return request<ModelRootDto>(`/projects/${projectId}/model-roots`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  deleteModelRoot(projectId: string, modelRootId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/model-roots/${modelRootId}`, {
      method: 'DELETE',
    })
  },

  // Project Team Shares
  getProjectShares(projectId: string): Promise<ProjectSharesResponseDto> {
    return request<ProjectSharesResponseDto>(`/projects/${projectId}/shares`)
  },

  getAvailableTeamsForProject(projectId: string): Promise<ProjectTeamOptionDto[]> {
    return request<ProjectTeamOptionDto[]>(`/projects/${projectId}/shares/available-teams`)
  },

  upsertProjectShare(
    projectId: string,
    teamId: string,
    role: TeamRole,
  ): Promise<ProjectTeamShareDto> {
    return request<ProjectTeamShareDto>(`/projects/${projectId}/shares/${teamId}`, {
      method: 'PUT',
      body: JSON.stringify({ role }),
    })
  },

  removeProjectShare(projectId: string, teamId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/shares/${teamId}`, {
      method: 'DELETE',
    })
  },

  // Packages
  createPackage(
    projectId: string,
    payload: {
      modelRootId: string
      parentPackageId?: string | null
      name: string
      description?: string
      ownerTeamId?: string | null
    },
  ): Promise<PackageDto> {
    return request<PackageDto>(`/projects/${projectId}/packages`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updatePackage(
    projectId: string,
    packageId: string,
    payload: {
      name?: string
      description?: string
      parentPackageId?: string | null
      ownerTeamId?: string | null
    },
  ): Promise<PackageDto> {
    return request<PackageDto>(`/projects/${projectId}/packages/${packageId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  deletePackage(projectId: string, packageId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/packages/${packageId}`, {
      method: 'DELETE',
    })
  },

  // Elements
  createElement(
    projectId: string,
    payload: {
      packageId: string
      elementType: ElementType
      title: string
      alias?: string
      description?: string
      notes?: string
      externalUrl?: string | null
      tags?: ElementTagDto[]
      stereotype?: string | null
      attributes?: string[]
      operations?: string[]
      bpmnEventDefinition?: BpmnEventDefinition | null
      bpmnIsInterrupting?: boolean | null
      bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
      bpmnIsForCompensation?: boolean | null
      bpmnIsAdHoc?: boolean | null
      bpmnIsExpanded?: boolean | null
      bpmnIsCollection?: boolean | null
      bpmnDataState?: string | null
      ownerUserId?: string | null
    },
  ): Promise<ModelElementDto> {
    return request<ModelElementDto>(`/projects/${projectId}/elements`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateElement(
    projectId: string,
    elementId: string,
    payload: {
      title?: string
      alias?: string
      description?: string
      notes?: string
      /** Explicit null clears the external link. */
      externalUrl?: string | null
      packageId?: string
      elementType?: ElementType
      tags?: ElementTagDto[]
      stereotype?: string | null
      attributes?: string[]
      operations?: string[]
      bpmnEventDefinition?: BpmnEventDefinition | null
      bpmnIsInterrupting?: boolean | null
      bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
      bpmnIsForCompensation?: boolean | null
      bpmnIsAdHoc?: boolean | null
      bpmnIsExpanded?: boolean | null
      bpmnIsCollection?: boolean | null
      bpmnDataState?: string | null
      /** Explicit null clears the owner. */
      ownerUserId?: string | null
    },
  ): Promise<ModelElementDto> {
    return request<ModelElementDto>(`/projects/${projectId}/elements/${elementId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  deleteElement(projectId: string, elementId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/elements/${elementId}`, {
      method: 'DELETE',
    })
  },

  // Relationships
  createRelationship(
    projectId: string,
    payload: {
      sourceElementId?: string
      targetElementId?: string
      sourceRelationshipId?: string
      sourceEdgeId?: string
      targetRelationshipId?: string
      targetEdgeId?: string
      relationshipType: RelationshipType
      name?: string
      description?: string
      viewId?: string
      sourceNodeId?: string
      targetNodeId?: string
      sourceHandle?: EdgeHandleId | null
      targetHandle?: EdgeHandleId | null
      waypoints?: EdgeWaypointDto[]
      accessType?: AccessType | null
      influenceModifier?: string | null
      isDirected?: boolean | null
      sourceMultiplicity?: string | null
      targetMultiplicity?: string | null
      sourceRole?: string | null
      targetRole?: string | null
      stereotype?: string | null
      isDefaultFlow?: boolean | null
      conditionExpression?: string | null
      crudFlags?: string | null
      isSystemOfRecord?: boolean | null
      exchangedObjectIds?: string[] | null
    },
  ): Promise<CreateRelationshipResponse> {
    return request<CreateRelationshipResponse>(`/projects/${projectId}/relationships`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateRelationship(
    projectId: string,
    relationshipId: string,
    payload: {
      relationshipType?: RelationshipType
      name?: string
      description?: string
      accessType?: AccessType | null
      influenceModifier?: string | null
      isDirected?: boolean | null
      sourceMultiplicity?: string | null
      targetMultiplicity?: string | null
      sourceRole?: string | null
      targetRole?: string | null
      stereotype?: string | null
      isDefaultFlow?: boolean | null
      conditionExpression?: string | null
      crudFlags?: string | null
      isSystemOfRecord?: boolean | null
      exchangedObjectIds?: string[] | null
    },
  ): Promise<ModelRelationshipDto> {
    return request<ModelRelationshipDto>(
      `/projects/${projectId}/relationships/${relationshipId}`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  deleteRelationship(projectId: string, relationshipId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/relationships/${relationshipId}`, {
      method: 'DELETE',
    })
  },

  // Views
  resolveViewLink(shortCode: string): Promise<ResolvedViewLinkDto> {
    return request<ResolvedViewLinkDto>(`/views/by-code/${encodeURIComponent(shortCode.trim())}`)
  },

  listWorkspaceViewpoints(projectId: string): Promise<ViewpointDto[]> {
    return request(`/projects/${projectId}/viewpoints`)
  },

  listTenantViewpoints(tenantId: string): Promise<ViewpointDto[]> {
    return request(`/tenants/${tenantId}/viewpoints`)
  },

  saveViewpoint(tenantId: string, payload: SaveViewpoint, id?: string): Promise<ViewpointDto> {
    return request(`/tenants/${tenantId}/viewpoints${id ? `/${id}` : ''}`, {
      method: id ? 'PATCH' : 'POST',
      body: JSON.stringify(payload),
    })
  },

  deleteViewpoint(tenantId: string, id: string): Promise<void> {
    return request(`/tenants/${tenantId}/viewpoints/${id}`, { method: 'DELETE' })
  },

  createView(
    projectId: string,
    payload: {
      packageId: string
      name: string
      viewType: ViewType
      description?: string
      status?: ViewStatus
      ownerUserId?: string | null
      viewpointId?: string | null
    },
  ): Promise<DiagramViewDto> {
    return request<DiagramViewDto>(`/projects/${projectId}/views`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateView(
    projectId: string,
    viewId: string,
    payload: {
      name?: string
      description?: string
      packageId?: string
      sortOrder?: number
      status?: ViewStatus
      isLocked?: boolean
      /** Explicit null clears the owner. */
      ownerUserId?: string | null
      viewpointId?: string | null
    },
  ): Promise<DiagramViewDto> {
    return request<DiagramViewDto>(`/projects/${projectId}/views/${viewId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  duplicateView(
    projectId: string,
    viewId: string,
    payload?: { name?: string; packageId?: string },
  ): Promise<DiagramViewDto> {
    return request<DiagramViewDto>(`/projects/${projectId}/views/${viewId}/duplicate`, {
      method: 'POST',
      body: JSON.stringify(payload ?? {}),
    })
  },

  reorderTreeItems(
    projectId: string,
    payload: {
      itemType: TreeItemType
      orderedIds: string[]
      targetPackageId?: string | null
      targetModelRootId?: string | null
    },
  ): Promise<TreeReorderedEventDto> {
    return request<TreeReorderedEventDto>(`/projects/${projectId}/tree/reorder`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  deleteView(projectId: string, viewId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/views/${viewId}`, {
      method: 'DELETE',
    })
  },

  // View Nodes & Edges
  createElementInView(
    projectId: string,
    viewId: string,
    payload: {
      packageId: string
      elementType: ElementType
      title: string
      alias?: string
      description?: string
      notes?: string
      externalUrl?: string | null
      tags?: ElementTagDto[]
      stereotype?: string | null
      attributes?: string[]
      operations?: string[]
      bpmnEventDefinition?: BpmnEventDefinition | null
      bpmnIsInterrupting?: boolean | null
      bpmnLoopCharacteristic?: BpmnLoopCharacteristic | null
      bpmnIsForCompensation?: boolean | null
      bpmnIsAdHoc?: boolean | null
      bpmnIsExpanded?: boolean | null
      bpmnIsCollection?: boolean | null
      bpmnDataState?: string | null
      parentNodeId?: string | null
      x: number
      y: number
      width?: number
      height?: number
    },
  ): Promise<CreateElementAndNodeResponse> {
    return request<CreateElementAndNodeResponse>(
      `/projects/${projectId}/views/${viewId}/nodes/create-element`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  placeElementInView(
    projectId: string,
    viewId: string,
    payload: {
      id?: string
      elementId: string
      parentNodeId?: string | null
      x: number
      y: number
      width?: number
      height?: number
      autoConnectExistingRelationships?: boolean
    },
  ): Promise<PlaceNodeResponse> {
    return request<PlaceNodeResponse>(`/projects/${projectId}/views/${viewId}/nodes`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  moveViewNode(
    projectId: string,
    viewId: string,
    nodeId: string,
    payload: {
      x: number
      y: number
      width?: number
      height?: number
      parentNodeId?: string | null
    },
  ): Promise<ViewNodeDto> {
    return request<ViewNodeDto>(
      `/projects/${projectId}/views/${viewId}/nodes/${nodeId}/position`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  removeViewNode(projectId: string, viewId: string, nodeId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/views/${viewId}/nodes/${nodeId}`, {
      method: 'DELETE',
    })
  },

  createViewEdge(
    projectId: string,
    viewId: string,
    payload: {
      id?: string
      relationshipId: string
      sourceNodeId?: string | null
      sourceEdgeId?: string | null
      targetNodeId?: string | null
      targetEdgeId?: string | null
      sourceHandle?: EdgeHandleId | null
      targetHandle?: EdgeHandleId | null
      waypoints?: EdgeWaypointDto[]
    },
  ): Promise<ViewEdgeDto> {
    return request<ViewEdgeDto>(`/projects/${projectId}/views/${viewId}/edges`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateViewEdge(
    projectId: string,
    viewId: string,
    edgeId: string,
    payload: {
      sourceHandle?: EdgeHandleId | null
      targetHandle?: EdgeHandleId | null
      waypoints?: EdgeWaypointDto[] | null
    },
  ): Promise<ViewEdgeDto> {
    return request<ViewEdgeDto>(`/projects/${projectId}/views/${viewId}/edges/${edgeId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  removeViewEdge(projectId: string, viewId: string, edgeId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/views/${viewId}/edges/${edgeId}`, {
      method: 'DELETE',
    })
  },

  // JSON Import & Export
  importProjectJson(projectId: string, rawJson: string): Promise<ImportResultDto> {
    return request<ImportResultDto>(
      `/projects/${projectId}/import`,
      { method: 'POST' },
      rawJson,
    )
  },

  createProjectFromJson(payload: {
    name: string
    description?: string | null
    teamId: string
    model: unknown
  }): Promise<CreateProjectFromImportResultDto> {
    return request<CreateProjectFromImportResultDto>('/projects/import', {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  exportProjectJson(projectId: string): Promise<BlobExportResponse> {
    return fetchExportBlob(`/projects/${projectId}/export`, 'application/json')
  },

  exportViewJson(projectId: string, viewId: string): Promise<BlobExportResponse> {
    return fetchExportBlob(`/projects/${projectId}/views/${viewId}/export`, 'application/json')
  },

  importViewJson(
    projectId: string,
    options: {
      targetPackageId: string
      viewName?: string | null
      elementMatchMode?: ViewImportElementMatchMode
    },
    rawJson: string,
  ): Promise<ViewImportResultDto> {
    const params = new URLSearchParams({ targetPackageId: options.targetPackageId })
    const trimmedViewName = options.viewName?.trim()
    if (trimmedViewName) params.set('viewName', trimmedViewName)
    if (options.elementMatchMode) params.set('elementMatchMode', options.elementMatchMode)
    return request<ViewImportResultDto>(
      `/projects/${projectId}/views/import?${params.toString()}`,
      { method: 'POST' },
      rawJson,
    )
  },

  exportProjectArchiMate(projectId: string): Promise<BlobExportResponse> {
    return fetchExportBlob(`/projects/${projectId}/export/archimate`, 'application/xml')
  },

  exportViewArchiMate(projectId: string, viewId: string): Promise<BlobExportResponse> {
    return fetchExportBlob(`/projects/${projectId}/views/${viewId}/export/archimate`, 'application/xml')
  },

  importProjectArchiMate(
    projectId: string,
    rawXml: string,
    options?: {
      mode?: ArchiMateImportMode
      conflictPolicy?: ArchiMateConflictPolicy
      strict?: boolean
      dryRun?: boolean
    },
  ): Promise<ArchiMateImportResultDto> {
    const params = new URLSearchParams()
    if (options?.mode) params.set('mode', options.mode)
    if (options?.conflictPolicy) params.set('conflictPolicy', options.conflictPolicy)
    if (options?.strict !== undefined) params.set('strict', String(options.strict))
    if (options?.dryRun !== undefined) params.set('dryRun', String(options.dryRun))
    const query = params.toString()
    return request<ArchiMateImportResultDto>(
      `/projects/${projectId}/import/archimate${query ? `?${query}` : ''}`,
      {
        method: 'POST',
        headers: { 'Content-Type': 'application/xml; charset=utf-8' },
        body: rawXml,
      },
    )
  },

  // AI Text-to-Diagram
  getAiStatus(): Promise<AiStatusResponse> {
    return request<AiStatusResponse>('/ai/status')
  },

  generateAiDiagram(
    projectId: string,
    payload: GenerateAiDiagramRequest,
  ): Promise<AiDiagramDraftResponse> {
    return request<AiDiagramDraftResponse>(`/projects/${projectId}/ai/generate-diagram`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  startAiDiagramJob(
    projectId: string,
    payload: GenerateAiDiagramRequest,
  ): Promise<AiDiagramJobStatusResponse> {
    return request<AiDiagramJobStatusResponse>(`/projects/${projectId}/ai/generate-diagram/jobs`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  getAiDiagramJob(
    projectId: string,
    jobId: string,
  ): Promise<AiDiagramJobStatusResponse> {
    return request<AiDiagramJobStatusResponse>(
      `/projects/${projectId}/ai/generate-diagram/jobs/${jobId}`,
    )
  },

  cancelAiDiagramJob(projectId: string, jobId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/ai/generate-diagram/jobs/${jobId}`, {
      method: 'DELETE',
    })
  },

  startAiLayoutJob(
    projectId: string,
    payload: OptimizeAiLayoutRequest,
  ): Promise<AiLayoutJobStatusResponse> {
    return request<AiLayoutJobStatusResponse>(`/projects/${projectId}/ai/optimize-layout/jobs`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  getAiLayoutJob(projectId: string, jobId: string): Promise<AiLayoutJobStatusResponse> {
    return request<AiLayoutJobStatusResponse>(
      `/projects/${projectId}/ai/optimize-layout/jobs/${jobId}`,
    )
  },

  cancelAiLayoutJob(projectId: string, jobId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/ai/optimize-layout/jobs/${jobId}`, {
      method: 'DELETE',
    })
  },

  batchUpdateViewLayout(
    projectId: string,
    viewId: string,
    payload: BatchUpdateViewLayoutRequest,
  ): Promise<DiagramViewDto> {
    return request<DiagramViewDto>(`/projects/${projectId}/views/${viewId}/layout`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    })
  },

  applyAiDiagram(
    projectId: string,
    payload: ApplyAiDiagramRequest,
  ): Promise<ApplyAiDiagramResponse> {
    return request<ApplyAiDiagramResponse>(`/projects/${projectId}/ai/apply-diagram`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  // Comments
  getMentionableUsers(projectId: string): Promise<MentionableUserDto[]> {
    return request<MentionableUserDto[]>(`/projects/${projectId}/comments/mentionable-users`)
  },

  getComments(
    projectId: string,
    params?: { targetType?: CommentTargetType; targetId?: string; includeResolved?: boolean },
  ): Promise<CommentDto[]> {
    const sp = new URLSearchParams()
    if (params?.targetType) sp.set('targetType', params.targetType)
    if (params?.targetId) sp.set('targetId', params.targetId)
    if (params?.includeResolved !== undefined) sp.set('includeResolved', String(params.includeResolved))
    const q = sp.toString()
    return request<CommentDto[]>(`/projects/${projectId}/comments${q ? `?${q}` : ''}`)
  },

  createComment(
    projectId: string,
    payload: {
      targetType: CommentTargetType
      targetId: string
      body: string
      parentCommentId?: string | null
      mentionedUserIds?: string[]
    },
  ): Promise<CommentDto> {
    return request<CommentDto>(`/projects/${projectId}/comments`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  updateComment(
    projectId: string,
    commentId: string,
    payload: { body: string; mentionedUserIds?: string[] },
  ): Promise<CommentDto> {
    return request<CommentDto>(`/projects/${projectId}/comments/${commentId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  resolveComment(
    projectId: string,
    commentId: string,
    isResolved: boolean,
  ): Promise<CommentDto> {
    return request<CommentDto>(`/projects/${projectId}/comments/${commentId}/resolve`, {
      method: 'PATCH',
      body: JSON.stringify({ isResolved }),
    })
  },

  deleteComment(projectId: string, commentId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/comments/${commentId}`, {
      method: 'DELETE',
    })
  },

  // AI Model Chat ("Talk with your Model"). `projectId = null` addresses the tenant chat on the home page.
  getAiChatThreads(projectId: string | null): Promise<AiChatThreadSummaryDto[]> {
    return request<AiChatThreadSummaryDto[]>(`${aiChatBase(projectId)}/threads`)
  },

  createAiChatThread(
    projectId: string | null,
    payload?: {
      title?: string
      allowMutations?: boolean
      preferredProvider?: string | null
      preferredModelId?: string | null
      reasoningEffort?: AiReasoningEffort | null
      aiAudience?: AiAudience | null
    },
  ): Promise<AiChatThreadDetailDto> {
    return request<AiChatThreadDetailDto>(`${aiChatBase(projectId)}/threads`, {
      method: 'POST',
      body: JSON.stringify(payload ?? {}),
    })
  },

  getAiChatThread(projectId: string | null, threadId: string): Promise<AiChatThreadDetailDto> {
    return request<AiChatThreadDetailDto>(`${aiChatBase(projectId)}/threads/${threadId}`)
  },

  updateAiChatThread(
    projectId: string | null,
    threadId: string,
    payload: {
      title?: string
      allowMutations?: boolean
      preferredProvider?: string | null
      preferredModelId?: string | null
      reasoningEffort?: AiReasoningEffort | null
      /** Empty string clears the override (back to the personal default). */
      aiAudience?: AiAudience | ''
    },
  ): Promise<AiChatThreadSummaryDto> {
    return request<AiChatThreadSummaryDto>(`${aiChatBase(projectId)}/threads/${threadId}`, {
      method: 'PATCH',
      body: JSON.stringify(payload),
    })
  },

  deleteAiChatThread(projectId: string | null, threadId: string): Promise<void> {
    return request<void>(`${aiChatBase(projectId)}/threads/${threadId}`, {
      method: 'DELETE',
    })
  },

  sendAiChatMessage(
    projectId: string | null,
    threadId: string,
    payload: SendAiChatMessageRequest,
  ): Promise<AiChatJobStatusResponse> {
    return request<AiChatJobStatusResponse>(`${aiChatBase(projectId)}/threads/${threadId}/messages`, {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  getAiChatJob(projectId: string | null, jobId: string): Promise<AiChatJobStatusResponse> {
    return request<AiChatJobStatusResponse>(`${aiChatBase(projectId)}/jobs/${jobId}`)
  },

  cancelAiChatJob(projectId: string | null, jobId: string): Promise<void> {
    return request<void>(`${aiChatBase(projectId)}/jobs/${jobId}`, {
      method: 'DELETE',
    })
  },

  // MCP Personal Access Tokens (User Self-Service)
  getMcpTokens(): Promise<PersonalAccessTokensOverviewDto> {
    return request<PersonalAccessTokensOverviewDto>('/mcp/tokens')
  },

  createMcpToken(
    payload: CreatePersonalAccessTokenRequest,
  ): Promise<CreatePersonalAccessTokenResponse> {
    return request<CreatePersonalAccessTokenResponse>('/mcp/tokens', {
      method: 'POST',
      body: JSON.stringify(payload),
    })
  },

  revokeMcpToken(tokenId: string): Promise<void> {
    return request<void>(`/mcp/tokens/${tokenId}`, {
      method: 'DELETE',
    })
  },

  // MCP Personal Access Tokens (SuperAdmin)
  adminGetMcpTokens(userId?: string): Promise<AdminPersonalAccessTokenDto[]> {
    const query = userId ? `?userId=${encodeURIComponent(userId)}` : ''
    return request<AdminPersonalAccessTokenDto[]>(`/admin/mcp-tokens${query}`)
  },

  adminRevokeMcpToken(tokenId: string): Promise<void> {
    return request<void>(`/admin/mcp-tokens/${tokenId}`, {
      method: 'DELETE',
    })
  },

  // Ephemeral Passwordless Read-Only View Export Snapshot
  async getMcpViewExportSnapshot(exportToken: string): Promise<McpViewExportSnapshotDto> {
    const response = await fetch('/api/mcp/view-exports/snapshot', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        Accept: 'application/json',
      },
      body: JSON.stringify({ token: exportToken }),
    })
    const text = await response.text()
    let parsed: unknown = null
    if (text) {
      try {
        parsed = JSON.parse(text)
      } catch {
        parsed = null
      }
    }
    if (!response.ok) {
      const errObj = parsed as { message?: string } | null
      throw new ApiError(
        errObj?.message || `Export-Link ist ungültig oder abgelaufen (HTTP ${response.status}).`,
        response.status,
      )
    }
    return parsed as McpViewExportSnapshotDto
  },

  // Applikationsportfolio-Bewertung
  getPortfolioOverview(projectId: string): Promise<PortfolioOverviewDto> {
    return request<PortfolioOverviewDto>(`/projects/${projectId}/portfolio`)
  },

  updatePortfolioConfig(
    projectId: string,
    payload: UpdatePortfolioConfigRequest,
  ): Promise<PortfolioOverviewDto> {
    return request<PortfolioOverviewDto>(`/projects/${projectId}/portfolio/config`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    })
  },

  updateApplicationAssessment(
    projectId: string,
    elementId: string,
    payload: UpdateApplicationAssessmentRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/assessment`,
      {
        method: 'PUT',
        body: JSON.stringify(payload),
      },
    )
  },

  updateApplicationManualRecommendation(
    projectId: string,
    elementId: string,
    payload: UpdateManualRecommendationRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/recommendation`,
      {
        method: 'PUT',
        body: JSON.stringify(payload),
      },
    )
  },

  patchApplicationPortfolioMetadata(
    projectId: string,
    elementId: string,
    payload: PatchPortfolioMetadataRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/metadata`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  updatePortfolioActivePlateau(
    projectId: string,
    payload: UpdateActivePlateauRequest,
  ): Promise<PortfolioOverviewDto> {
    return request<PortfolioOverviewDto>(`/projects/${projectId}/portfolio/active-plateau`, {
      method: 'PUT',
      body: JSON.stringify(payload),
    })
  },

  setApplicationPlateauStatus(
    projectId: string,
    elementId: string,
    plateauElementId: string,
    payload: SetApplicationPlateauStatusRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/plateaus/${plateauElementId}`,
      {
        method: 'PUT',
        body: JSON.stringify(payload),
      },
    )
  },

  createApplicationException(
    projectId: string,
    elementId: string,
    payload: CreateApplicationExceptionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/exceptions`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  patchApplicationException(
    projectId: string,
    elementId: string,
    exceptionId: string,
    payload: PatchApplicationExceptionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/exceptions/${exceptionId}`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  closeApplicationException(
    projectId: string,
    elementId: string,
    exceptionId: string,
    payload: CloseApplicationExceptionRequest = {},
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/exceptions/${exceptionId}/close`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  deleteApplicationException(
    projectId: string,
    elementId: string,
    exceptionId: string,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/exceptions/${exceptionId}`,
      {
        method: 'DELETE',
      },
    )
  },

  createApplicationSuccession(
    projectId: string,
    elementId: string,
    payload: CreateApplicationSuccessionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/successors`,
      { method: 'POST', body: JSON.stringify(payload) },
    )
  },

  patchApplicationSuccession(
    projectId: string,
    elementId: string,
    successionId: string,
    payload: PatchApplicationSuccessionRequest,
  ): Promise<ApplicationPortfolioItemDto> {
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/successors/${successionId}`,
      { method: 'PATCH', body: JSON.stringify(payload) },
    )
  },

  deleteApplicationSuccession(
    projectId: string,
    elementId: string,
    successionId: string,
    justification?: string | null,
  ): Promise<ApplicationPortfolioItemDto> {
    const query = justification?.trim() ? `?justification=${encodeURIComponent(justification.trim())}` : ''
    return request<ApplicationPortfolioItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/successors/${successionId}${query}`,
      { method: 'DELETE' },
    )
  },

  patchCapabilityPortfolio(
    projectId: string,
    elementId: string,
    payload: import('@/types/models').PatchCapabilityPortfolioRequest,
  ): Promise<import('@/types/models').CapabilityPortfolioItemDto> {
    return request<import('@/types/models').CapabilityPortfolioItemDto>(
      `/projects/${projectId}/portfolio/capabilities/${elementId}`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  setCapabilityPlateauDecision(
    projectId: string,
    elementId: string,
    plateauElementId: string,
    payload: import('@/types/models').SetCapabilityPlateauDecisionRequest,
  ): Promise<import('@/types/models').CapabilityPortfolioItemDto> {
    return request<import('@/types/models').CapabilityPortfolioItemDto>(
      `/projects/${projectId}/portfolio/capabilities/${elementId}/plateaus/${plateauElementId}`,
      {
        method: 'PUT',
        body: JSON.stringify(payload),
      },
    )
  },

  patchTechnologyGovernance(
    projectId: string,
    elementId: string,
    payload: PatchTechnologyGovernanceRequest,
  ): Promise<TechnologyPortfolioItemDto> {
    return request<TechnologyPortfolioItemDto>(
      `/projects/${projectId}/portfolio/technologies/${elementId}`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  getDataPortfolio(projectId: string, axis: import('@/types/models').DataAxis = 'applications'): Promise<import('@/types/models').DataPortfolioDto> {
    return request<import('@/types/models').DataPortfolioDto>(
      `/projects/${projectId}/portfolio/data?axis=${encodeURIComponent(axis)}`,
    )
  },

  patchDataGovernance(
    projectId: string,
    elementId: string,
    payload: import('@/types/models').PatchDataGovernanceRequest,
  ): Promise<import('@/types/models').DataObjectPortfolioItemDto> {
    return request<import('@/types/models').DataObjectPortfolioItemDto>(
      `/projects/${projectId}/portfolio/data/${elementId}`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  patchElementReview(
    projectId: string,
    elementId: string,
    payload: PatchElementReviewRequest,
  ): Promise<ModelElementReviewItemDto> {
    return request<ModelElementReviewItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/review`,
      {
        method: 'PATCH',
        body: JSON.stringify(payload),
      },
    )
  },

  confirmElementReview(
    projectId: string,
    elementId: string,
    payload: ConfirmElementReviewRequest = {},
  ): Promise<ModelElementReviewItemDto> {
    return request<ModelElementReviewItemDto>(
      `/projects/${projectId}/portfolio/elements/${elementId}/review/confirm`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  getPortfolioHistory(
    projectId: string,
    params?: { elementId?: string; changeType?: PortfolioHistoryChangeType; limit?: number },
  ): Promise<PortfolioHistoryEntryDto[]> {
    const sp = new URLSearchParams()
    if (params?.elementId) sp.set('elementId', params.elementId)
    if (params?.changeType) sp.set('changeType', params.changeType)
    if (params?.limit) sp.set('limit', String(params.limit))
    const q = sp.toString()
    return request<PortfolioHistoryEntryDto[]>(
      `/projects/${projectId}/portfolio/history${q ? `?${q}` : ''}`,
    )
  },

  // Live Impact Analysis & Model Consistency Check
  getImpactAnalysis(
    projectId: string,
    params: {
      elementId: string
      direction?: ImpactAnalysisDirection
      targetElementId?: string | null
      maxDepth?: number
      includeInfluence?: boolean
      includeAssociations?: boolean
      includeLinkedWorkspaces?: boolean
      onlyActiveLifecycle?: boolean
    },
  ): Promise<ImpactAnalysisResponseDto> {
    const sp = new URLSearchParams()
    sp.set('elementId', params.elementId)
    if (params.direction) sp.set('direction', params.direction)
    if (params.targetElementId) sp.set('targetElementId', params.targetElementId)
    if (params.maxDepth) sp.set('maxDepth', String(params.maxDepth))
    if (params.includeInfluence) sp.set('includeInfluence', 'true')
    if (params.includeAssociations) sp.set('includeAssociations', 'true')
    if (params.includeLinkedWorkspaces) sp.set('includeLinkedWorkspaces', 'true')
    if (params.onlyActiveLifecycle) sp.set('onlyActiveLifecycle', 'true')
    return request<ImpactAnalysisResponseDto>(
      `/projects/${projectId}/analysis/impact?${sp.toString()}`,
    )
  },

  getConsistencyCheck(
    projectId: string,
    params?: { packageId?: string | null; viewId?: string | null },
  ): Promise<ConsistencyCheckResponseDto> {
    const sp = new URLSearchParams()
    if (params?.packageId) sp.set('packageId', params.packageId)
    if (params?.viewId) sp.set('viewId', params.viewId)
    const q = sp.toString()
    return request<ConsistencyCheckResponseDto>(
      `/projects/${projectId}/analysis/consistency${q ? `?${q}` : ''}`,
    )
  },

  getInformationFlow(
    projectId: string,
    params?: {
      includeFlow?: boolean
      includeInterfacesAndServices?: boolean
      includeCrudDerived?: boolean
      includeCollaborations?: boolean
      onlyActiveLifecycle?: boolean
      includeLinkedWorkspaces?: boolean
      minHubPartners?: number
      minHubBetweenness?: number
      focusElementId?: string | null
      hops?: number
    },
  ): Promise<InformationFlowResponseDto> {
    const sp = new URLSearchParams()
    if (params?.includeFlow !== undefined) sp.set('includeFlow', String(params.includeFlow))
    if (params?.includeInterfacesAndServices !== undefined) {
      sp.set('includeInterfacesAndServices', String(params.includeInterfacesAndServices))
    }
    if (params?.includeCrudDerived !== undefined) sp.set('includeCrudDerived', String(params.includeCrudDerived))
    if (params?.includeCollaborations !== undefined) {
      sp.set('includeCollaborations', String(params.includeCollaborations))
    }
    if (params?.onlyActiveLifecycle !== undefined) sp.set('onlyActiveLifecycle', String(params.onlyActiveLifecycle))
    if (params?.includeLinkedWorkspaces !== undefined) {
      sp.set('includeLinkedWorkspaces', String(params.includeLinkedWorkspaces))
    }
    if (params?.minHubPartners !== undefined) sp.set('minHubPartners', String(params.minHubPartners))
    if (params?.minHubBetweenness !== undefined) sp.set('minHubBetweenness', String(params.minHubBetweenness))
    if (params?.focusElementId) sp.set('focusElementId', params.focusElementId)
    if (params?.hops !== undefined) sp.set('hops', String(params.hops))
    const q = sp.toString()
    return request<InformationFlowResponseDto>(
      `/projects/${projectId}/analysis/information-flow${q ? `?${q}` : ''}`,
    )
  },

  saveInformationFlowView(
    projectId: string,
    payload: SaveInformationFlowViewRequest,
  ): Promise<SaveInformationFlowViewResponseDto> {
    return request<SaveInformationFlowViewResponseDto>(
      `/projects/${projectId}/analysis/information-flow/save-view`,
      {
        method: 'POST',
        body: JSON.stringify(payload),
      },
    )
  },

  // Ownership & entity quality
  /** Active members who can be assigned as owner (incl. Viewer); requires the Editor role in the workspace. */
  getAssignableOwners(projectId: string): Promise<AssignableOwnerDto[]> {
    return request<AssignableOwnerDto[]>(`/projects/${projectId}/governance/assignable-owners`)
  },

  getOwnershipOverview(projectId: string): Promise<ProjectOwnershipOverviewDto> {
    return request<ProjectOwnershipOverviewDto>(`/projects/${projectId}/governance/ownership`)
  },

  getMyOwnedEntities(): Promise<MyOwnedEntitiesDto> {
    return request<MyOwnedEntitiesDto>('/me/owned-entities')
  },
  /** Tenant overview across all readable workspaces; `refresh` bypasses the short server-side cache. */
  getTenantDashboard(filter: DashboardFilterRequest = {}, refresh = false): Promise<TenantDashboardDto> {
    const params = new URLSearchParams()
    if (filter.scope && filter.scope !== 'tenant') params.set('scope', filter.scope)
    if (filter.teamId) params.set('teamId', filter.teamId)
    if (filter.projectId) params.set('projectId', filter.projectId)
    if (filter.plateauId) params.set('plateauId', filter.plateauId)
    if (refresh) params.set('refresh', '1')
    const query = params.toString()
    return request<TenantDashboardDto>(`/me/dashboard${query ? `?${query}` : ''}`)
  },
  /** `audience` is a one-off override; without it the personal default of the user applies. */
  generateDashboardBriefing(filter: DashboardFilterRequest = {}, audience?: AiAudience): Promise<DashboardBriefingDto> {
    return request<DashboardBriefingDto>(`/me/dashboard/briefing${audience ? `?audience=${encodeURIComponent(audience)}` : ''}`, {
      method: 'POST',
      body: JSON.stringify(filter),
    })
  },
  getSynchronizationPoints(projectId: string): Promise<SynchronizationPointDto[]> {
    return request<SynchronizationPointDto[]>(`/projects/${projectId}/synchronization-points`)
  },

  upsertSynchronizationPoint(
    projectId: string,
    elementId: string,
    payload: UpsertSynchronizationPointRequest,
  ): Promise<SynchronizationPointDto> {
    return request<SynchronizationPointDto>(
      `/projects/${projectId}/elements/${elementId}/synchronization-point`,
      { method: 'PUT', body: JSON.stringify(payload) },
    )
  },

  deleteSynchronizationPoint(projectId: string, elementId: string): Promise<void> {
    return request<void>(`/projects/${projectId}/elements/${elementId}/synchronization-point`, {
      method: 'DELETE',
    })
  },

  addSynchronizationPointCriterion(
    projectId: string,
    elementId: string,
    payload: CreateSynchronizationPointCriterionRequest,
  ): Promise<SynchronizationPointDto> {
    return request<SynchronizationPointDto>(
      `/projects/${projectId}/elements/${elementId}/synchronization-point/criteria`,
      { method: 'POST', body: JSON.stringify(payload) },
    )
  },

  patchSynchronizationPointCriterion(
    projectId: string,
    elementId: string,
    criterionId: string,
    payload: PatchSynchronizationPointCriterionRequest,
  ): Promise<SynchronizationPointDto> {
    return request<SynchronizationPointDto>(
      `/projects/${projectId}/elements/${elementId}/synchronization-point/criteria/${criterionId}`,
      { method: 'PATCH', body: JSON.stringify(payload) },
    )
  },

  confirmSynchronizationPointCriterion(
    projectId: string,
    elementId: string,
    criterionId: string,
    payload: ConfirmSynchronizationPointCriterionRequest,
  ): Promise<SynchronizationPointDto> {
    return request<SynchronizationPointDto>(
      `/projects/${projectId}/elements/${elementId}/synchronization-point/criteria/${criterionId}/confirmation`,
      { method: 'PUT', body: JSON.stringify(payload) },
    )
  },

  deleteSynchronizationPointCriterion(
    projectId: string,
    elementId: string,
    criterionId: string,
  ): Promise<SynchronizationPointDto> {
    return request<SynchronizationPointDto>(
      `/projects/${projectId}/elements/${elementId}/synchronization-point/criteria/${criterionId}`,
      { method: 'DELETE' },
    )
  },
}
