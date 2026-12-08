<script setup lang="ts">
import { ref } from 'vue'
import { X, Upload, Building2, CheckCircle2 } from 'lucide-vue-next'
import { api, ApiError } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import ImportFeedbackPanel from '@/components/modals/ImportFeedbackPanel.vue'
import type { ImportErrorDto, TenantImportResultDto } from '@/types/models'

const emit = defineEmits<{
  close: []
  imported: [result: TenantImportResultDto]
}>()

const toast = useToastStore()

interface TenantFilePreview {
  tenantName: string
  teamsCount: number
  membersCount: number
  workspacesCount: number
  catalogEntriesCount: number
}

const rawJson = ref('')
const selectedFileName = ref('')
const preview = ref<TenantFilePreview | null>(null)
const targetTenantName = ref('')
const createDisabledUsers = ref(false)
const submitting = ref(false)
const errorMessage = ref('')
const validationErrors = ref<ImportErrorDto[]>([])
const importResult = ref<TenantImportResultDto | null>(null)

function onFileChange(event: Event) {
  const input = event.target as HTMLInputElement
  const file = input.files?.[0]
  input.value = ''
  if (!file) return

  selectedFileName.value = file.name
  errorMessage.value = ''
  validationErrors.value = []
  preview.value = null

  const reader = new FileReader()
  reader.onload = () => {
    const text = typeof reader.result === 'string' ? reader.result : ''
    rawJson.value = text
    try {
      const parsed = JSON.parse(text) as {
        tenant?: { name?: unknown }
        teams?: unknown[]
        members?: unknown[]
        workspaces?: unknown[]
        catalogEntries?: unknown[]
      }
      if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
        errorMessage.value = 'Die Datei enthält kein gültiges JSON-Objekt.'
        return
      }
      const detectedName = typeof parsed.tenant?.name === 'string' ? parsed.tenant.name.trim() : ''
      preview.value = {
        tenantName: detectedName || '—',
        teamsCount: Array.isArray(parsed.teams) ? parsed.teams.length : 0,
        membersCount: Array.isArray(parsed.members) ? parsed.members.length : 0,
        workspacesCount: Array.isArray(parsed.workspaces) ? parsed.workspaces.length : 0,
        catalogEntriesCount: Array.isArray(parsed.catalogEntries) ? parsed.catalogEntries.length : 0,
      }
      targetTenantName.value = detectedName
    } catch (err) {
      errorMessage.value = `Ungültiges JSON-Format: ${err instanceof Error ? err.message : 'Syntaxfehler'}`
    }
  }
  reader.readAsText(file, 'utf-8')
}

async function runImport() {
  const trimmed = rawJson.value.trim()
  if (!trimmed) {
    errorMessage.value = 'Bitte zuerst eine Mandanten-JSON-Datei auswählen.'
    return
  }

  submitting.value = true
  errorMessage.value = ''
  validationErrors.value = []
  importResult.value = null

  try {
    const result = await api.importTenant(trimmed, {
      missingUsersPolicy: createDisabledUsers.value ? 'createDisabled' : 'fail',
      targetTenantName: targetTenantName.value.trim() || null,
    })
    importResult.value = result
    toast.success(`Mandant „${result.name}“ importiert.`)
    emit('imported', result)
  } catch (err) {
    if (err instanceof ApiError) {
      errorMessage.value = err.message
      validationErrors.value = err.errors ?? []
    } else {
      errorMessage.value = err instanceof Error ? err.message : 'Mandantenimport fehlgeschlagen.'
    }
  } finally {
    submitting.value = false
  }
}
</script>

