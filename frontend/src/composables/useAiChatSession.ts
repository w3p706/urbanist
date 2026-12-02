import { computed, nextTick, ref, type Ref } from 'vue'
import { api } from '@/services/api'
import { useToastStore } from '@/stores/toast'
import type {
  AiChatJobStatusResponse,
  AiChatThreadDetailDto,
  AiChatThreadSummaryDto,
  AiChatUiContextDto,
  AiAudience,
  AiReasoningEffort,
  AiStatusResponse,
  AvailableAiModelDto,
} from '@/types/models'

/**
 * Where the chat runs. The studio chat is bound to one workspace (`scopeId` = projectId); the home page chat is
 * tenant-wide (`scopeId` = null). Everything else (threads, polling, model choice, write switch) is shared.
 */
export interface AiChatAdapter {
  /** projectId for the workspace chat, null for the tenant chat. */
  scopeId: () => string | null
  /** False while the scope is not ready (e.g. no project loaded yet). */
  isReady: () => boolean
  /** Role-based: may the user switch on "Änderungen erlauben"? */
  canUseMutations: () => boolean
  buildContext: () => AiChatUiContextDto | null
  /** Remembered model choice (store) and setter. */
  preferredModel: () => { provider: string | null; modelId: string | null }
  rememberModel: (provider: string, modelId: string) => void
  /** Called after an assistant message was appended (studio: stage a generated diagram draft). */
  onCompleted?: (status: AiChatJobStatusResponse) => Promise<void> | void
}

export function makeModelKey(provider: string, modelId: string): string {
  return `${provider}::${modelId}`
}

