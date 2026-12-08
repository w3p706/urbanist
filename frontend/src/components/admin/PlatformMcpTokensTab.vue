<script setup lang="ts">
import { computed, ref } from 'vue'
import { Search, Trash2 } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import {
  MCP_SCOPE_LABELS,
  type AdminPersonalAccessTokenDto,
  type AdminTenantSummaryDto,
} from '@/types/models'

const props = defineProps<{
  tokens: AdminPersonalAccessTokenDto[]
  tenants: AdminTenantSummaryDto[]
  loading: boolean
}>()

const emit = defineEmits<{
  revoked: [tokenId: string]
}>()

const toast = useToastStore()

const searchQuery = ref('')
const tenantFilter = ref('')
const statusFilter = ref<'all' | 'active' | 'expired' | 'revoked'>('all')

const tenantOptions = computed(() => {
  const map = new Map<string, string>()
  for (const t of props.tenants) {
    map.set(t.id, t.name)
  }
  for (const tok of props.tokens) {
    if (tok.tenantId && !map.has(tok.tenantId)) {
      map.set(tok.tenantId, tok.tenantName || tok.tenantId)
    }
  }
  return Array.from(map.entries())
    .map(([id, name]) => ({ id, name }))
    .sort((a, b) => a.name.localeCompare(b.name, 'de'))
})

const filteredTokens = computed(() => {
  const q = searchQuery.value.trim().toLowerCase()
  return props.tokens.filter((t) => {
    if (tenantFilter.value && t.tenantId !== tenantFilter.value) return false
    if (statusFilter.value === 'active' && !(t.status === 'Active' && t.userIsActive)) return false
    if (statusFilter.value === 'expired' && t.status !== 'Expired') return false
    if (statusFilter.value === 'revoked' && t.status !== 'Revoked') return false
    if (!q) return true
    return (
      t.name.toLowerCase().includes(q) ||
      t.userDisplayName.toLowerCase().includes(q) ||
      t.userEmail.toLowerCase().includes(q) ||
      (t.tenantName?.toLowerCase().includes(q) ?? false) ||
      (t.scopedProjectName?.toLowerCase().includes(q) ?? false) ||
      t.tokenHint.toLowerCase().includes(q)
    )
  })
})

async function handleRevoke(token: AdminPersonalAccessTokenDto) {
  if (
    !window.confirm(
      `MCP-Token „${token.name}“ von ${token.userDisplayName} (${token.tokenHint}) wirklich sofort widerrufen?`,
    )
  ) {
    return
  }
  try {
    await api.adminRevokeMcpToken(token.id)
    emit('revoked', token.id)
    toast.info(`MCP-Token „${token.name}“ wurde widerrufen.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Token konnte nicht widerrufen werden.')
  }
}

function formatDate(iso: string) {
  try {
    return new Intl.DateTimeFormat('de-CH', {
      dateStyle: 'medium',
      timeStyle: 'short',
    }).format(new Date(iso))
  } catch {
    return iso
  }
}
</script>

<template>
  <section class="panel-box">
    <div class="mcp-admin-head">
      <div>
        <h3 style="margin: 0">Ausgestellte MCP Personal Access Tokens</h3>
        <p class="muted-text" style="margin: 4px 0 0">
          Systemweite Übersicht aller Benutzer-PATs für externe KI-Clients (Streamable HTTP).
          Widerrufene Tokens oder gesperrte Benutzer verlieren sofort den Zugriff.
        </p>
      </div>
      <div class="mcp-filters">
        <label class="search-field">
          <Search :size="14" />
          <input
            v-model="searchQuery"
            type="search"
            class="form-input mcp-search-input"
            placeholder="Nach Benutzer, Token oder Workspace filtern …"
            aria-label="MCP-Tokens filtern"
          />
        </label>
        <select v-model="tenantFilter" class="form-select filter-select" aria-label="Mandant filtern">
          <option value="">Alle Mandanten</option>
          <option v-for="t in tenantOptions" :key="t.id" :value="t.id">{{ t.name }}</option>
        </select>
        <select v-model="statusFilter" class="form-select filter-select" aria-label="Token-Status filtern">
          <option value="all">Status: Alle</option>
          <option value="active">Aktiv</option>
          <option value="expired">Abgelaufen</option>
          <option value="revoked">Widerrufen</option>
        </select>
      </div>
    </div>

    <div v-if="loading && tokens.length === 0" class="empty-hint">MCP-Tokens werden geladen …</div>
    <div v-else-if="filteredTokens.length === 0" class="empty-hint" style="padding: 18px 0">
      Keine MCP-Tokens gefunden.
    </div>

    <table v-else class="data-table">
      <thead>
        <tr>
          <th>Benutzer</th>
          <th>Mandant</th>
          <th>Token &amp; Hint</th>
          <th>Scopes</th>
          <th>Workspace-Bindung</th>
          <th>Zuletzt genutzt</th>
          <th>Ablauf</th>
          <th>Status</th>
          <th>Aktion</th>
        </tr>
      </thead>
      <tbody>
        <tr v-for="t in filteredTokens" :key="t.id">
          <td>
            <strong>{{ t.userDisplayName }}</strong>
            <div class="muted-text">{{ t.userEmail }}</div>
          </td>
          <td>
            <span class="badge badge-neutral">{{ t.tenantName || '—' }}</span>
          </td>
          <td>
            <strong>{{ t.name }}</strong>
            <div class="muted-text"><code>{{ t.tokenHint }}</code></div>
          </td>
          <td>
            <div class="membership-chips">
              <span v-for="s in t.scopes" :key="s" class="member-chip">
                {{ MCP_SCOPE_LABELS[s] }}
              </span>
            </div>
          </td>
          <td>
            <span v-if="t.scopedProjectName" class="badge badge-archi">
              {{ t.scopedProjectName }}
            </span>
            <span v-else class="muted-text">Alle Workspaces des Mandanten</span>
          </td>
          <td>{{ t.lastUsedAt ? formatDate(t.lastUsedAt) : '—' }}</td>
          <td>{{ t.expiresAt ? formatDate(t.expiresAt) : 'Unbegrenzt' }}</td>
          <td>
            <span
              class="badge"
              :class="
                t.status === 'Active' && t.userIsActive
                  ? 'badge-archi'
                  : t.status === 'Expired'
                    ? 'badge-warning'
                    : 'badge-neutral'
              "
            >
              {{
                t.status === 'Active'
                  ? t.userIsActive
                    ? 'Aktiv'
                    : 'Benutzer gesperrt'
                  : t.status === 'Expired'
                    ? 'Abgelaufen'
                    : 'Widerrufen'
              }}
            </span>
          </td>
          <td>
            <div class="cell-actions-inner">
              <button
                v-if="t.status !== 'Revoked'"
                class="btn btn-ghost btn-xs danger-text"
                type="button"
                @click="handleRevoke(t)"
              >
                <Trash2 :size="13" /> Widerrufen
              </button>
            </div>
          </td>
        </tr>
      </tbody>
    </table>
  </section>
</template>

<style scoped>
.mcp-admin-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 14px;
  flex-wrap: wrap;
  margin-bottom: 14px;
}

.mcp-filters {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.search-field {
  position: relative;
  display: inline-flex;
  align-items: center;
}

.search-field > svg {
  position: absolute;
  left: 10px;
  color: var(--text-muted);
  pointer-events: none;
}

.mcp-search-input {
  width: 260px;
  max-width: 100%;
  padding-left: 30px;
}

.filter-select {
  width: auto;
  min-width: 150px;
}

.danger-text {
  color: var(--danger);
}
</style>
