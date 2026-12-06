import { defineStore } from 'pinia'
import { computed, ref } from 'vue'
import { ApiError } from '@/services/api'
import { useToastStore, type ToastAction } from '@/stores/toast'

export const MAX_UNDO_STEPS = 50

export interface UndoContext {
  area?: 'model' | 'portfolio' | 'transformation' | 'quality' | 'settings'
  viewId?: string | null
  elementId?: string | null
  stagedDraftOnly?: boolean
}

export interface UndoEntry {
  id: number
  projectId: string
  label: string
  createdAt: number
  context?: UndoContext
  undo: () => Promise<void>
  redo: () => Promise<void>
}

interface ActiveGroup {
  projectId: string
  label: string
  context?: UndoContext
  steps: Array<{ undo: () => Promise<void>; redo: () => Promise<void> }>
}

export const useUndoStore = defineStore('undo', () => {
  const undoStack = ref<UndoEntry[]>([])
  const redoStack = ref<UndoEntry[]>([])
  const busy = ref<'undo' | 'redo' | null>(null)
  const lastRecordedId = ref<number | null>(null)

  let suppressCount = 0
  let nextId = 1
  let activeGroup: ActiveGroup | null = null

  const canUndo = computed(() => undoStack.value.length > 0 && busy.value === null)
  const canRedo = computed(() => redoStack.value.length > 0 && busy.value === null)
  const nextUndoEntry = computed(() => undoStack.value[undoStack.value.length - 1] ?? null)
  const nextRedoEntry = computed(() => redoStack.value[redoStack.value.length - 1] ?? null)
  const nextUndoLabel = computed(() => nextUndoEntry.value?.label ?? null)
  const nextRedoLabel = computed(() => nextRedoEntry.value?.label ?? null)

  function isSuppressed(): boolean {
    return suppressCount > 0
  }

  async function withoutRecording<T>(fn: () => Promise<T> | T): Promise<T> {
    suppressCount++
    try {
      return await fn()
    } finally {
      suppressCount--
    }
  }

  function pushEntry(input: Omit<UndoEntry, 'id' | 'createdAt'>): number {
    const entry: UndoEntry = {
      ...input,
      id: nextId++,
      createdAt: Date.now(),
    }
    undoStack.value.push(entry)
    if (undoStack.value.length > MAX_UNDO_STEPS) {
      undoStack.value.shift()
    }
    redoStack.value = []
    lastRecordedId.value = entry.id
    return entry.id
  }

  function record(input: Omit<UndoEntry, 'id' | 'createdAt'>): number | null {
    if (suppressCount > 0) return null
    if (activeGroup && activeGroup.projectId === input.projectId) {
      activeGroup.steps.push({ undo: input.undo, redo: input.redo })
      if (!activeGroup.context && input.context) {
        activeGroup.context = input.context
      }
      return null
    }
    return pushEntry(input)
  }

  async function runGroup<T>(
    meta: { projectId: string; label: string; context?: UndoContext },
    fn: () => Promise<T>,
  ): Promise<{ result: T; entryId: number | null }> {
    if (suppressCount > 0 || activeGroup !== null) {
      const result = await fn()
      return { result, entryId: null }
    }

    const group: ActiveGroup = {
      projectId: meta.projectId,
      label: meta.label,
      context: meta.context,
      steps: [],
    }
    activeGroup = group

    let entryId: number | null = null
    try {
      const result = await fn()
      if (group.steps.length > 0) {
        const steps = [...group.steps]
        entryId = pushEntry({
          projectId: group.projectId,
          label: group.label,
          context: group.context,
          undo: async () => {
            for (let i = steps.length - 1; i >= 0; i--) {
              await steps[i].undo()
            }
          },
          redo: async () => {
            for (let i = 0; i < steps.length; i++) {
              await steps[i].redo()
            }
          },
        })
      }
      return { result, entryId }
    } catch (err) {
      // Preserve any sub-steps that already completed before the failure
      if (group.steps.length > 0) {
        const steps = [...group.steps]
        pushEntry({
          projectId: group.projectId,
          label: group.label,
          context: group.context,
          undo: async () => {
            for (let i = steps.length - 1; i >= 0; i--) {
              await steps[i].undo()
            }
          },
          redo: async () => {
            for (let i = 0; i < steps.length; i++) {
              await steps[i].redo()
            }
          },
        })
      }
      throw err
    } finally {
      activeGroup = null
    }
  }

  function isNonRecoverableApiError(err: unknown): err is ApiError {
    return (
      err instanceof ApiError &&
      (err.status === 400 || err.status === 403 || err.status === 404 || err.status === 409)
    )
  }

  async function undo(opts?: {
    silent?: boolean
    onApplied?: (entry: UndoEntry) => void | Promise<void>
  }): Promise<boolean> {
    if (!canUndo.value) return false
    const entry = undoStack.value.pop()
    if (!entry) return false

    busy.value = 'undo'
    try {
      await withoutRecording(() => entry.undo())
      redoStack.value.push(entry)
      await opts?.onApplied?.(entry)
      if (!opts?.silent) {
        useToastStore().info(`Rückgängig: ${entry.label}`)
      }
      return true
    } catch (err) {
      if (isNonRecoverableApiError(err)) {
        useToastStore().error(`Rückgängig nicht möglich: ${err.message}`)
      } else {
        undoStack.value.push(entry)
        useToastStore().error(
          err instanceof Error ? err.message : 'Aktion konnte nicht rückgängig gemacht werden.',
        )
      }
      return false
    } finally {
      busy.value = null
    }
  }

  async function redo(opts?: {
    silent?: boolean
    onApplied?: (entry: UndoEntry) => void | Promise<void>
  }): Promise<boolean> {
    if (!canRedo.value) return false
    const entry = redoStack.value.pop()
    if (!entry) return false

    busy.value = 'redo'
    try {
      await withoutRecording(() => entry.redo())
      undoStack.value.push(entry)
      lastRecordedId.value = entry.id
      await opts?.onApplied?.(entry)
      if (!opts?.silent) {
        useToastStore().info(`Wiederhergestellt: ${entry.label}`)
      }
      return true
    } catch (err) {
      if (isNonRecoverableApiError(err)) {
        useToastStore().error(`Wiederherstellen nicht möglich: ${err.message}`)
      } else {
        redoStack.value.push(entry)
        useToastStore().error(
          err instanceof Error ? err.message : 'Aktion konnte nicht wiederhergestellt werden.',
        )
      }
      return false
    } finally {
      busy.value = null
    }
  }

  async function undoIfTop(
    entryId: number | null | undefined,
    onApplied?: (entry: UndoEntry) => void | Promise<void>,
  ): Promise<boolean> {
    if (!entryId || nextUndoEntry.value?.id !== entryId) return false
    return undo({ onApplied })
  }

  function makeToastAction(
    entryId: number | null | undefined,
    onApplied?: (entry: UndoEntry) => void | Promise<void>,
  ): ToastAction | undefined {
    if (!entryId || activeGroup !== null) return undefined
    return {
      label: 'Rückgängig',
      onClick: async () => {
        await undoIfTop(entryId, onApplied)
      },
    }
  }

  function clearStagedDraftEntries() {
    undoStack.value = undoStack.value.filter((e) => !e.context?.stagedDraftOnly)
    redoStack.value = redoStack.value.filter((e) => !e.context?.stagedDraftOnly)
  }

  function clear() {
    undoStack.value = []
    redoStack.value = []
    lastRecordedId.value = null
    activeGroup = null
  }

  return {
    undoStack,
    redoStack,
    busy,
    lastRecordedId,
    canUndo,
    canRedo,
    nextUndoEntry,
    nextRedoEntry,
    nextUndoLabel,
    nextRedoLabel,
    isSuppressed,
    withoutRecording,
    record,
    runGroup,
    undo,
    redo,
    undoIfTop,
    makeToastAction,
    clearStagedDraftEntries,
    clear,
  }
})
