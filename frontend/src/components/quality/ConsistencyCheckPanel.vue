<script setup lang="ts">
import { computed, nextTick, onMounted, ref, toRef } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import {
  Activity,
  AlertTriangle,
  CheckCircle2,
  ExternalLink,
  Info,
  Loader2,
  Network,
  RefreshCw,
  XCircle,
} from 'lucide-vue-next'
import { useWorkspaceStore } from '@/stores/workspace'
import type { ConsistencyFindingDto } from '@/types/models'
import { PORTFOLIO_ROUTE_NAMES } from '@/utils/portfolioRoutes'

/**
 * Consistency check as a full-page panel of the area "Qualität" (REQ-IA-03 BN-40). Extracted from the former
 * "Konsistenz-Check" tab of the analysis drawer; the check itself and its report live in the workspace store.
 */
const emit = defineEmits<{
  /** The finding is shown in the model: the host switches to the area "Modell" first. */
  'show-in-model': []
}>()

const workspace = useWorkspaceStore()
const route = useRoute()
const router = useRouter()

// BN-13: the scope survives switching areas.
const consistencyScope = toRef(workspace.areaState.quality.consistency, 'scope')
const consistencyError = ref<string | null>(null)
const expandedRuleIds = ref<Record<string, boolean>>({})
const consistency = computed(() => workspace.consistencyReport)

async function executeConsistencyCheck() {
  consistencyError.value = null
  try {
    const res = await workspace.runConsistencyCheck({
      viewId:
        consistencyScope.value === 'activeView' && workspace.activeView
          ? workspace.activeView.id
          : null,
    })
    const nextExpanded: Record<string, boolean> = {}
    for (const rule of res.checks) {
      nextExpanded[rule.ruleId] = rule.status !== 'Passed'
    }
    expandedRuleIds.value = nextExpanded
    await applyRuleDeepLink()
  } catch (err) {
    consistencyError.value =
      err instanceof Error ? err.message : 'Konsistenz-Check konnte nicht ausgeführt werden.'
  }
}

/**
 * Deep link from the tenant overview (`?rule=<ruleId>`): opens that rule, scrolls to it and consumes the parameter so
 * that clicking the same link again works.
 */
async function applyRuleDeepLink() {
  const ruleId = typeof route.query.rule === 'string' ? route.query.rule : null
  if (!ruleId || !workspace.consistencyReport?.checks.some((c) => c.ruleId === ruleId)) return
  expandedRuleIds.value = { ...expandedRuleIds.value, [ruleId]: true }
  await nextTick()
  document.getElementById(`consistency-rule-${ruleId}`)?.scrollIntoView({ block: 'start', behavior: 'smooth' })
  const next = { ...route.query }
  delete next.rule
  void router.replace({ query: next })
}

function toggleRule(ruleId: string) {
  expandedRuleIds.value = {
    ...expandedRuleIds.value,
    [ruleId]: !expandedRuleIds.value[ruleId],
  }
}

async function jumpToElement(elementId: string, viewId?: string) {
  emit('show-in-model')
  if (viewId) {
    await workspace.jumpToElementInView(viewId, elementId)
    return
  }
  const elViews = workspace.getViewsForElement(elementId)
  if (elViews.length > 0) {
    const activeMatch = workspace.activeViewId
      ? elViews.find((v) => v.id === workspace.activeViewId)
      : undefined
    await workspace.jumpToElementInView((activeMatch ?? elViews[0]).id, elementId)
  } else {
    workspace.selectElement(elementId, null)
    workspace.revealInTree('Element', elementId)
  }
}

async function jumpToFinding(finding: ConsistencyFindingDto) {
  if (finding.elementId) {
    await jumpToElement(finding.elementId, finding.viewId ?? undefined)
  } else if (finding.relationshipId) {
    emit('show-in-model')
    await workspace.focusModelTarget('Relationship', finding.relationshipId)
  } else if (finding.viewId) {
    emit('show-in-model')
    await workspace.setActiveView(finding.viewId)
  }
}

async function startImpactFromFinding(finding: ConsistencyFindingDto) {
  if (!finding.elementId) return
  workspace.openAnalysisPanel('impact', finding.elementId)
  await jumpToElement(finding.elementId)
  try {
    await workspace.runImpactAnalysis({ elementId: finding.elementId, direction: 'downstream' })
  } catch (err) {
    consistencyError.value =
      err instanceof Error ? err.message : 'Auswirkung konnte nicht berechnet werden.'
  }
}

function openInInformationFlow(finding: ConsistencyFindingDto) {
  const pid = workspace.project?.id
  if (!pid) return
  const query: Record<string, string> = { dview: 'flow' }
  if (finding.elementId) {
    query.focus = finding.elementId
  } else if (finding.code === 'P2P_SPAGHETTI_LANDSCAPE') {
    query.ifdiag = 'p2p'
  }
  void router.push({
    name: PORTFOLIO_ROUTE_NAMES.data,
    params: { projectId: pid },
    query,
  })
}

