<script setup lang="ts">
import { AlertTriangle } from 'lucide-vue-next'
import type { ImportErrorDto, ImportWarningDto } from '@/types/models'

defineProps<{
  errorMessage?: string
  validationErrors?: ImportErrorDto[]
  warnings?: string[]
  structuredWarnings?: ImportWarningDto[]
  pathColumnLabel?: string
}>()
</script>

<template>
  <div v-if="errorMessage" class="alert-error">
    <div class="err-head">
      <AlertTriangle :size="16" />
      <strong>{{ errorMessage }}</strong>
    </div>

    <div v-if="validationErrors && validationErrors.length > 0" class="error-table-wrap">
      <table class="error-table">
        <thead>
          <tr>
            <th>{{ pathColumnLabel || 'JSON-Pfad' }}</th>
            <th>Entitäts-ID</th>
            <th>Fehlermeldung</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(err, idx) in validationErrors" :key="idx">
            <td><code>{{ err.jsonPath || '$' }}</code></td>
            <td><code>{{ err.entityId || '—' }}</code></td>
            <td>{{ err.message }}</td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>

  <div v-if="structuredWarnings && structuredWarnings.length > 0" class="import-warnings-box">
    <div class="warn-head">
      <AlertTriangle :size="15" />
      <strong>Hinweise zum Import ({{ structuredWarnings.length }})</strong>
    </div>
    <div class="warn-table-wrap">
      <table class="warn-table">
        <thead>
          <tr>
            <th>Code</th>
            <th>Pfad / XPath</th>
            <th>Externe ID</th>
            <th>Hinweis</th>
          </tr>
        </thead>
        <tbody>
          <tr v-for="(warn, idx) in structuredWarnings" :key="idx">
            <td><code>{{ warn.code }}</code></td>
            <td><code>{{ warn.xPath || '—' }}</code></td>
            <td><code>{{ warn.externalId || '—' }}</code></td>
            <td>{{ warn.message }}</td>
          </tr>
        </tbody>
      </table>
    </div>
  </div>

  <div v-if="warnings && warnings.length > 0" class="import-warnings-box">
    <div class="warn-head">
      <AlertTriangle :size="15" />
      <strong>Hinweise zum Import ({{ warnings.length }})</strong>
    </div>
    <ul class="warn-list">
      <li v-for="(warn, idx) in warnings" :key="idx">{{ warn }}</li>
    </ul>
  </div>
</template>

<style scoped>
.err-head {
  display: flex;
  align-items: center;
  gap: 7px;
}

.error-table-wrap {
  margin-top: 10px;
  max-height: 220px;
  overflow: auto;
  border-radius: var(--radius-sm);
  border: 1px solid #fecaca;
  background: #ffffff;
}

.error-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  color: var(--text-primary);
}

.error-table th,
.error-table td {
  text-align: left;
  padding: 7px 9px;
  border-bottom: 1px solid #fee2e2;
  vertical-align: top;
}

.error-table th {
  background: #fff5f5;
  font-weight: 600;
  color: #991b1b;
  position: sticky;
  top: 0;
}

.error-table code {
  font-family: var(--font-mono);
  font-size: 11px;
  word-break: break-all;
}

.import-warnings-box {
  margin-top: 12px;
  padding: 10px 12px;
  border-radius: var(--radius-sm);
  background: #fffbeb;
  border: 1px solid #fde68a;
  color: #92400e;
  font-size: 12.5px;
}

.warn-head {
  display: flex;
  align-items: center;
  gap: 7px;
  margin-bottom: 6px;
}

.warn-list {
  margin: 0;
  padding-left: 18px;
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.warn-table-wrap {
  margin-top: 6px;
  max-height: 220px;
  overflow: auto;
  border-radius: var(--radius-sm);
  border: 1px solid #fde68a;
  background: #ffffff;
}

.warn-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 12px;
  color: var(--text-primary);
}

.warn-table th,
.warn-table td {
  text-align: left;
  padding: 6px 8px;
  border-bottom: 1px solid #fef3c7;
  vertical-align: top;
}

.warn-table th {
  background: #fffbeb;
  font-weight: 600;
  color: #92400e;
  position: sticky;
  top: 0;
}

.warn-table code {
  font-family: var(--font-mono);
  font-size: 11px;
  word-break: break-all;
}
</style>
