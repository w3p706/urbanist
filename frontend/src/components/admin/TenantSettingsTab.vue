<script setup lang="ts">
import { computed, ref, watch } from 'vue'
import { Download, FileCode2, Power, Save, Trash2, Upload } from 'lucide-vue-next'
import { api } from '@/services/api'
import { useAuthStore } from '@/stores/auth'
import { useToastStore } from '@/stores/toast'
import TenantArchiMateImportModal from '@/components/modals/TenantArchiMateImportModal.vue'
import { exportTenantAsArchiMate, formatArchiMateExportToast } from '@/utils/archimateExport'
import { exportTenantAsJson } from '@/utils/projectJsonExport'
import type { AdminTeamDto, AdminTenantSummaryDto } from '@/types/models'

const props = defineProps<{
  summary: AdminTenantSummaryDto
  teams?: AdminTeamDto[]
}>()

const emit = defineEmits<{
  reload: []
  deleted: []
}>()

const auth = useAuthStore()
const toast = useToastStore()

const nameDraft = ref(props.summary.name)
const savingName = ref(false)
const exportingFormat = ref<'json' | 'archimate' | null>(null)
const showArchiMateImportModal = ref(false)
const togglingStatus = ref(false)
const deleting = ref(false)

watch(
  () => [props.summary.id, props.summary.name] as const,
  ([, name]) => {
    nameDraft.value = name
  },
)

const nameDirty = computed(() => nameDraft.value.trim() !== props.summary.name)

async function handleSaveName() {
  if (!auth.isSuperAdmin || savingName.value) return
  const trimmed = nameDraft.value.trim()
  if (!trimmed) {
    toast.error('Bitte einen Mandantennamen angeben.')
    return
  }
  if (trimmed.length > 200) {
    toast.error('Der Name darf maximal 200 Zeichen enthalten.')
    return
  }
  savingName.value = true
  try {
    await api.updateTenant(props.summary.id, { name: trimmed })
    toast.success(`Mandant „${trimmed}“ gespeichert.`)
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mandantenname konnte nicht gespeichert werden.')
  } finally {
    savingName.value = false
  }
}

async function handleExportJson() {
  if (exportingFormat.value) return
  exportingFormat.value = 'json'
  try {
    const filename = await exportTenantAsJson(props.summary.id, props.summary.name)
    toast.success(`Mandant als „${filename}“ exportiert.`)
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'JSON-Export fehlgeschlagen.')
  } finally {
    exportingFormat.value = null
  }
}

async function handleExportArchiMate() {
  if (exportingFormat.value) return
  exportingFormat.value = 'archimate'
  try {
    const outcome = await exportTenantAsArchiMate(props.summary.id, props.summary.name)
    toast.success(formatArchiMateExportToast('Mandant', outcome))
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'ArchiMate-XML-Export fehlgeschlagen.')
  } finally {
    exportingFormat.value = null
  }
}

async function handleToggleActive() {
  if (!auth.isSuperAdmin || togglingStatus.value) return
  const willDeactivate = props.summary.isActive
  if (
    willDeactivate &&
    !window.confirm(
      `Mandant „${props.summary.name}“ deaktivieren? Alle aktiven Sitzungen und Zugriffe der Mitglieder werden sofort gesperrt.`,
    )
  ) {
    return
  }
  togglingStatus.value = true
  try {
    await api.updateTenant(props.summary.id, { isActive: !props.summary.isActive })
    toast.info(
      willDeactivate
        ? `Mandant „${props.summary.name}“ deaktiviert.`
        : `Mandant „${props.summary.name}“ reaktiviert.`,
    )
    emit('reload')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Status konnte nicht geändert werden.')
  } finally {
    togglingStatus.value = false
  }
}

async function handleDeleteTenant() {
  if (!auth.isSuperAdmin || deleting.value) return
  if (
    !window.confirm(
      `Mandant „${props.summary.name}“ inklusive aller Teams, Mitglieder und Workspaces unwiderruflich löschen?`,
    )
  ) {
    return
  }
  deleting.value = true
  try {
    await api.deleteTenant(props.summary.id)
    toast.info(`Mandant „${props.summary.name}“ gelöscht.`)
    emit('deleted')
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Mandant konnte nicht gelöscht werden.')
  } finally {
    deleting.value = false
  }
}
</script>

