<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import {
  Brain,
  Check,
  KeyRound,
  Loader2,
  RefreshCw,
  Search,
  Sparkles,
  Star,
  Trash2,
} from 'lucide-vue-next'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import type {
  AdminAiProviderConfigDto,
  AiProviderId,
  DiscoveredAiModelDto,
} from '@/types/models'

const toast = useToastStore()

const loading = ref(true)
const providers = ref<AdminAiProviderConfigDto[]>([])

const apiKeyInputs = reactive<Record<string, string>>({
  OpenAI: '',
  Anthropic: '',
  Gemini: '',
})
const modelFilter = reactive<Record<string, string>>({
  OpenAI: '',
  Anthropic: '',
  Gemini: '',
})
const selectedModelIds = reactive<Record<string, Set<string>>>({
  OpenAI: new Set<string>(),
  Anthropic: new Set<string>(),
  Gemini: new Set<string>(),
})

const savingKey = reactive<Record<string, boolean>>({})
const refreshingModels = reactive<Record<string, boolean>>({})
const savingModels = reactive<Record<string, boolean>>({})
const deletingProvider = reactive<Record<string, boolean>>({})
const settingDefaultKey = ref<string | null>(null)

function syncSelectionsFromProviders(list: AdminAiProviderConfigDto[]) {
  providers.value = list
  for (const p of list) {
    selectedModelIds[p.provider] = new Set(p.enabledModels.map((m) => m.modelId))
  }
}

async function loadProviders() {
  loading.value = true
  try {
    const list = await api.adminGetAiProviders()
    syncSelectionsFromProviders(list)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'KI-Anbieter konnten nicht geladen werden.')
  } finally {
    loading.value = false
  }
}

onMounted(loadProviders)

defineExpose({ loadProviders })

function providerDescription(provider: AiProviderId): string {
  switch (provider) {
    case 'OpenAI':
      return 'GPT-5, GPT-4.1, GPT-4o sowie o3 / o4 Reasoning-Modelle über api.openai.com.'
    case 'Anthropic':
      return 'Claude 4 & 3.7 Modelle mit nativem SSE-Streaming und Extended Thinking.'
    case 'Gemini':
      return 'Google Gemini 2.5 / 3 / 4 Modelle mit integriertem Thinking-Support.'
  }
}

function providerPlaceholder(provider: AiProviderId): string {
  switch (provider) {
    case 'OpenAI':
      return 'sk-proj-...'
    case 'Anthropic':
      return 'sk-ant-api03-...'
    case 'Gemini':
      return 'AIzaSy...'
  }
}

function getFilteredAvailableModels(p: AdminAiProviderConfigDto): DiscoveredAiModelDto[] {
  const q = (modelFilter[p.provider] || '').trim().toLowerCase()
  // Merge discovered models + any currently enabled models not in available list
  const merged = new Map<string, DiscoveredAiModelDto>()
  for (const m of p.availableModels) {
    merged.set(m.modelId, m)
  }
  for (const em of p.enabledModels) {
    if (!merged.has(em.modelId)) {
      merged.set(em.modelId, {
        modelId: em.modelId,
        displayName: em.displayName,
        supportsThinking: em.supportsThinking,
      })
    }
  }
  const all = Array.from(merged.values())
  if (!q) return all
  return all.filter(
    (m) => m.modelId.toLowerCase().includes(q) || m.displayName.toLowerCase().includes(q),
  )
}

function isModelSelected(provider: AiProviderId, modelId: string): boolean {
  return selectedModelIds[provider]?.has(modelId) ?? false
}

function isModelDirty(p: AdminAiProviderConfigDto): boolean {
  const currentSet = selectedModelIds[p.provider] ?? new Set<string>()
  const savedSet = new Set(p.enabledModels.map((m) => m.modelId))
  if (currentSet.size !== savedSet.size) return true
  for (const id of currentSet) {
    if (!savedSet.has(id)) return true
  }
  return false
}