<template>
  <div class="modal-backdrop" @click.self="!submitting && emit('close')">
    <div class="modal-card modal-lg">
      <div class="modal-header">
        <h3 class="modal-title">
          <Building2 :size="18" />
          Mandant aus JSON importieren
        </h3>
        <button
          class="icon-btn"
          type="button"
          aria-label="Schliessen"
          :disabled="submitting"
          @click="emit('close')"
        >
          <X :size="17" />
        </button>
      </div>

      <div class="modal-body">
        <template v-if="importResult">
          <div class="alert-success import-success-box">
            <div class="success-head">
              <CheckCircle2 :size="18" />
              <strong>Mandant „{{ importResult.name }}“ erfolgreich importiert!</strong>
            </div>
            <div class="counts-grid">
              <div class="count-card">
                <span class="count-num">{{ importResult.teamsImported }}</span>
                <span class="count-lbl">Teams</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.membersImported }}</span>
                <span class="count-lbl">Mitglieder</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.workspacesImported }}</span>
                <span class="count-lbl">Workspaces</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.catalogEntriesImported }}</span>
                <span class="count-lbl">Katalogeinträge</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.catalogReferencesRestored }}</span>
                <span class="count-lbl">Katalogreferenzen</span>
              </div>
              <div class="count-card">
                <span class="count-num">{{ importResult.disabledUsersCreated }}</span>
                <span class="count-lbl">Deaktivierte Konten</span>
              </div>
            </div>
          </div>

          <div v-if="importResult.disabledUserEmails.length > 0" class="alert-info disabled-users-box">
            <strong>Neu angelegte deaktivierte Benutzerkonten ({{ importResult.disabledUserEmails.length }})</strong>
            <p class="disabled-users-hint">
              Diese Konten müssen vor der ersten Anmeldung unter <em>Benutzer</em> durch einen Super Admin
              aktiviert und mit einem Passwort-Reset versehen werden:
            </p>
            <ul class="disabled-users-list">
              <li v-for="email in importResult.disabledUserEmails" :key="email">
                <code>{{ email }}</code>
              </li>
            </ul>
          </div>

          <ImportFeedbackPanel :warnings="importResult.warnings" />
        </template>

        <template v-else>
          <div class="alert-info">
            Legt einen neuen Mandanten aus einem Archiv im Format <code>urbanist-tenant-v1</code> atomar an
            (inklusive Teams, Mitgliedschaften, Workspaces, Pflegehoheiten und Mandantenkatalog).
          </div>

          <div class="upload-row">
            <label class="btn btn-secondary file-picker">
              <Upload :size="15" />
              JSON-Datei auswählen (.json)
              <input type="file" accept=".json,application/json" hidden :disabled="submitting" @change="onFileChange" />
            </label>
            <span v-if="selectedFileName" class="file-name">{{ selectedFileName }}</span>
            <span v-else class="form-hint">Format: urbanist-tenant-v1 (bis 200 MB)</span>
          </div>

          <div v-if="preview" class="preview-box">
            <div class="preview-title">Vorschau aus Datei</div>
            <div class="preview-grid">
              <div>
                <span class="preview-lbl">Mandantenname</span>
                <strong class="preview-val">{{ preview.tenantName }}</strong>
              </div>
              <div>
                <span class="preview-lbl">Teams</span>
                <strong class="preview-val">{{ preview.teamsCount }}</strong>
              </div>
              <div>
                <span class="preview-lbl">Mitglieder</span>
                <strong class="preview-val">{{ preview.membersCount }}</strong>
              </div>
              <div>
                <span class="preview-lbl">Workspaces</span>
                <strong class="preview-val">{{ preview.workspacesCount }}</strong>
              </div>
              <div>
                <span class="preview-lbl">Katalogeinträge</span>
                <strong class="preview-val">{{ preview.catalogEntriesCount }}</strong>
              </div>
            </div>
          </div>

          <div class="form-group">
            <label class="form-label" for="tenant-target-name">Ziel-Mandantenname</label>
            <input
              id="tenant-target-name"
              v-model="targetTenantName"
              type="text"
              maxlength="200"
              class="form-input"
              placeholder="Wird aus der Datei übernommen …"
              :disabled="submitting || !rawJson"
            />
          </div>

          <label class="policy-checkbox">
            <input
              v-model="createDisabledUsers"
              type="checkbox"
              :disabled="submitting"
            />
            <div>
              <strong>Fehlende Benutzerkonten deaktiviert erstellen</strong>
              <span class="policy-hint">
                Unbekannte E-Mail-Adressen werden als deaktivierte Benutzerkonten angelegt und müssen vor der
                ersten Anmeldung durch einen Super Admin aktiviert werden.
              </span>
            </div>
          </label>

          <ImportFeedbackPanel
            :error-message="errorMessage"
            :validation-errors="validationErrors"
          />
        </template>
      </div>

      <div class="modal-footer">
        <template v-if="importResult">
          <button class="btn btn-primary" type="button" @click="emit('close')">
            Schliessen
          </button>
        </template>
        <template v-else>
          <button class="btn btn-secondary" type="button" :disabled="submitting" @click="emit('close')">
            Abbrechen
          </button>
          <button
            class="btn btn-primary"
            type="button"
            :disabled="submitting || !rawJson.trim()"
            @click="runImport"
          >
            {{ submitting ? 'Wird importiert & validiert …' : 'Mandant importieren' }}
          </button>
        </template>
      </div>
    </div>
  </div>
</template>

<style scoped>
.upload-row {
  display: flex;
  align-items: center;
  gap: 10px;
  margin-bottom: 12px;
  flex-wrap: wrap;
}

.file-picker {
  cursor: pointer;
}

.file-name {
  font-family: var(--font-mono);
  font-size: 12px;
  color: var(--text-primary);
  background: var(--bg-subtle);
  padding: 3px 8px;
  border-radius: 4px;
  border: 1px solid var(--border);
}

.preview-box {
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  padding: 10px 12px;
  margin-bottom: 12px;
}

.preview-title {
  font-size: 11px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.03em;
  color: var(--text-muted);
  margin-bottom: 8px;
}

.preview-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(110px, 1fr));
  gap: 8px;
}

.preview-lbl {
  display: block;
  font-size: 11px;
  color: var(--text-secondary);
}

.preview-val {
  display: block;
  font-size: 13px;
  color: var(--text-primary);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.policy-checkbox {
  display: flex;
  align-items: flex-start;
  gap: 8px;
  padding: 10px 12px;
  border: 1px solid var(--border);
  border-radius: var(--radius-sm);
  background: var(--bg-surface);
  cursor: pointer;
  margin-bottom: 12px;
}

.policy-checkbox input {
  margin-top: 2px;
}

.policy-checkbox strong {
  display: block;
  font-size: 12.5px;
  margin-bottom: 2px;
}

.policy-hint {
  display: block;
  font-size: 11.5px;
  color: var(--text-secondary);
  line-height: 1.4;
}

.import-success-box {
  padding: 16px;
}

.success-head {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 14px;
  margin-bottom: 14px;
}

.counts-grid {
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(105px, 1fr));
  gap: 8px;
}

.count-card {
  background: #ffffff;
  border: 1px solid #bbf7d0;
  border-radius: var(--radius-sm);
  padding: 10px 8px;
  text-align: center;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.count-num {
  font-size: 20px;
  font-weight: 700;
  color: #15803d;
}

.count-lbl {
  font-size: 11px;
  color: var(--text-secondary);
}

.disabled-users-box {
  margin-top: 12px;
}

.disabled-users-hint {
  margin: 4px 0 6px;
  font-size: 12px;
}

.disabled-users-list {
  margin: 0;
  padding-left: 18px;
  font-size: 12px;
}
</style>