export function useAiChatSession(adapter: AiChatAdapter, extraBusy?: Ref<boolean>) {
  const toast = useToastStore()

  const aiStatus = ref<AiStatusResponse | null>(null)
  const loadingThreads = ref(false)
  const loadingThread = ref(false)
  const threads = ref<AiChatThreadSummaryDto[]>([])
  const activeThread = ref<AiChatThreadDetailDto | null>(null)
  const inputMessage = ref('')
  const selectedModelKey = ref('') // "Provider::ModelId"
  const reasoningEffort = ref<AiReasoningEffort | ''>('')
  /** Audience override of the open thread; '' = personal default of the user. */
  const audienceOverride = ref<AiAudience | ''>('')
  const activeJob = ref<AiChatJobStatusResponse | null>(null)
  const sending = ref(false)

  let pollTimer: number | null = null
  let activeScopeKey: string | null | undefined = undefined
  let scrollHook: (() => void | Promise<void>) | null = null
  let focusHook: (() => void) | null = null

  const availableModels = computed<AvailableAiModelDto[]>(() => aiStatus.value?.models ?? [])

  const groupedModels = computed(() => {
    const groups = new Map<string, AvailableAiModelDto[]>()
    for (const m of availableModels.value) {
      const arr = groups.get(m.provider) ?? []
      arr.push(m)
      groups.set(m.provider, arr)
    }
    return Array.from(groups.entries()).map(([provider, models]) => ({
      provider,
      label:
        provider === 'Anthropic'
          ? 'Anthropic (Claude)'
          : provider === 'Gemini'
            ? 'Google (Gemini)'
            : provider,
      models,
    }))
  })

  const selectedModelObj = computed<AvailableAiModelDto | null>(() => {
    if (!selectedModelKey.value) return null
    const [prov, ...rest] = selectedModelKey.value.split('::')
    const modId = rest.join('::')
    return availableModels.value.find((m) => m.provider === prov && m.modelId === modId) ?? null
  })

  const canUseMutations = computed(() => adapter.canUseMutations())

  const allowMutations = computed({
    get: () => {
      if (!canUseMutations.value) return false
      return activeThread.value?.allowMutations ?? true
    },
    set: (val: boolean) => {
      void setThreadAllowMutations(val)
    },
  })

  const isRunningJob = computed(
    () =>
      (extraBusy?.value ?? false) ||
      (activeJob.value !== null &&
        (activeJob.value.status === 'queued' || activeJob.value.status === 'running')),
  )

  const aiConfigured = computed(() => aiStatus.value === null || aiStatus.value.configured)

  /** The component registers how to scroll the message list / focus the input. */
  function registerUiHooks(hooks: { scrollToBottom?: () => void | Promise<void>; focusInput?: () => void }) {
    scrollHook = hooks.scrollToBottom ?? null
    focusHook = hooks.focusInput ?? null
  }

  async function scrollToBottom() {
    await nextTick()
    await scrollHook?.()
  }

  function clearPollTimer() {
    if (pollTimer !== null) {
      window.clearTimeout(pollTimer)
      pollTimer = null
    }
  }

  function resolveInitialModelSelection(thread?: AiChatThreadDetailDto | null) {
    const models = availableModels.value
    if (models.length === 0) {
      selectedModelKey.value = ''
      return
    }

    if (thread?.preferredProvider && thread?.preferredModelId) {
      const match = models.find(
        (m) => m.provider === thread.preferredProvider && m.modelId === thread.preferredModelId,
      )
      if (match) {
        selectedModelKey.value = makeModelKey(match.provider, match.modelId)
        adapter.rememberModel(match.provider, match.modelId)
        return
      }
    }

    const stored = adapter.preferredModel()
    if (stored.provider && stored.modelId) {
      const match = models.find((m) => m.provider === stored.provider && m.modelId === stored.modelId)
      if (match) {
        selectedModelKey.value = makeModelKey(match.provider, match.modelId)
        return
      }
    }

    const def = models.find((m) => m.isDefault) ?? models[0]
    selectedModelKey.value = makeModelKey(def.provider, def.modelId)
    adapter.rememberModel(def.provider, def.modelId)
  }

  function handleModelChange() {
    const chosen = selectedModelObj.value
    if (!chosen) return
    adapter.rememberModel(chosen.provider, chosen.modelId)
    const thread = activeThread.value
    if (adapter.isReady() && thread) {
      void api
        .updateAiChatThread(adapter.scopeId(), thread.id, {
          preferredProvider: chosen.provider,
          preferredModelId: chosen.modelId,
        })
        .catch(() => {})
    }
  }

  function handleReasoningChange() {
    const thread = activeThread.value
    if (adapter.isReady() && thread) {
      void api
        .updateAiChatThread(adapter.scopeId(), thread.id, {
          reasoningEffort: (reasoningEffort.value || null) as AiReasoningEffort | null,
        })
        .catch(() => {})
    }
  }

  function handleAudienceChange() {
    const thread = activeThread.value
    if (adapter.isReady() && thread) {
      void api
        .updateAiChatThread(adapter.scopeId(), thread.id, { aiAudience: audienceOverride.value })
        .then((updated) => {
          thread.aiAudience = updated.aiAudience ?? null
        })
        .catch((err) => {
          toast.error(err instanceof Error ? err.message : 'Die KI-Zielgruppe konnte nicht gespeichert werden.')
          audienceOverride.value = (thread.aiAudience ?? '') as AiAudience | ''
        })
    }
  }

  function isCurrentScope(scope: string | null): boolean {
    return activeScopeKey === scope && adapter.scopeId() === scope
  }

  /** (Re)loads status and thread list for the current scope and opens the latest thread (or a new one). */
  async function init(options?: { openNewThread?: boolean }) {
    if (!adapter.isReady()) return
    const scope = adapter.scopeId()
    clearPollTimer()
    activeJob.value = null
    sending.value = false
    activeScopeKey = scope
    loadingThreads.value = true

    try {
      const [statusRes, threadList] = await Promise.all([
        api.getAiStatus().catch(() => null),
        api.getAiChatThreads(scope),
      ])
      if (!isCurrentScope(scope)) return
      aiStatus.value = statusRes
      threads.value = threadList

      if (options?.openNewThread || threadList.length === 0) {
        await createNewThread()
      } else {
        await selectThread(threadList[0].id)
      }
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'KI-Chat konnte nicht geladen werden.')
    } finally {
      loadingThreads.value = false
    }
  }

  function scopeChanged(): boolean {
    return activeScopeKey !== adapter.scopeId()
  }

  async function selectThread(threadId: string) {
    if (!adapter.isReady()) return
    const scope = adapter.scopeId()
    clearPollTimer()
    activeJob.value = null
    loadingThread.value = true
    try {
      const detail = await api.getAiChatThread(scope, threadId)
      if (adapter.scopeId() !== scope) return
      activeThread.value = detail
      resolveInitialModelSelection(detail)
      reasoningEffort.value = (detail.reasoningEffort ?? '') as AiReasoningEffort | ''
      audienceOverride.value = (detail.aiAudience ?? '') as AiAudience | ''
      await scrollToBottom()
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Chat-Verlauf konnte nicht geladen werden.')
    } finally {
      loadingThread.value = false
    }
  }

  async function createNewThread(): Promise<AiChatThreadDetailDto | null> {
    if (!adapter.isReady()) return null
    const scope = adapter.scopeId()
    clearPollTimer()
    activeJob.value = null
    try {
      const chosen = selectedModelObj.value
      const stored = adapter.preferredModel()
      const created = await api.createAiChatThread(scope, {
        allowMutations: canUseMutations.value,
        preferredProvider: chosen?.provider ?? stored.provider,
        preferredModelId: chosen?.modelId ?? stored.modelId,
        reasoningEffort: (reasoningEffort.value || null) as AiReasoningEffort | null,
        // Only a pick made before any thread existed is kept; a new chat otherwise starts with the personal default.
        aiAudience: activeThread.value ? null : audienceOverride.value || null,
      })
      activeThread.value = created
      audienceOverride.value = (created.aiAudience ?? '') as AiAudience | ''
      resolveInitialModelSelection(created)
      threads.value = [
        {
          id: created.id,
          projectId: created.projectId,
          title: created.title,
          allowMutations: created.allowMutations,
          messageCount: 0,
          createdAt: created.createdAt,
          updatedAt: created.updatedAt,
          preferredProvider: created.preferredProvider,
          preferredModelId: created.preferredModelId,
          reasoningEffort: created.reasoningEffort,
          aiAudience: created.aiAudience,
        },
        ...threads.value.filter((t) => t.id !== created.id),
      ]
      await nextTick()
      focusHook?.()
      return created
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Neuer Chat konnte nicht angelegt werden.')
      return null
    }
  }

  async function setThreadAllowMutations(val: boolean) {
    const thread = activeThread.value
    if (!adapter.isReady() || !thread || !canUseMutations.value) return
    try {
      const updated = await api.updateAiChatThread(adapter.scopeId(), thread.id, { allowMutations: val })
      thread.allowMutations = updated.allowMutations
      const idx = threads.value.findIndex((t) => t.id === updated.id)
      if (idx >= 0) threads.value[idx] = updated
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Modus konnte nicht gespeichert werden.')
    }
  }

  async function renameThread(threadId: string, title: string) {
    const trimmed = title.trim()
    if (!adapter.isReady() || !trimmed) return
    try {
      const updated = await api.updateAiChatThread(adapter.scopeId(), threadId, { title: trimmed })
      const idx = threads.value.findIndex((t) => t.id === threadId)
      if (idx >= 0) threads.value[idx] = updated
      if (activeThread.value?.id === threadId) {
        activeThread.value.title = updated.title
      }
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Titel konnte nicht gespeichert werden.')
    }
  }

  async function deleteThread(threadId: string) {
    if (!adapter.isReady()) return
    try {
      await api.deleteAiChatThread(adapter.scopeId(), threadId)
      threads.value = threads.value.filter((t) => t.id !== threadId)
      if (activeThread.value?.id === threadId) {
        if (threads.value.length > 0) {
          await selectThread(threads.value[0].id)
        } else {
          await createNewThread()
        }
      }
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Chat konnte nicht gelöscht werden.')
    }
  }

  function updateThreadSummary(threadId: string, title: string, messageCount: number, updatedAt: string) {
    const existing = threads.value.find((t) => t.id === threadId)
    if (existing) {
      existing.title = title
      existing.messageCount = messageCount
      existing.updatedAt = updatedAt
      threads.value = [existing, ...threads.value.filter((t) => t.id !== threadId)]
    }
  }

  /** Sends `inputMessage` (or `override`) to the active thread and starts polling the job. */
  async function send(override?: string) {
    const text = (override ?? inputMessage.value).trim()
    if (!adapter.isReady() || !text || sending.value || isRunningJob.value) return
    if (aiStatus.value && !aiStatus.value.configured) {
      toast.error(
        'Kein KI-Modell konfiguriert. Bitte in der Administration (/admin -> KI-Anbieter & Modelle) mindestens einen API-Key hinterlegen und Modelle aktivieren.',
      )
      return
    }

    if (!activeThread.value) {
      await createNewThread()
    }
    const thread = activeThread.value
    if (!thread) return

    const scope = adapter.scopeId()
    sending.value = true
    inputMessage.value = ''

    try {
      const chosen = selectedModelObj.value
      const job = await api.sendAiChatMessage(scope, thread.id, {
        message: text,
        allowMutations: allowMutations.value,
        context: adapter.buildContext(),
        reasoningEffort: (reasoningEffort.value || null) as AiReasoningEffort | null,
        provider: chosen?.provider ?? null,
        modelId: chosen?.modelId ?? null,
      })

      if (job.userMessage) {
        thread.messages.push(job.userMessage)
      }
      if (job.threadTitle) {
        thread.title = job.threadTitle
        updateThreadSummary(thread.id, job.threadTitle, thread.messages.length, job.updatedAtUtc)
      }

      activeJob.value = job
      await scrollToBottom()
      scheduleJobPoll(scope, job.jobId)
    } catch (err) {
      inputMessage.value = text
      toast.error(err instanceof Error ? err.message : 'Nachricht konnte nicht gesendet werden.')
    } finally {
      sending.value = false
    }
  }

  function scheduleJobPoll(scope: string | null, jobId: string) {
    clearPollTimer()
    pollTimer = window.setTimeout(async () => {
      try {
        const status = await api.getAiChatJob(scope, jobId)
        if (adapter.scopeId() !== scope || activeJob.value?.jobId !== jobId) return
        activeJob.value = status
        await scrollToBottom()

        if (status.status === 'queued' || status.status === 'running') {
          scheduleJobPoll(scope, jobId)
          return
        }

        if (
          status.status === 'completed' &&
          status.assistantMessage &&
          activeThread.value?.id === status.threadId
        ) {
          activeThread.value.messages.push(status.assistantMessage)
          if (status.threadTitle) {
            activeThread.value.title = status.threadTitle
          }
          updateThreadSummary(
            status.threadId,
            activeThread.value.title,
            activeThread.value.messages.length,
            status.updatedAtUtc,
          )
          activeJob.value = null
          await scrollToBottom()
          await adapter.onCompleted?.(status)
        } else if (status.status === 'failed') {
          toast.error(status.error || 'KI-Anfrage fehlgeschlagen.')
          activeJob.value = null
        } else if (status.status === 'cancelled') {
          activeJob.value = null
        }
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Fehler beim Abrufen der KI-Antwort.')
        activeJob.value = null
      }
    }, 500)
  }

  async function cancelRunningJob() {
    const job = activeJob.value
    if (!adapter.isReady() || !job) return
    clearPollTimer()
    try {
      await api.cancelAiChatJob(adapter.scopeId(), job.jobId)
    } catch {
      // ignore
    } finally {
      activeJob.value = null
    }
  }

  /** Quietly reloads the active thread (fresh live cards) after a card action; skipped while a job runs. */
  async function refreshActiveThread() {
    const thread = activeThread.value
    if (!adapter.isReady() || !thread || isRunningJob.value) return
    const scope = adapter.scopeId()
    try {
      const detail = await api.getAiChatThread(scope, thread.id)
      if (adapter.scopeId() === scope && activeThread.value?.id === detail.id && !isRunningJob.value) {
        activeThread.value.messages = detail.messages
      }
    } catch {
      // silent: the local patch already updated the card
    }
  }

  function dispose() {
    clearPollTimer()
  }

  return {
    // state
    aiStatus,
    aiConfigured,
    loadingThreads,
    loadingThread,
    threads,
    activeThread,
    inputMessage,
    selectedModelKey,
    reasoningEffort,
    audienceOverride,
    activeJob,
    sending,
    // derived
    availableModels,
    groupedModels,
    selectedModelObj,
    canUseMutations,
    allowMutations,
    isRunningJob,
    // actions
    registerUiHooks,
    scrollToBottom,
    init,
    scopeChanged,
    selectThread,
    createNewThread,
    renameThread,
    deleteThread,
    handleModelChange,
    handleReasoningChange,
    handleAudienceChange,
    send,
    cancelRunningJob,
    refreshActiveThread,
    dispose,
  }
}

export type AiChatSession = ReturnType<typeof useAiChatSession>
