import { onBeforeUnmount, ref, watch, type Ref } from 'vue'
import type { ConnectionStatus } from '@/services/signalr'

/** Short drop-outs below this duration show nothing, which avoids flicker (REQ-IA-01 GL-33). */
export const DISCONNECT_NOTICE_DELAY_MS = 2000

/**
 * `true` once the real-time connection has been down (or reconnecting) for longer than the delay. The presence
 * indicator and the dimming overlay of the workspace share it, so both appear at the same moment.
 */
export function useDisconnectedNotice(status: Ref<ConnectionStatus>) {
  const showNotice = ref(false)
  let timer: ReturnType<typeof setTimeout> | null = null

  watch(
    status,
    (value) => {
      if (timer) clearTimeout(timer)
      timer = null
      if (value === 'connected') {
        showNotice.value = false
        return
      }
      timer = setTimeout(() => {
        showNotice.value = true
        timer = null
      }, DISCONNECT_NOTICE_DELAY_MS)
    },
    { immediate: true },
  )

  onBeforeUnmount(() => {
    if (timer) clearTimeout(timer)
  })

  return { showNotice }
}
