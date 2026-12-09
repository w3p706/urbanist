<script setup lang="ts">
import { computed, ref } from 'vue'
import {
  Sparkles,
  Check,
  X,
  RotateCcw,
  ChevronDown,
  ChevronUp,
  AlertTriangle,
  Loader2,
  Wand2,
  LayoutGrid,
  Link2,
  Plus,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import { useToastStore } from '@/stores/toast'
import { ELEMENT_TYPE_META, VIEW_TYPE_LABELS } from '@/types/models'

const emit = defineEmits<{
  regenerate: []
}>()

const workspace = useWorkspaceStore()
const toast = useToastStore()

const showDetails = ref(false)
const applying = ref(false)

const staged = computed(() => workspace.stagedAiDraft)
const stats = computed(() => staged.value?.draft.stats)

async function handleAccept() {
  if (!staged.value || applying.value) return
  applying.value = true
  try {
    const res = await workspace.acceptAiDraft()
    toast.success(
      `KI-View „${res.view.name}“ gespeichert (${res.createdElements.length} neue Elemente, ${res.createdViewNodes.length} Darstellungen, ${res.createdViewEdges.length} Beziehungen).`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'KI-Entwurf konnte nicht gespeichert werden.')
  } finally {
    applying.value = false
  }
}

function handleDiscard() {
  if (applying.value || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning) return
  workspace.discardAiDraft()
  toast.info('KI-Entwurf verworfen – Modell bleibt unverändert.')
}

async function handleAlignRows() {
  if (applying.value || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning) return
  try {
    const res = await workspace.alignActiveViewRows()
    toast.success(
      `Entwurf in ${res.rowCount} ${res.rowCount === 1 ? 'Zeile' : 'Zeilen'} ausgerichtet.`,
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'Zeilen-Ausrichtung fehlgeschlagen.')
  }
}

async function handleOptimizeLayout() {
  if (applying.value || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning) return
  try {
    const plan = await workspace.optimizeActiveViewLayoutWithAi()
    toast.success(
      plan.rationale
        ? `KI-Layout angewendet: ${plan.rationale}`
        : 'KI-Layout wurde auf den Entwurf angewendet.',
    )
  } catch (err) {
    toast.error(err instanceof Error ? err.message : 'KI-Layout-Optimierung fehlgeschlagen.')
  }
}
</script>

<template>
  <div v-if="staged" class="ai-draft-banner">
    <div class="banner-main">
      <div class="banner-left">
        <span class="ai-pill">
          <Sparkles :size="13" />
          KI-Vorschau
        </span>

        <div class="banner-info">
          <strong class="draft-title">
            {{ staged.draft.mode === 'createView' ? `Neue View: ${staged.draft.proposedViewName}` : `Erweiterung: ${staged.draft.proposedViewName}` }}
          </strong>
          <div class="stat-chips">
            <span class="stat-chip chip-existing">
              <Link2 :size="11" />
              {{ stats?.reusedElements ?? 0 }} bestehend
            </span>
            <span class="stat-chip chip-new">
              <Plus :size="11" />
              {{ stats?.newElements ?? 0 }} neu
            </span>
            <span class="stat-chip chip-rel">
              {{ (stats?.reusedRelationships ?? 0) + (stats?.newRelationships ?? 0) }} Beziehungen
            </span>
            <span class="stat-chip chip-vt">
              {{ VIEW_TYPE_LABELS[staged.draft.proposedViewType] }}
            </span>
          </div>
        </div>
      </div>

      <div class="banner-actions">
        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="
            applying ||
            workspace.aiLayoutOptimizing ||
            workspace.rowLayoutAligning ||
            (workspace.activeView?.nodes.length ?? 0) < 2
          "
          title="Bestehende Zeilen zentrieren, Abstände angleichen und Anschlüsse ausrichten"
          @click="handleAlignRows"
        >
          <Loader2 v-if="workspace.rowLayoutAligning" :size="14" class="spin" />
          <LayoutGrid v-else :size="14" />
          {{ workspace.rowLayoutAligning ? 'Richtet aus …' : 'Zeilen ausrichten' }}
        </button>

        <button
          class="btn btn-secondary btn-sm layout-ai-btn"
          type="button"
          :disabled="applying || workspace.aiLayoutOptimizing || workspace.rowLayoutAligning"
          title="Anordnung der View in einem 2. KI-Schritt kreuzungsarm im Raster ausrichten"
          @click="handleOptimizeLayout"
        >
          <Loader2 v-if="workspace.aiLayoutOptimizing" :size="14" class="spin" />
          <Wand2 v-else :size="14" />
          {{ workspace.aiLayoutOptimizing ? 'Optimiere Layout …' : 'Layout per KI optimieren' }}
        </button>

        <button
          class="btn btn-ghost btn-sm"
          type="button"
          @click="showDetails = !showDetails"
        >
          Details
          <ChevronUp v-if="showDetails" :size="14" />
          <ChevronDown v-else :size="14" />
        </button>

        <button
          class="btn btn-secondary btn-sm"
          type="button"
          :disabled="applying"
          title="Prompt anpassen und neu generieren"
          @click="emit('regenerate')"
        >
          <RotateCcw :size="14" />
          Anpassen
        </button>

        <button
          class="btn btn-ghost btn-sm discard-btn"
          type="button"
          :disabled="applying"
          @click="handleDiscard"
        >
          <X :size="14" />
          Verwerfen
        </button>

        <button
          class="btn btn-primary btn-sm accept-btn"
          type="button"
          :disabled="applying"
          @click="handleAccept"
        >
          <Loader2 v-if="applying" :size="14" class="spin" />
          <Check v-else :size="14" />
          {{ applying ? 'Speichert …' : 'Übernehmen & Speichern' }}
        </button>
      </div>
    </div>

    <div v-if="showDetails" class="banner-details">
      <div v-if="staged.draft.warnings.length > 0" class="warnings-box">
        <div v-for="(w, idx) in staged.draft.warnings" :key="idx" class="warn-line">
          <AlertTriangle :size="13" />
          <span>{{ w }}</span>
        </div>
      </div>

      <div class="elements-review-grid">
        <div
          v-for="el in staged.draft.elements"
          :key="el.refId"
          class="el-review-row"
          :class="el.isExisting ? 'is-existing' : 'is-new'"
        >
          <span class="el-status-dot" :class="el.isExisting ? 'dot-existing' : 'dot-new'">
            {{ el.isExisting ? 'Bestehend' : 'Neu' }}
          </span>
          <strong class="el-title">{{ el.title }}</strong>
          <span class="el-type">{{ ELEMENT_TYPE_META[el.elementType]?.shortLabel ?? el.elementType }}</span>
          <span v-if="el.matchedBy" class="el-match">({{ el.matchedBy }})</span>
        </div>
      </div>

      <p class="drag-hint">
        Tipp: Du kannst Darstellungen direkt auf dem Canvas verschieben, bevor du auf „Übernehmen & Speichern“ klickst.
      </p>
    </div>
  </div>
</template>

<style scoped>
.ai-draft-banner {
  background: linear-gradient(90deg, #f5f3ff 0%, #eff6ff 100%);
  border-bottom: 1.5px solid #c4b5fd;
  padding: 8px 14px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  flex-shrink: 0;
  z-index: 15;
}

.banner-main {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  flex-wrap: wrap;
}

.banner-left {
  display: flex;
  align-items: center;
  gap: 10px;
  min-width: 0;
}

.ai-pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  padding: 4px 9px;
  border-radius: 999px;
  background: #7c3aed;
  color: #ffffff;
  font-size: 11px;
  font-weight: 700;
  white-space: nowrap;
}

.banner-info {
  display: flex;
  flex-direction: column;
  gap: 3px;
  min-width: 0;
}

.draft-title {
  font-size: 13px;
  color: #1e1b4b;
  white-space: nowrap;
  overflow: hidden;
  text-overflow: ellipsis;
}

.stat-chips {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.stat-chip {
  display: inline-flex;
  align-items: center;
  gap: 4px;
  font-size: 11px;
  font-weight: 600;
  padding: 1px 7px;
  border-radius: 999px;
}

.chip-existing {
  background: #dcfce7;
  color: #166534;
}

.chip-new {
  background: #ede9fe;
  color: #5b21b6;
}

.chip-rel,
.chip-vt {
  background: rgba(255, 255, 255, 0.8);
  border: 1px solid #cbd5e1;
  color: #334155;
}

.banner-actions {
  display: flex;
  align-items: center;
  gap: 6px;
  flex-wrap: wrap;
}

.accept-btn {
  background: #16a34a;
  border-color: #16a34a;
}

.accept-btn:hover:not(:disabled) {
  background: #15803d;
  border-color: #15803d;
}

.discard-btn {
  color: #b91c1c;
}

.discard-btn:hover:not(:disabled) {
  background: #fee2e2;
  color: #991b1b;
}

.banner-details {
  border-top: 1px solid #ddd6fe;
  padding-top: 8px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.warnings-box {
  background: #fffbeb;
  border: 1px solid #fde68a;
  border-radius: var(--radius-sm);
  padding: 6px 9px;
  display: flex;
  flex-direction: column;
  gap: 4px;
}

.warn-line {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  color: #92400e;
}

.elements-review-grid {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  max-height: 120px;
  overflow-y: auto;
}

.el-review-row {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  padding: 3px 8px;
  border-radius: var(--radius-sm);
  background: #ffffff;
  border: 1px solid #e2e8f0;
  font-size: 11.5px;
}

.el-status-dot {
  font-size: 10px;
  font-weight: 700;
  padding: 1px 6px;
  border-radius: 999px;
}

.dot-existing {
  background: #dcfce7;
  color: #166534;
}

.dot-new {
  background: #ede9fe;
  color: #5b21b6;
}

.el-title {
  color: var(--text-primary);
}

.el-type {
  color: var(--text-muted);
  font-size: 10.5px;
}

.el-match {
  color: #0f766e;
  font-size: 10px;
}

.drag-hint {
  margin: 0;
  font-size: 11px;
  color: #4c1d95;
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
