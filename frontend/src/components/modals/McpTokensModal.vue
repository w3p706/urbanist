<script setup lang="ts">
import { computed, onMounted, ref, watch } from 'vue'
import {
  Check,
  Copy,
  KeyRound,
  Lock,
  Plug,
  Plus,
  ShieldAlert,
  Trash2,
  X,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import {
  MCP_SCOPE_LABELS,
  TEAM_ROLE_LABELS,
  type McpScope,
  type PersonalAccessTokenDto,
  type ProjectSummaryDto,
  type TeamRole,
} from '@/types/models'

const props = defineProps<{
  currentProject?: { id: string; name: string; role: TeamRole } | null
}>()

const emit = defineEmits<{ close: [] }>()

const toast = useToastStore()

const loading = ref(true)
const errorMsg = ref('')
const globalAllowedScopes = ref<McpScope[]>(['read'])
const tokens = ref<PersonalAccessTokenDto[]>([])
const accessibleProjects = ref<ProjectSummaryDto[]>([])

// Create token form
const tokenName = ref('')
const scopedProjectId = ref<string>(props.currentProject?.id ?? '')
const expiresInDays = ref<string>('90')
const scopeComment = ref(false)
const scopeWrite = ref(false)
const creating = ref(false)
const createError = ref('')

// Newly created raw token (shown once)
const createdRawToken = ref<string | null>(null)
const createdTokenMeta = ref<PersonalAccessTokenDto | null>(null)
const copiedKey = ref<string | null>(null)
const activeSnippetTab = ref<'json' | 'claude-code' | 'vscode'>('json')

function scopesForRole(role: TeamRole): McpScope[] {
  if (role === 'Editor') return ['read', 'comment', 'write']
  if (role === 'Commenter') return ['read', 'comment']
  return ['read']
}

const selectedProject = computed(() =>
  accessibleProjects.value.find((p) => p.id === scopedProjectId.value) ?? null,
)

const effectiveAllowedScopes = computed<McpScope[]>(() => {
  if (selectedProject.value) {
    return scopesForRole(selectedProject.value.currentUserRole)
  }
  if (props.currentProject && scopedProjectId.value === props.currentProject.id) {
    return scopesForRole(props.currentProject.role)
  }
  return globalAllowedScopes.value
})

const canSelectComment = computed(() => effectiveAllowedScopes.value.includes('comment'))
const canSelectWrite = computed(() => effectiveAllowedScopes.value.includes('write'))

watch(effectiveAllowedScopes, (allowed) => {
  if (!allowed.includes('comment')) scopeComment.value = false
  if (!allowed.includes('write')) scopeWrite.value = false
})

const mcpEndpointUrl = computed(() => {
  const origin = window.location.origin
  const pinnedId = createdTokenMeta.value?.scopedProjectId ?? (scopedProjectId.value || null)
  return pinnedId ? `${origin}/api/projects/${pinnedId}/mcp` : `${origin}/api/mcp`
})

const snippetTokenValue = computed(() => createdRawToken.value ?? '<DEIN_URBANIST_PAT>')

const mcpClientSnippet = computed(() => {
  const url = mcpEndpointUrl.value
  const token = snippetTokenValue.value

  if (activeSnippetTab.value === 'claude-code') {
    return `claude mcp add --transport http urbanist "${url}" \\\n  --header "Authorization: Bearer ${token}"`
  }

  if (activeSnippetTab.value === 'vscode') {
    return JSON.stringify(
      {
        servers: {
          urbanist: {
            type: 'http',
            url,
            headers: {
              Authorization: `Bearer ${token}`,
            },
          },
        },
      },
      null,
      2,
    )
  }

  return JSON.stringify(
    {
      mcpServers: {
        urbanist: {
          url,
          headers: {
            Authorization: `Bearer ${token}`,
          },
        },
      },
    },
    null,
    2,
  )
})

async function loadData() {
  loading.value = true
  errorMsg.value = ''
  try {
    const [overview, projects] = await Promise.all([api.getMcpTokens(), api.getProjects()])
    globalAllowedScopes.value = overview.allowedScopes
    tokens.value = overview.tokens
    accessibleProjects.value = projects
  } catch (err) {
    errorMsg.value = err instanceof Error ? err.message : 'MCP-Tokens konnten nicht geladen werden.'
  } finally {
    loading.value = false
  }
}

onMounted(loadData)

async function handleCreateToken() {
  const trimmedName = tokenName.value.trim()
  if (!trimmedName) {
    createError.value = 'Bitte einen aussagekräftigen Token-Namen angeben.'
    return
  }

  const scopes: McpScope[] = ['read']
  if (scopeComment.value && canSelectComment.value) scopes.push('comment')
  if (scopeWrite.value && canSelectWrite.value) scopes.push('write')

  const parsedDays = expiresInDays.value === 'never' ? null : Number(expiresInDays.value)

  creating.value = true
  createError.value = ''
  try {
    const result = await api.createMcpToken({
      name: trimmedName,
      scopes,
      scopedProjectId: scopedProjectId.value || null,
      expiresInDays: parsedDays,
    })

    createdRawToken.value = result.rawToken
    createdTokenMeta.value = result.token
    tokens.value = [result.token, ...tokens.value]
    tokenName.value = ''
    scopeComment.value = false
    scopeWrite.value = false
    toast.success(`Personal Access Token „${result.token.name}“ erstellt.`)
  } catch (err) {
    createError.value = err instanceof Error ? err.message : 'Token konnte nicht erstellt werden.'
  } finally {
    creating.value = false
  }
}

async function handleRevokeToken(token: PersonalAccessTokenDto) {
  if (!window.confirm(`Token „${token.name}“ (${token.tokenHint}) wirklich sofort widerrufen?`)) {
    return
  }

  try {
    await api.revokeMcpToken(token.id)
    tokens.value = tokens.value.map((t) =>
      t.id === token.id
        ? { ...t, status: 'Revoked', revokedAt: new Date().toISOString() }
        : t,
    )
    if (createdTokenMeta.value?.id === token.id) {
      createdRawToken.value = null
      createdTokenMeta.value = null
    }
    toast.info(`Token „${token.name}“ widerrufen.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Token konnte nicht widerrufen werden.')
  }
}

async function copyText(key: string, text: string, label: string) {
  try {
    await navigator.clipboard.writeText(text)
    copiedKey.value = key
    toast.success(`${label} in die Zwischenablage kopiert.`)
    window.setTimeout(() => {
      if (copiedKey.value === key) copiedKey.value = null
    }, 2000)
  } catch {
    toast.error('Kopieren in die Zwischenablage fehlgeschlagen.')
  }
}

function formatDate(iso?: string | null): string {
  if (!iso) return '—'
  try {
    return new Intl.DateTimeFormat('de-DE', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}

function statusLabel(status: PersonalAccessTokenDto['status']): string {
  if (status === 'Active') return 'Aktiv'
  if (status === 'Expired') return 'Abgelaufen'
  return 'Widerrufen'
}
</script>

<template>
  <div class="modal-backdrop" @click.self="emit('close')">
    <div class="modal-card modal-xl mcp-modal">
      <div class="modal-header">
        <div>
          <h3 class="modal-title">
            <Plug :size="18" />
            MCP-Server &amp; Persönliche Zugriffstoken (PAT)
          </h3>
          <p class="modal-subtitle">
            Verbinde externe KI-Clients per Streamable HTTP direkt mit deinen Urbanist-Modellen –
            abgesichert durch deine Live-Team-Berechtigungen (RBAC) und feingranulare Scopes.
          </p>
        </div>
        <button class="icon-btn" type="button" title="Schliessen" @click="emit('close')">
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body mcp-body">
        <div v-if="errorMsg" class="alert-error">{{ errorMsg }}</div>

        <!-- One-time Raw Token Banner -->
        <div v-if="createdRawToken && createdTokenMeta" class="created-token-banner">
          <div class="banner-head">
            <div class="banner-title">
              <KeyRound :size="16" />
              <strong>Neues Token „{{ createdTokenMeta.name }}“ erstellt</strong>
            </div>
            <span class="banner-warn">Wird nur einmalig angezeigt – jetzt sicher kopieren!</span>
          </div>
          <div class="token-copy-row">
            <code class="raw-token-code">{{ createdRawToken }}</code>
            <button
              class="btn btn-primary btn-sm"
              type="button"
              @click="copyText('raw', createdRawToken, 'Personal Access Token')"
            >
              <Check v-if="copiedKey === 'raw'" :size="14" />
              <Copy v-else :size="14" />
              {{ copiedKey === 'raw' ? 'Kopiert' : 'Token kopieren' }}
            </button>
          </div>
        </div>

        <div class="mcp-grid">
          <!-- Left: Create New Token -->
          <section class="mcp-card">
            <h4 class="section-title"><Plus :size="15" /> Neues Personal Access Token</h4>

            <div v-if="createError" class="alert-error">{{ createError }}</div>

            <form class="token-form" @submit.prevent="handleCreateToken">
              <div class="form-group">
                <label class="form-label" for="pat-name">Bezeichnung *</label>
                <input
                  id="pat-name"
                  v-model="tokenName"
                  type="text"
                  maxlength="120"
                  class="form-input"
                  placeholder="z. B. Claude Desktop, Cursor IDE, VS Code"
                  required
                />
              </div>

              <div class="two-col">
                <div class="form-group">
                  <label class="form-label" for="pat-project">Workspace-Bindung</label>
                  <select id="pat-project" v-model="scopedProjectId" class="form-select">
                    <option value="">Alle zugänglichen Workspaces dieses Mandanten</option>
                    <option v-for="proj in accessibleProjects" :key="proj.id" :value="proj.id">
                      {{ proj.name }} ({{ TEAM_ROLE_LABELS[proj.currentUserRole] }})
                    </option>
                  </select>
                </div>

                <div class="form-group">
                  <label class="form-label" for="pat-expiry">Gültigkeit</label>
                  <select id="pat-expiry" v-model="expiresInDays" class="form-select">
                    <option value="7">7 Tage</option>
                    <option value="30">30 Tage</option>
                    <option value="90">90 Tage (Empfohlen)</option>
                    <option value="365">1 Jahr</option>
                    <option value="never">Unbegrenzt</option>
                  </select>
                </div>
              </div>

              <div class="form-group">
                <span class="form-label">Aktivierbare Scopes (RBAC-gedeckelt)</span>
                <div class="scope-list">
                  <label class="scope-option scope-locked">
                    <input type="checkbox" checked disabled />
                    <div>
                      <strong>Lesen (<code>read</code>)</strong>
                      <p>
                        Immer aktiv: Workspaces auflisten, Elemente, Beziehungen, Views &amp;
                        Metamodell lesen (<code>readOnlyHint: true</code>).
                      </p>
                    </div>
                  </label>

                  <label class="scope-option" :class="{ disabled: !canSelectComment }">
                    <input
                      v-model="scopeComment"
                      type="checkbox"
                      :disabled="!canSelectComment"
                    />
                    <div>
                      <div class="scope-head">
                        <strong>Kommentieren (<code>comment</code>)</strong>
                        <span v-if="!canSelectComment" class="cap-pill">
                          <Lock :size="11" /> Erfordert Rolle Kommentieren oder Bearbeiten
                        </span>
                      </div>
                      <p>
                        Kommentar-Threads anlegen, beantworten (Erwähnungen) &amp; erledigen –
                        live synchronisiert via SignalR.
                      </p>
                    </div>
                  </label>

                  <label class="scope-option" :class="{ disabled: !canSelectWrite }">
                    <input
                      v-model="scopeWrite"
                      type="checkbox"
                      :disabled="!canSelectWrite"
                    />
                    <div>
                      <div class="scope-head">
                        <strong>Schreiben (<code>write</code>)</strong>
                        <span v-if="!canSelectWrite" class="cap-pill">
                          <Lock :size="11" /> Erfordert Rolle Bearbeiten
                        </span>
                      </div>
                      <p>
                        Elemente, Beziehungen, Packages &amp; Views inkl.
                        Metamodell-Validierung &amp; SignalR-Live-Sync anlegen/bearbeiten.
                      </p>
                    </div>
                  </label>
                </div>
              </div>

              <div class="form-actions">
                <button class="btn btn-primary btn-sm" type="submit" :disabled="creating">
                  <KeyRound :size="14" />
                  {{ creating ? 'Erstellt Token …' : 'Token generieren' }}
                </button>
              </div>
            </form>
          </section>

          <!-- Right: Client Connection Snippets -->
          <section class="mcp-card">
            <h4 class="section-title"><Plug :size="15" /> Client-Verbindung (Streamable HTTP)</h4>

            <div class="endpoint-box">
              <span class="endpoint-label">Endpunkt</span>
              <code class="endpoint-url" :title="mcpEndpointUrl">{{ mcpEndpointUrl }}</code>
              <button
                class="icon-btn"
                type="button"
                title="Endpunkt-URL kopieren"
                @click="copyText('url', mcpEndpointUrl, 'MCP-Endpunkt-URL')"
              >
                <Check v-if="copiedKey === 'url'" :size="14" />
                <Copy v-else :size="14" />
              </button>
            </div>

            <div class="snippet-tabs">
              <button
                type="button"
                class="snippet-tab"
                :class="{ active: activeSnippetTab === 'json' }"
                @click="activeSnippetTab = 'json'"
              >
                Antigravity / Claude / Cursor
              </button>
              <button
                type="button"
                class="snippet-tab"
                :class="{ active: activeSnippetTab === 'claude-code' }"
                @click="activeSnippetTab = 'claude-code'"
              >
                Claude Code CLI
              </button>
              <button
                type="button"
                class="snippet-tab"
                :class="{ active: activeSnippetTab === 'vscode' }"
                @click="activeSnippetTab = 'vscode'"
              >
                VS Code (mcp.json)
              </button>
            </div>

            <div class="snippet-wrap">
              <pre class="snippet-code"><code>{{ mcpClientSnippet }}</code></pre>
              <button
                class="btn btn-secondary btn-xs copy-snippet-btn"
                type="button"
                @click="copyText('snippet', mcpClientSnippet, 'MCP-Konfiguration')"
              >
                <Check v-if="copiedKey === 'snippet'" :size="13" />
                <Copy v-else :size="13" />
                {{ copiedKey === 'snippet' ? 'Kopiert' : 'Kopieren' }}
              </button>
            </div>

            <p class="rbac-note">
              <ShieldAlert :size="14" />
              <span>
                Jeder MCP-Aufruf prüft live deine aktuelle Workspace-Rolle. Bei Herabstufung oder
                Teamaustritt greift die RBAC-Deckelung sofort.
              </span>
            </p>
          </section>
        </div>

        <!-- Existing Tokens List -->
        <section class="mcp-card tokens-list-card">
          <h4 class="section-title">
            <KeyRound :size="15" /> Meine Zugriffstoken ({{ tokens.length }})
          </h4>

          <div v-if="loading" class="muted-box">Tokens werden geladen …</div>
          <div v-else-if="tokens.length === 0" class="muted-box">
            Du hast noch keine Personal Access Tokens erstellt.
          </div>

          <div v-else class="tokens-table-wrap">
            <table class="tokens-table">
              <thead>
                <tr>
                  <th>Bezeichnung &amp; Schlüssel</th>
                  <th>Scopes</th>
                  <th>Geltungsbereich</th>
                  <th>Zuletzt genutzt</th>
                  <th>Ablauf</th>
                  <th>Status</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                <tr v-for="t in tokens" :key="t.id" :class="{ 'row-inactive': t.status !== 'Active' }">
                  <td>
                    <strong class="tok-name">{{ t.name }}</strong>
                    <div class="tok-hint"><code>{{ t.tokenHint }}</code></div>
                  </td>
                  <td>
                    <div class="scope-badges">
                      <span v-for="s in t.scopes" :key="s" class="badge badge-neutral">
                        {{ MCP_SCOPE_LABELS[s] }}
                      </span>
                    </div>
                    <div
                      v-if="t.status === 'Active' && t.effectiveMaxScopes.length < t.scopes.length"
                      class="cap-warning"
                      title="Deine aktuelle Team-Rolle deckelt mindestens einen Scope dieses Tokens"
                    >
                      RBAC-gedeckelt auf: {{ t.effectiveMaxScopes.join(', ') || 'keine' }}
                    </div>
                  </td>
                  <td>
                    <span v-if="t.scopedProjectName" class="badge badge-archi">
                      Workspace: {{ t.scopedProjectName }}
                    </span>
                    <span v-else class="muted-text">Alle zugänglichen Workspaces dieses Mandanten</span>
                  </td>
                  <td class="date-cell">{{ formatDate(t.lastUsedAt) }}</td>
                  <td class="date-cell">{{ t.expiresAt ? formatDate(t.expiresAt) : 'Unbegrenzt' }}</td>
                  <td>
                    <span
                      class="badge"
                      :class="
                        t.status === 'Active'
                          ? 'badge-archi'
                          : t.status === 'Expired'
                            ? 'badge-warning'
                            : 'badge-neutral'
                      "
                    >
                      {{ statusLabel(t.status) }}
                    </span>
                  </td>
                  <td class="action-cell">
                    <button
                      v-if="t.status !== 'Revoked'"
                      class="btn btn-ghost btn-xs danger-btn"
                      type="button"
                      @click="handleRevokeToken(t)"
                    >
                      <Trash2 :size="13" /> Widerrufen
                    </button>
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>
      </div>

      <div class="modal-footer">
        <button class="btn btn-secondary" type="button" @click="emit('close')">Schliessen</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.mcp-modal {
  max-width: 1040px;
  width: min(1040px, 96vw);
  max-height: 92vh;
  display: flex;
  flex-direction: column;
}

.modal-subtitle {
  margin: 4px 0 0;
  font-size: 12.5px;
  color: var(--text-muted);
}

.mcp-body {
  min-height: 0;
  overflow-y: auto;
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.created-token-banner {
  background: rgba(16, 185, 129, 0.08);
  border: 1px solid rgba(16, 185, 129, 0.35);
  border-radius: 10px;
  padding: 12px 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.banner-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}

.banner-title {
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--text-primary);
  font-size: 13.5px;
}

.banner-warn {
  font-size: 12px;
  font-weight: 600;
  color: #b45309;
}

.token-copy-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.raw-token-code {
  flex: 1;
  min-width: 220px;
  padding: 7px 10px;
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: 7px;
  font-size: 12.5px;
  word-break: break-all;
}

.mcp-grid {
  display: grid;
  grid-template-columns: minmax(0, 1.05fr) minmax(0, 0.95fr);
  gap: 14px;
  align-items: start;
}

@media (max-width: 860px) {
  .mcp-grid {
    grid-template-columns: minmax(0, 1fr);
  }
}

.mcp-card {
  background: var(--bg-app);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 14px;
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-width: 0;
}

.section-title {
  margin: 0;
  font-size: 13.5px;
  font-weight: 700;
  display: flex;
  align-items: center;
  gap: 6px;
  color: var(--text-primary);
}

.token-form {
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.two-col {
  display: grid;
  grid-template-columns: minmax(0, 1.45fr) minmax(0, 1fr);
  gap: 10px;
}

.two-col > .form-group {
  min-width: 0;
}

.two-col .form-select {
  width: 100%;
  min-width: 0;
  text-overflow: ellipsis;
}

.scope-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.scope-option {
  display: flex;
  align-items: flex-start;
  gap: 9px;
  padding: 8px 10px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  cursor: pointer;
}

.scope-option.scope-locked {
  background: rgba(148, 163, 184, 0.08);
  cursor: default;
}

.scope-option.disabled {
  opacity: 0.65;
  cursor: not-allowed;
}

.scope-option input {
  margin-top: 3px;
}

.scope-option p {
  margin: 2px 0 0;
  font-size: 11.5px;
  color: var(--text-muted);
  line-height: 1.35;
}

.scope-head {
  display: flex;
  align-items: center;
  flex-wrap: wrap;
  gap: 6px;
}

.cap-pill {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  font-size: 11px;
  padding: 1px 6px;
  border-radius: 999px;
  background: rgba(245, 158, 11, 0.14);
  color: #b45309;
  font-weight: 600;
}

.form-actions {
  display: flex;
  justify-content: flex-end;
  padding-top: 4px;
}

.endpoint-box {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 7px 10px;
  border-radius: 8px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  min-width: 0;
  max-width: 100%;
}

.endpoint-label {
  flex-shrink: 0;
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  color: var(--text-muted);
}

.endpoint-url {
  flex: 1;
  min-width: 0;
  font-size: 12px;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.endpoint-box .icon-btn {
  flex-shrink: 0;
}

.snippet-tabs {
  display: flex;
  gap: 6px;
  flex-wrap: wrap;
}

.snippet-tab {
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-secondary);
  border-radius: 7px;
  padding: 4px 9px;
  font-size: 12px;
  font-weight: 600;
  cursor: pointer;
}

.snippet-tab.active {
  background: var(--accent);
  border-color: var(--accent);
  color: #ffffff;
}

.snippet-wrap {
  position: relative;
  min-width: 0;
  max-width: 100%;
}

.snippet-code {
  margin: 0;
  padding: 36px 12px 12px;
  background: #0f172a;
  color: #e2e8f0;
  border-radius: 8px;
  font-size: 11.5px;
  line-height: 1.45;
  overflow-x: auto;
  max-width: 100%;
  max-height: 240px;
  box-sizing: border-box;
}

.copy-snippet-btn {
  position: absolute;
  top: 8px;
  right: 8px;
}

.rbac-note {
  margin: 0;
  display: flex;
  align-items: flex-start;
  gap: 7px;
  font-size: 12px;
  color: var(--text-muted);
  line-height: 1.4;
}

.tokens-table-wrap {
  overflow-x: auto;
}

.tokens-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12.5px;
}

.tokens-table th,
.tokens-table td {
  text-align: left;
  padding: 8px 10px;
  border-bottom: 1px solid var(--border);
  vertical-align: middle;
}

.tokens-table th {
  font-size: 11.5px;
  font-weight: 700;
  color: var(--text-muted);
  text-transform: uppercase;
}

.row-inactive {
  opacity: 0.6;
}

.tok-name {
  display: block;
}

.tok-hint {
  font-size: 11.5px;
  color: var(--text-muted);
}

.scope-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 4px;
}

.cap-warning {
  margin-top: 4px;
  font-size: 11px;
  color: #b45309;
  font-weight: 600;
}

.date-cell {
  white-space: nowrap;
  font-size: 12px;
  color: var(--text-secondary);
}

.action-cell {
  text-align: right;
  white-space: nowrap;
}

.danger-btn {
  color: #dc2626;
}

.muted-box {
  font-size: 13px;
  color: var(--text-muted);
  padding: 12px 4px;
}

.muted-text {
  color: var(--text-muted);
  font-size: 12px;
}
</style>
