import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createPinia, setActivePinia } from 'pinia'
import { aiChatBase } from '@/services/api'
import type { AiChatThreadDetailDto, AiChatJobStatusResponse } from '@/types/models'

const m = vi.hoisted(() => ({
  getAiStatus: vi.fn(),
  getAiChatThreads: vi.fn(),
  createAiChatThread: vi.fn(),
  getAiChatThread: vi.fn(),
  updateAiChatThread: vi.fn(),
  deleteAiChatThread: vi.fn(),
  sendAiChatMessage: vi.fn(),
  getAiChatJob: vi.fn(),
  cancelAiChatJob: vi.fn(),
}))

vi.mock('@/services/api', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/services/api')>()
  return { ...actual, api: { ...actual.api, ...m } }
})

import { useAiChatSession } from '@/composables/useAiChatSession'

function thread(id = 't1', projectId: string | null = null): AiChatThreadDetailDto {
  return {
    id,
    projectId,
    title: 'Neuer Modell-Chat',
    allowMutations: true,
    createdAt: '2026-12-02T10:00:00Z',
    updatedAt: '2026-12-02T10:00:00Z',
    messages: [],
  }
}

function job(): AiChatJobStatusResponse {
  return {
    jobId: 'j1',
    threadId: 't1',
    status: 'running',
    stage: 'queued',
    statusMessage: '',
    startedAtUtc: '2026-12-02T10:00:00Z',
    updatedAtUtc: '2026-12-02T10:00:00Z',
    elapsedMs: 0,
    toolCalls: [],
    steps: [],
  }
}

function setup(scopeId: string | null, focus = false) {
  const adapter = {
    scopeId: () => scopeId,
    isReady: () => true,
    canUseMutations: () => true,
    buildContext: () =>
      focus ? { focus: { source: 'dashboard-card' as const, label: 'Risiken' } } : { activeViewId: 'v1' },
    preferredModel: () => ({ provider: null, modelId: null }),
    rememberModel: vi.fn(),
  }
  return { adapter, session: useAiChatSession(adapter) }
}

describe('aiChatBase', () => {
  it('addresses the workspace chat with a project and the tenant chat without one', () => {
    expect(aiChatBase('p-1')).toBe('/projects/p-1/ai/chat')
    expect(aiChatBase(null)).toBe('/me/ai/chat')
  })
})

describe('useAiChatSession', () => {
  beforeEach(() => {
    setActivePinia(createPinia())
    Object.values(m).forEach((fn) => fn.mockReset())
    m.getAiStatus.mockResolvedValue({ configured: true, models: [] })
    m.getAiChatThreads.mockResolvedValue([])
    m.createAiChatThread.mockResolvedValue(thread())
    m.getAiChatThread.mockResolvedValue(thread())
    m.sendAiChatMessage.mockResolvedValue(job())
    vi.stubGlobal('window', { setTimeout: () => 1, clearTimeout: () => undefined })
  })

  it('uses the tenant scope (null) for threads and messages on the home page', async () => {
    const { session } = setup(null, true)
    await session.init()
    expect(m.getAiChatThreads).toHaveBeenCalledWith(null)
    expect(m.createAiChatThread).toHaveBeenCalledWith(null, expect.objectContaining({ allowMutations: true }))

    await session.send('Welche Entitäten brauchen Aufmerksamkeit?')
    expect(m.sendAiChatMessage).toHaveBeenCalledWith(
      null,
      't1',
      expect.objectContaining({
        message: 'Welche Entitäten brauchen Aufmerksamkeit?',
        allowMutations: true,
        context: { focus: { source: 'dashboard-card', label: 'Risiken' } },
      }),
    )
  })

  it('uses the project scope and the studio context in the workspace chat', async () => {
    const { session } = setup('p-1')
    await session.init()
    expect(m.getAiChatThreads).toHaveBeenCalledWith('p-1')

    await session.send('Hallo')
    expect(m.sendAiChatMessage).toHaveBeenCalledWith(
      'p-1',
      't1',
      expect.objectContaining({ context: { activeViewId: 'v1' } }),
    )
  })

  it('opens the latest existing thread instead of creating a new one', async () => {
    m.getAiChatThreads.mockResolvedValue([{ ...thread('t9'), messageCount: 2 }])
    m.getAiChatThread.mockResolvedValue(thread('t9'))
    const { session } = setup(null)
    await session.init()
    expect(m.createAiChatThread).not.toHaveBeenCalled()
    expect(session.activeThread.value?.id).toBe('t9')
  })

  it('keeps the message and does not poll when sending fails', async () => {
    m.sendAiChatMessage.mockRejectedValue(new Error('boom'))
    const { session } = setup(null)
    await session.init()
    session.inputMessage.value = 'Frage'
    await session.send()
    expect(session.inputMessage.value).toBe('Frage')
    expect(session.activeJob.value).toBeNull()
  })
})