onMounted(() => {
  if (!workspace.consistencyReport && !workspace.consistencyLoading) {
    void executeConsistencyCheck()
  } else if (workspace.consistencyReport) {
    const next: Record<string, boolean> = {}
    for (const rule of workspace.consistencyReport.checks) next[rule.ruleId] = rule.status !== 'Passed'
    expandedRuleIds.value = next
    void applyRuleDeepLink()
  }
})
</script>

<template>
  <section class="consistency-panel" aria-label="Konsistenz-Check">
    <p class="panel-intro">
      Prüft das Modell gegen die Regeln von ArchiMate, UML und BPMN sowie gegen die Qualitätsregeln des Workspace.
    </p>
      <div class="control-card">
        <div class="consistency-bar">
          <div class="scope-group">
            <button
              type="button"
              class="dir-btn"
              :class="{ active: consistencyScope === 'project' }"
              @click="
                consistencyScope = 'project';
                executeConsistencyCheck()
              "
            >
              Gesamter Workspace
            </button>
            <button
              type="button"
              class="dir-btn"
              :class="{ active: consistencyScope === 'activeView' }"
              :disabled="!workspace.activeView"
              @click="
                consistencyScope = 'activeView';
                executeConsistencyCheck()
              "
            >
              Aktive View
            </button>
          </div>
          <button
            type="button"
            class="btn btn-primary btn-sm"
            :disabled="workspace.consistencyLoading"
            @click="executeConsistencyCheck"
          >
            <Loader2 v-if="workspace.consistencyLoading" :size="13" class="spin" />
            <RefreshCw v-else :size="13" />
            Prüfen
          </button>
        </div>
        <div v-if="consistencyError" class="inline-error">{{ consistencyError }}</div>
      </div>

      <template v-if="consistency">
        <!-- Metrics Strip -->
        <div class="metrics-grid">
          <div class="metric-tile">
            <strong>{{ consistency.summary.metrics.elementCount }}</strong>
            <span>Elemente</span>
          </div>
          <div class="metric-tile">
            <strong>{{ consistency.summary.metrics.relationshipCount }}</strong>
            <span>Beziehungen</span>
          </div>
          <div class="metric-tile">
            <strong>{{ consistency.summary.metrics.multiViewReusePercentage }} %</strong>
            <span>Reuse (≥2 Views)</span>
          </div>
          <div
            class="metric-tile"
            :class="{ 'metric-warn': consistency.summary.metrics.semanticOrphanCount > 0 }"
          >
            <strong>{{ consistency.summary.metrics.semanticOrphanCount }}</strong>
            <span>Waisen (0 Rel.)</span>
          </div>
        </div>

        <!-- Rules Accordion -->
        <div class="rules-list">
          <div
            v-for="rule in consistency.checks"
            :id="`consistency-rule-${rule.ruleId}`"
            :key="rule.ruleId"
            class="rule-card"
            :class="`rule-${rule.status.toLowerCase()}`"
          >
            <button type="button" class="rule-header" @click="toggleRule(rule.ruleId)">
              <div class="rule-title-group">
                <CheckCircle2 v-if="rule.status === 'Passed'" :size="15" class="ico-pass" />
                <XCircle v-else-if="rule.status === 'Error'" :size="15" class="ico-err" />
                <AlertTriangle v-else :size="15" class="ico-warn" />
                <div>
                  <div class="rule-cat">{{ rule.category }}</div>
                  <div class="rule-title">{{ rule.title }}</div>
                </div>
              </div>
              <span class="rule-badge" :class="`badge-${rule.status.toLowerCase()}`">
                {{
                  rule.status === 'Passed'
                    ? 'Bestanden'
                    : rule.status === 'Error'
                      ? `${rule.findingCount} Befund(e)`
                      : `${rule.findingCount} Hinweis(e)`
                }}
              </span>
            </button>

            <div class="rule-summary">{{ rule.summary }}</div>

            <div v-if="expandedRuleIds[rule.ruleId] && rule.findings.length > 0" class="findings-list">
              <div
                v-for="(f, idx) in rule.findings"
                :key="`${rule.ruleId}-${idx}`"
                class="finding-item"
              >
                <div class="finding-head">
                  <XCircle v-if="f.severity === 'Error'" :size="13" class="ico-err" />
                  <AlertTriangle v-else-if="f.severity === 'Warning'" :size="13" class="ico-warn" />
                  <Info v-else :size="13" class="ico-info" />
                  <span class="finding-msg">{{ f.message }}</span>
                </div>
                <div v-if="f.hint" class="finding-hint">{{ f.hint }}</div>
                <div class="finding-actions">
                  <button
                    v-if="f.elementId || f.relationshipId || f.viewId"
                    type="button"
                    class="btn btn-xs btn-secondary"
                    @click="jumpToFinding(f)"
                  >
                    <ExternalLink :size="11" />
                    Anzeigen
                  </button>
                  <button
                    v-if="f.canRunImpactAnalysis && f.elementId"
                    type="button"
                    class="btn btn-xs btn-primary"
                    @click="startImpactFromFinding(f)"
                  >
                    <Activity :size="11" />
                    Auswirkung
                  </button>
                  <button
                    v-if="rule.ruleId === 'integration-and-information-flow'"
                    type="button"
                    class="btn btn-xs btn-secondary"
                    @click="openInInformationFlow(f)"
                  >
                    <Network :size="11" />
                    Im Informationsfluss öffnen
                  </button>
                </div>
              </div>
            </div>
          </div>
        </div>
      </template>
  </section>