<template>
  <div class="tenant-settings-stack">
    <!-- Allgemein -->
    <section class="panel-box" aria-labelledby="tenant-general-heading">
      <div class="section-head">
        <h3 id="tenant-general-heading" class="box-title">Allgemein</h3>
        <span class="badge" :class="summary.isActive ? 'badge-archi' : 'badge-warning'">
          {{ summary.isActive ? 'Aktiv' : 'Deaktiviert' }}
        </span>
      </div>

      <form v-if="auth.isSuperAdmin" class="settings-form" @submit.prevent="handleSaveName">
        <div class="form-group" style="margin-bottom: 0">
          <label class="form-label" for="tenant-name-input">Mandantenname</label>
          <input
            id="tenant-name-input"
            v-model="nameDraft"
            type="text"
            maxlength="200"
            class="form-input"
            :disabled="savingName"
            required
          />
        </div>
        <div class="settings-actions">
          <button class="btn btn-primary btn-sm" type="submit" :disabled="savingName || !nameDirty">
            <Save :size="14" /> {{ savingName ? 'Speichert …' : 'Speichern' }}
          </button>
          <button
            v-if="nameDirty"
            class="btn btn-secondary btn-sm"
            type="button"
            :disabled="savingName"
            @click="nameDraft = summary.name"
          >
            Verwerfen
          </button>
        </div>
      </form>

      <div v-else class="settings-form">
        <div class="form-group" style="margin-bottom: 0">
          <label class="form-label" for="tenant-name-readonly">Mandantenname</label>
          <input
            id="tenant-name-readonly"
            :value="summary.name"
            type="text"
            class="form-input"
            disabled
            readonly
          />
          <p class="form-hint">
            Mandantenname und Status werden zentral über die System-Einstellungen verwaltet.
          </p>
        </div>
      </div>
    </section>

    <!-- Daten (Export & ArchiMate-XML-Import) -->
    <section class="panel-box" aria-labelledby="tenant-export-heading">
      <h3 id="tenant-export-heading" class="box-title">Daten</h3>
      <p class="box-sub">
        <strong>Als JSON</strong> exportiert den gesamten Mandanten inklusive Teams, Mitgliedern, Freigaben und
        aller Modelle im Format <code>urbanist-tenant-v1</code>. <strong>ArchiMate-XML</strong> (AMEFF) führt die
        ArchiMate-Bestände aller Workspaces für Archi, Sparx EA oder BiZZdesign zusammen – oder importiert eine
        ArchiMate-XML-Datei in ein gewähltes Ziel-Team.
      </p>
      <div class="settings-actions">
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="Boolean(exportingFormat)"
          @click="handleExportJson"
        >
          <Download :size="14" /> {{ exportingFormat === 'json' ? 'Exportiert …' : 'Als JSON exportieren' }}
        </button>
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="Boolean(exportingFormat)"
          @click="handleExportArchiMate"
        >
          <FileCode2 :size="14" />
          {{ exportingFormat === 'archimate' ? 'Exportiert …' : 'Als ArchiMate-XML exportieren' }}
        </button>
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="Boolean(exportingFormat)"
          @click="showArchiMateImportModal = true"
        >
          <Upload :size="14" /> ArchiMate-XML importieren …
        </button>
      </div>
    </section>

    <TenantArchiMateImportModal
      v-if="showArchiMateImportModal"
      :tenant-id="summary.id"
      :tenant-name="summary.name"
      :teams="teams"
      @close="showArchiMateImportModal = false"
      @imported="emit('reload')"
    />

    <!-- Gefahrenzone (nur Super Admin) -->
    <section
      v-if="auth.isSuperAdmin"
      class="panel-box danger-zone"
      aria-labelledby="tenant-danger-heading"
    >
      <h3 id="tenant-danger-heading" class="box-title">Gefahrenzone</h3>
      <p class="box-sub">
        Beim Deaktivieren eines Mandanten werden aktive Sitzungen und Zugriffe aller Mitglieder sofort
        gesperrt. Das Löschen entfernt alle Daten dieses Mandanten unwiderruflich.
      </p>
      <div class="settings-actions">
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="togglingStatus || deleting"
          @click="handleToggleActive"
        >
          <Power :size="14" />
          {{ summary.isActive ? 'Mandant deaktivieren' : 'Mandant reaktivieren' }}
        </button>
        <button
          class="btn btn-danger-outline btn-sm"
          type="button"
          :disabled="deleting || togglingStatus"
          @click="handleDeleteTenant"
        >
          <Trash2 :size="14" /> {{ deleting ? 'Löscht …' : 'Mandant löschen' }}
        </button>
      </div>
    </section>
  </div>
</template>

<style scoped>
.tenant-settings-stack {
  display: flex;
  flex-direction: column;
  gap: 16px;
}

.settings-form {
  display: flex;
  flex-direction: column;
  gap: 12px;
  max-width: 520px;
}

.settings-actions {
  display: flex;
  gap: 8px;
  flex-wrap: wrap;
}

.danger-zone {
  border-color: #fca5a5;
}
</style>