function toggleModelSelection(provider: AiProviderId, modelId: string) {
  const next = new Set(selectedModelIds[provider] ?? [])
  if (next.has(modelId)) {
    next.delete(modelId)
  } else {
    next.add(modelId)
  }
  selectedModelIds[provider] = next
}

async function handleSaveApiKey(p: AdminAiProviderConfigDto) {
  const rawKey = (apiKeyInputs[p.provider] || '').trim()
  if (!rawKey) {
    toast.error(`Bitte einen API-Key für ${p.displayName} eingeben.`)
    return
  }

  savingKey[p.provider] = true
  try {
    const updated = await api.adminUpsertAiProvider(p.provider, {
      apiKey: rawKey,
      isEnabled: true,
    })
    apiKeyInputs[p.provider] = ''
    replaceProvider(updated)
    toast.success(
      `${updated.displayName} verbunden – ${updated.availableModels.length} verfügbare Modelle geladen.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'API-Key konnte nicht geprüft werden.')
  } finally {
    savingKey[p.provider] = false
  }
}

async function handleToggleProviderEnabled(p: AdminAiProviderConfigDto) {
  savingKey[p.provider] = true
  try {
    const updated = await api.adminUpsertAiProvider(p.provider, {
      isEnabled: !p.isEnabled,
    })
    replaceProvider(updated)
    toast.info(
      updated.isEnabled
        ? `${updated.displayName} aktiviert.`
        : `${updated.displayName} pausiert.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Provider-Status konnte nicht geändert werden.')
  } finally {
    savingKey[p.provider] = false
  }
}

async function handleRefreshModels(p: AdminAiProviderConfigDto) {
  refreshingModels[p.provider] = true
  try {
    const updated = await api.adminRefreshAiProviderModels(p.provider)
    replaceProvider(updated)
    toast.success(
      `${updated.availableModels.length} verfügbare Modelle für ${updated.displayName} aktualisiert.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Modelle konnten nicht aktualisiert werden.')
  } finally {
    refreshingModels[p.provider] = false
  }
}

async function handleSaveEnabledModels(p: AdminAiProviderConfigDto) {
  savingModels[p.provider] = true
  try {
    const chosen = selectedModelIds[p.provider] ?? new Set<string>()
    const lookup = new Map<string, DiscoveredAiModelDto>()
    for (const m of p.availableModels) lookup.set(m.modelId, m)
    for (const em of p.enabledModels) {
      if (!lookup.has(em.modelId)) {
        lookup.set(em.modelId, {
          modelId: em.modelId,
          displayName: em.displayName,
          supportsThinking: em.supportsThinking,
        })
      }
    }

    const payload = Array.from(chosen).map((id) => {
      const meta = lookup.get(id)
      return {
        modelId: id,
        displayName: meta?.displayName ?? id,
        supportsThinking: meta?.supportsThinking ?? false,
      }
    })

    const updated = await api.adminUpdateAiProviderModels(p.provider, payload)
    replaceProvider(updated)
    // Reload full list so default star across providers stays synchronized
    await loadProviders()
    toast.success(`${payload.length} Modell(e) für ${p.displayName} gespeichert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Modellauswahl konnte nicht gespeichert werden.')
  } finally {
    savingModels[p.provider] = false
  }
}

async function handleSetDefault(provider: string, modelId: string) {
  const key = `${provider}:${modelId}`
  settingDefaultKey.value = key
  try {
    await api.adminSetDefaultAiModel(provider, modelId)
    await loadProviders()
    toast.success(`Standardmodell auf ${provider} · ${modelId} gesetzt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Standardmodell konnte nicht gesetzt werden.')
  } finally {
    settingDefaultKey.value = null
  }
}

async function handleDeleteProvider(p: AdminAiProviderConfigDto) {
  if (
    !window.confirm(
      `API-Key und alle aktivierten Modelle für ${p.displayName} wirklich entfernen?`,
    )
  ) {
    return
  }

  deletingProvider[p.provider] = true
  try {
    await api.adminDeleteAiProvider(p.provider)
    await loadProviders()
    toast.info(`${p.displayName} wurde entfernt.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Provider konnte nicht entfernt werden.')
  } finally {
    deletingProvider[p.provider] = false
  }
}

function replaceProvider(updated: AdminAiProviderConfigDto) {
  const idx = providers.value.findIndex((x) => x.provider === updated.provider)
  if (idx >= 0) {
    providers.value[idx] = updated
  }
  selectedModelIds[updated.provider] = new Set(updated.enabledModels.map((m) => m.modelId))
}

function isEnabledAndDefault(p: AdminAiProviderConfigDto, modelId: string): boolean {
  return p.enabledModels.some((m) => m.modelId === modelId && m.isDefault)
}

function isEnabledInDb(p: AdminAiProviderConfigDto, modelId: string): boolean {
  return p.enabledModels.some((m) => m.modelId === modelId)
}
</script>

<template>
  <div class="ai-admin-wrap">
    <div class="panel-box ai-intro-box">
      <div class="ai-intro-head">
        <span class="ai-intro-icon"><Sparkles :size="18" /></span>
        <div>
          <h2>KI-Anbieter &amp; freigegebene Modelle</h2>
          <p>
            Hinterlege gleichzeitig API-Keys für <strong>OpenAI</strong>, <strong>Anthropic</strong>
            und <strong>Google Gemini</strong>. Die Schlüssel werden mit AES-256-GCM verschlüsselt
            in PostgreSQL gespeichert. Sobald ein Key hinterlegt ist, werden die verfügbaren Modelle
            direkt beim Anbieter abgerufen und können einzeln für den Modell-Chat freigeschaltet werden.
          </p>
        </div>
      </div>
    </div>

    <div v-if="loading" class="panel-box empty-hint">KI-Konfiguration wird geladen …</div>

    <div v-else class="providers-grid">
      <section v-for="p in providers" :key="p.provider" class="panel-box provider-card">
        <div class="provider-head">
          <div>
            <div class="provider-title-row">
              <h3>{{ p.displayName }}</h3>
              <span
                v-if="p.hasApiKey && p.isEnabled && p.enabledModels.length > 0"
                class="badge badge-archi"
              >
                Aktiv · {{ p.enabledModels.length }} Modell{{ p.enabledModels.length === 1 ? '' : 'e' }}
              </span>
              <span v-else-if="p.hasApiKey && !p.isEnabled" class="badge badge-warning">
                Pausiert
              </span>
              <span v-else-if="p.hasApiKey" class="badge badge-warning">
                Key hinterlegt · keine Modelle aktiv
              </span>
              <span v-else class="badge badge-neutral">Nicht konfiguriert</span>
            </div>
            <p class="provider-desc">{{ providerDescription(p.provider) }}</p>
          </div>

          <div v-if="p.hasApiKey" class="provider-head-actions">
            <button
              type="button"
              class="btn btn-ghost btn-xs"
              :disabled="Boolean(savingKey[p.provider])"
              @click="handleToggleProviderEnabled(p)"
            >
              {{ p.isEnabled ? 'Pausieren' : 'Aktivieren' }}
            </button>
            <button
              type="button"
              class="icon-btn danger"
              title="API-Key und Modelle entfernen"
              :disabled="Boolean(deletingProvider[p.provider])"
              @click="handleDeleteProvider(p)"
            >
              <Trash2 :size="14" />
            </button>
          </div>
        </div>

        <!-- API Key Input Form -->
        <form class="key-form" @submit.prevent="handleSaveApiKey(p)">
          <div class="key-input-wrap">
            <KeyRound :size="14" class="key-ico" />
            <input
              v-model="apiKeyInputs[p.provider]"
              type="password"
              autocomplete="off"
              class="form-input key-input"
              :placeholder="
                p.hasApiKey
                  ? `Gespeichert (${p.apiKeyHint}) – neuen Key zum Ersetzen eingeben`
                  : providerPlaceholder(p.provider)
              "
            />
          </div>
          <button
            type="submit"
            class="btn btn-primary btn-sm"
            :disabled="Boolean(savingKey[p.provider]) || !apiKeyInputs[p.provider]?.trim()"
          >
            <Loader2 v-if="savingKey[p.provider]" :size="14" class="spin" />
            <Check v-else :size="14" />
            {{ p.hasApiKey ? 'Key ersetzen & laden' : 'Key prüfen & Modelle laden' }}
          </button>
        </form>

        <!-- Available Models Checklist -->
        <div v-if="p.hasApiKey" class="models-section">
          <div class="models-toolbar">
            <div class="models-search">
              <Search :size="13" class="search-ico" />
              <input
                v-model="modelFilter[p.provider]"
                type="text"
                class="models-search-input"
                placeholder="Modelle filtern …"
              />
            </div>

            <div class="models-toolbar-btns">
              <button
                type="button"
                class="btn btn-secondary btn-xs"
                :disabled="Boolean(refreshingModels[p.provider])"
                title="Verfügbare Modelle erneut beim Provider abrufen"
                @click="handleRefreshModels(p)"
              >
                <RefreshCw :size="12" :class="{ spin: refreshingModels[p.provider] }" />
                Neu laden
              </button>
              <button
                type="button"
                class="btn btn-primary btn-xs"
                :disabled="Boolean(savingModels[p.provider]) || !isModelDirty(p)"
                @click="handleSaveEnabledModels(p)"
              >
                <Loader2 v-if="savingModels[p.provider]" :size="12" class="spin" />
                <Check v-else :size="12" />
                Auswahl speichern ({{ selectedModelIds[p.provider]?.size ?? 0 }})
              </button>
            </div>
          </div>

          <div v-if="getFilteredAvailableModels(p).length === 0" class="empty-hint">
            Keine passenden Modelle gefunden.
          </div>

          <div v-else class="models-list">
            <div
              v-for="m in getFilteredAvailableModels(p)"
              :key="m.modelId"
              class="model-row"
              :class="{ selected: isModelSelected(p.provider, m.modelId) }"
            >
              <label class="model-check-label">
                <input
                  type="checkbox"
                  :checked="isModelSelected(p.provider, m.modelId)"
                  @change="toggleModelSelection(p.provider, m.modelId)"
                />
                <span class="model-info">
                  <strong class="model-name">{{ m.displayName }}</strong>
                  <code v-if="m.displayName !== m.modelId" class="model-id">{{ m.modelId }}</code>
                </span>
              </label>

              <div class="model-badges">
                <span v-if="m.supportsThinking" class="thinking-pill" title="Unterstützt Thinking / Reasoning">
                  <Brain :size="11" /> Thinking
                </span>

                <button
                  v-if="isEnabledInDb(p, m.modelId)"
                  type="button"
                  class="default-star-btn"
                  :class="{ active: isEnabledAndDefault(p, m.modelId) }"
                  :disabled="settingDefaultKey === `${p.provider}:${m.modelId}`"
                  :title="
                    isEnabledAndDefault(p, m.modelId)
                      ? 'Systemweites Standardmodell'
                      : 'Als systemweites Standardmodell festlegen'
                  "
                  @click="handleSetDefault(p.provider, m.modelId)"
                >
                  <Star
                    :size="13"
                    :fill="isEnabledAndDefault(p, m.modelId) ? 'currentColor' : 'none'"
                  />
                  <span>{{ isEnabledAndDefault(p, m.modelId) ? 'Standard' : '' }}</span>
                </button>
              </div>
            </div>
          </div>
        </div>
      </section>
    </div>
  </div>
</template>

<style scoped>
.ai-admin-wrap {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.panel-box {
  background: var(--bg-surface);
  border: 1px solid var(--border);
  border-radius: var(--radius-lg);
  padding: 18px 20px;
}

.ai-intro-head {
  display: flex;
  align-items: flex-start;
  gap: 12px;
}

.ai-intro-icon {
  width: 36px;
  height: 36px;
  border-radius: 9px;
  background: linear-gradient(135deg, #6366f1, #2563eb);
  color: #ffffff;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  flex-shrink: 0;
}

.ai-intro-head h2 {
  margin: 0 0 4px;
  font-size: 16px;
}

.ai-intro-head p {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
  line-height: 1.5;
}

.providers-grid {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.provider-card {
  display: flex;
  flex-direction: column;
  gap: 12px;
}

.provider-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
}

.provider-title-row {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.provider-title-row h3 {
  margin: 0;
  font-size: 15px;
  font-weight: 700;
}

.provider-desc {
  margin: 4px 0 0;
  font-size: 12px;
  color: var(--text-secondary);
}

.provider-head-actions {
  display: flex;
  align-items: center;
  gap: 4px;
}

.key-form {
  display: flex;
  align-items: center;
  gap: 8px;
  flex-wrap: wrap;
}

.key-input-wrap {
  position: relative;
  flex: 1;
  min-width: 240px;
}

.key-ico {
  position: absolute;
  left: 10px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.key-input {
  width: 100%;
  padding-left: 32px;
  font-family: var(--font-mono);
  font-size: 12px;
}

.models-section {
  border-top: 1px solid var(--border);
  padding-top: 12px;
  display: flex;
  flex-direction: column;
  gap: 10px;
}

.models-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  flex-wrap: wrap;
}

.models-search {
  position: relative;
  flex: 1;
  min-width: 180px;
  max-width: 300px;
}

.search-ico {
  position: absolute;
  left: 9px;
  top: 50%;
  transform: translateY(-50%);
  color: var(--text-muted);
  pointer-events: none;
}

.models-search-input {
  width: 100%;
  padding: 5px 8px 5px 28px;
  border: 1px solid var(--border-strong);
  border-radius: 6px;
  font-size: 12px;
  background: var(--bg-surface);
}

.models-toolbar-btns {
  display: flex;
  align-items: center;
  gap: 6px;
}

.models-list {
  display: grid;
  grid-template-columns: repeat(auto-fill, minmax(290px, 1fr));
  gap: 6px;
  max-height: 290px;
  overflow-y: auto;
  padding: 2px;
}

.model-row {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 6px;
  padding: 6px 9px;
  border-radius: 7px;
  border: 1px solid var(--border);
  background: var(--bg-subtle);
  transition: border-color 0.12s ease, background 0.12s ease;
}

.model-row.selected {
  border-color: #818cf8;
  background: #eef2ff;
}

.model-check-label {
  display: flex;
  align-items: center;
  gap: 7px;
  min-width: 0;
  flex: 1;
  cursor: pointer;
}

.model-info {
  display: flex;
  flex-direction: column;
  min-width: 0;
}

.model-name {
  font-size: 12px;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.model-id {
  font-size: 10.5px;
  color: var(--text-muted);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.model-badges {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  flex-shrink: 0;
}

.thinking-pill {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 1px 6px;
  border-radius: 999px;
  background: #f5f3ff;
  border: 1px solid #ddd6fe;
  color: #6d28d9;
  font-size: 10px;
  font-weight: 600;
}

.default-star-btn {
  display: inline-flex;
  align-items: center;
  gap: 3px;
  padding: 2px 6px;
  border-radius: 999px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  color: var(--text-muted);
  font-size: 10.5px;
  font-weight: 600;
  cursor: pointer;
}

.default-star-btn:hover {
  border-color: #f59e0b;
  color: #b45309;
}

.default-star-btn.active {
  background: #fef3c7;
  border-color: #f59e0b;
  color: #b45309;
}

.empty-hint {
  font-size: 12.5px;
  color: var(--text-muted);
  padding: 8px 0;
}

.spin {
  animation: spin 1s linear infinite;
}

@keyframes spin {
  from {
    transform: rotate(0deg);
  }
  to {
    transform: rotate(360deg);
  }
}
</style>