</template>

<style scoped>
.consistency-panel {
  display: flex;
  flex-direction: column;
  gap: 12px;
  max-width: 920px;
  width: 100%;
}

.panel-intro {
  margin: 0;
  font-size: 12.5px;
  color: var(--text-secondary);
}

.control-card {
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 8px;
  padding: 11px;
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.scope-group {
  display: flex;
  gap: 6px;
}

.dir-btn {
  flex: 1;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 5px;
  padding: 6px 8px;
  border-radius: 6px;
  border: 1px solid var(--border);
  background: var(--bg-surface);
  font-size: 11.5px;
  font-weight: 600;
  color: var(--text-secondary);
  cursor: pointer;
}

.dir-btn.active {
  background: #eff6ff;
  border-color: var(--accent);
  color: var(--accent);
}

.dir-btn:disabled {
  opacity: 0.45;
  cursor: not-allowed;
}

.inline-error {
  font-size: 12px;
  color: #b91c1c;
  background: #fef2f2;
  border: 1px solid #fecaca;
  border-radius: 6px;
  padding: 6px 8px;
}

.consistency-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
}

.metrics-grid {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 6px;
}

.metric-tile {
  background: var(--bg-subtle);
  border: 1px solid var(--border);
  border-radius: 7px;
  padding: 8px 6px;
  text-align: center;
  display: flex;
  flex-direction: column;
  gap: 2px;
}

.metric-tile strong {
  font-size: 15px;
  color: var(--text-primary);
}

.metric-tile span {
  font-size: 10.5px;
  color: var(--text-muted);
}

.metric-tile.metric-warn {
  background: #fef3c7;
  border-color: #fcd34d;
}

.rules-list {
  display: flex;
  flex-direction: column;
  gap: 8px;
}

.rule-card {
  border: 1px solid var(--border);
  border-radius: 8px;
  background: var(--bg-surface);
  overflow: hidden;
}

.rule-card.rule-error {
  border-color: #fca5a5;
}

.rule-card.rule-warning {
  border-color: #fcd34d;
}

.rule-header {
  width: 100%;
  padding: 9px 11px;
  background: var(--bg-subtle);
  border: none;
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  cursor: pointer;
  text-align: left;
}

.rule-title-group {
  display: flex;
  align-items: center;
  gap: 8px;
}

.rule-cat {
  font-size: 10px;
  text-transform: uppercase;
  letter-spacing: 0.04em;
  color: var(--text-muted);
  font-weight: 700;
}

.rule-title {
  font-size: 12.5px;
  font-weight: 700;
  color: var(--text-primary);
}

.rule-badge {
  font-size: 11px;
  font-weight: 600;
  padding: 2px 8px;
  border-radius: 999px;
  white-space: nowrap;
}

.badge-passed {
  background: #dcfce7;
  color: #166534;
}

.badge-warning {
  background: #fef3c7;
  color: #92400e;
}

.badge-error {
  background: #fee2e2;
  color: #991b1b;
}

.rule-summary {
  padding: 7px 11px;
  font-size: 11.5px;
  color: var(--text-secondary);
  border-top: 1px solid var(--border);
}

.findings-list {
  border-top: 1px solid var(--border);
  padding: 8px 11px;
  display: flex;
  flex-direction: column;
  gap: 8px;
  background: #ffffff;
}

.finding-item {
  display: flex;
  flex-direction: column;
  gap: 4px;
  padding-bottom: 8px;
  border-bottom: 1px dashed var(--border);
}

.finding-item:last-child {
  padding-bottom: 0;
  border-bottom: none;
}

.finding-head {
  display: flex;
  align-items: flex-start;
  gap: 6px;
  font-size: 12px;
  color: var(--text-primary);
}

.finding-hint {
  font-size: 11px;
  color: var(--text-muted);
  padding-left: 19px;
}

.finding-actions {
  display: flex;
  gap: 6px;
  padding-left: 19px;
  margin-top: 2px;
}

.ico-pass {
  color: #16a34a;
  flex-shrink: 0;
}

.ico-warn {
  color: #d97706;
  flex-shrink: 0;
}

.ico-err {
  color: #dc2626;
  flex-shrink: 0;
}

.ico-info {
  color: var(--accent);
  flex-shrink: 0;
}

.empty-box {
  padding: 18px 14px;
  text-align: center;
  font-size: 12.5px;
  color: var(--text-muted);
  background: var(--bg-subtle);
  border: 1px dashed var(--border);
  border-radius: 8px;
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
